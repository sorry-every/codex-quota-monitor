package main

import (
	"bytes"
	"encoding/json"
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"time"
	"unicode"
)

const pageSize = 8

type projectRoots []string

func validProject(path string) bool {
	if !filepath.IsAbs(path) {
		return false
	}
	real, err := filepath.EvalSymlinks(path)
	if err != nil || filepath.Dir(real) == real {
		return false
	}
	home, err := os.UserHomeDir()
	if err != nil {
		return false
	}
	st, err := os.Stat(real)
	h, e := os.Stat(home)
	return err == nil && e == nil && st.IsDir() && !os.SameFile(st, h)
}

func (b *bridge) roots() projectRoots {
	roots := projectRoots{b.root()}
	if b.ExtraProject != "" {
		roots = append(roots, b.ExtraProject)
	}
	return roots
}

func (roots projectRoots) contains(dir string) bool {
	for _, root := range roots {
		if within(root, dir) {
			return true
		}
	}
	return false
}

func within(root, dir string) bool {
	if !filepath.IsAbs(dir) {
		return false
	}
	base, err := filepath.EvalSymlinks(root)
	if err != nil {
		return false
	}
	real, err := filepath.EvalSymlinks(dir)
	if err != nil {
		return false
	}
	rel, err := filepath.Rel(base, real)
	return err == nil && filepath.IsLocal(rel)
}

func (s *server) listRows(roots projectRoots, args obj) ([]thread, error) {
	args["limit"], args["archived"], args["modelProviders"] = 100, false, []string{}
	seen := map[string]bool{}
	cursors := map[string]bool{}
	var rows []thread
	for {
		var page struct {
			Data       []thread
			NextCursor string
		}
		if err := s.call("thread/list", args, &page); err != nil {
			return nil, err
		}
		for _, r := range page.Data {
			if r.ID == "" || seen[r.ID] {
				continue
			}
			seen[r.ID] = true
			if roots.contains(r.Cwd) {
				rows = append(rows, r)
			}
		}
		if page.NextCursor == "" {
			break
		}
		if cursors[page.NextCursor] {
			return nil, errors.New("repeated cursor")
		}
		cursors[page.NextCursor] = true
		args["cursor"] = page.NextCursor
	}
	return rows, nil
}

// A separate app-server may report notLoaded or interrupted for a live desktop
// session. Inspect lifecycle markers only. Never treat missing data as idle.
func (t thread) activity() string {
	if t.Status.Type == "active" {
		return "运行中"
	}
	state, _ := t.lifecycle()
	return state
}
func (t thread) lifecycle() (string, string) {
	f, err := os.Open(t.Path)
	if err != nil {
		return "未知", ""
	}
	defer f.Close()
	st, err := f.Stat()
	if err != nil || !st.Mode().IsRegular() {
		return "未知", ""
	}
	size := st.Size()
	start := max(int64(0), size-8<<20)
	buf := make([]byte, size-start)
	if _, err = f.ReadAt(buf, start); err != nil {
		return "未知", ""
	}
	if len(buf) == 0 || buf[len(buf)-1] != '\n' {
		return "未知", ""
	}
	for len(buf) > 0 {
		end := len(buf) - 1
		i := bytes.LastIndexByte(buf[:end], '\n') + 1
		line := buf[i:end]
		buf = buf[:i]
		if !bytes.Contains(line, []byte("task_")) && !bytes.Contains(line, []byte("turn_aborted")) {
			continue
		}
		var e struct {
			Type    string
			Payload struct {
				Type   string
				TurnID string `json:"turn_id"`
			}
		}
		if json.Unmarshal(line, &e) != nil || e.Type != "event_msg" {
			continue
		}
		switch e.Payload.Type {
		case "task_started":
			return "运行中", e.Payload.TurnID
		case "task_complete", "turn_aborted":
			return "空闲", ""
		}
	}
	return "未知", ""
}
func (t thread) label() string {
	n := strings.Join(strings.Fields(t.Name), " ")
	if n == "" {
		n = "未命名 · " + filepath.Base(t.Cwd) + " " + time.Unix(t.UpdatedAt, 0).Format("01-02 15:04")
	}
	return clip(n, 64)
}
func norm(s string) string {
	return strings.Map(func(r rune) rune {
		if unicode.IsLetter(r) || unicode.IsDigit(r) {
			return unicode.ToLower(r)
		}
		return -1
	}, s)
}
func match(rows []thread, query string) []thread {
	var result []thread
	q := norm(query)
	for _, r := range rows {
		if q == "正在运行" || q == "运行中" {
			if r.activity() == "运行中" {
				result = append(result, r)
			}
			continue
		}
		if query == "" || q != "" && (strings.Contains(norm(r.label()), q) || strings.Contains(norm(filepath.Base(r.Cwd)), q)) {
			result = append(result, r)
		}
	}
	return result
}
func command(text string) (string, string) {
	switch text {
	case "会话", "会话列表", "查看会话", "查看会话列表", "获取会话列表", "/会话", "切换会话":
		return "list", ""
	case "上一页", "/上一页":
		return "prev", ""
	case "下一页", "/下一页":
		return "next", ""
	case "当前会话", "/当前":
		return "current", ""
	case "查看历史", "/历史":
		return "history", ""
	case "新建会话", "/新建":
		return "new", ""
	}
	for _, p := range []struct{ pre, op string }{
		{"切换到", "switch"}, {"切到", "switch"}, {"绑定到", "switch"}, {"绑定会话", "switch"}, {"切换会话", "switch"}, {"搜索会话", "list"}, {"查找会话", "list"}, {"复制会话", "copy"}, {"/会话 ", "list"}, {"/搜索 ", "list"}, {"/绑定 ", "switch"}, {"/切换 ", "switch"}, {"/接续 ", "copy"}, {"/复制 ", "copy"},
	} {
		if strings.HasPrefix(text, p.pre) {
			q := strings.TrimSpace(strings.TrimPrefix(text, p.pre))
			for _, suffix := range []string{"那个会话", "这个会话", "的会话", "会话"} {
				if strings.HasSuffix(q, suffix) {
					q = strings.TrimSpace(strings.TrimSuffix(q, suffix))
					break
				}
			}
			return p.op, q
		}
	}
	return "", ""
}
func (b *bridge) pageText() string {
	n := len(b.choices)
	if n == 0 {
		return "未找到匹配的会话。发送「会话列表」查看已配置目录及其子目录。"
	}
	b.page = max(0, min(b.page, (n-1)/pageSize))
	lines := []string{fmt.Sprintf("**共 %d 个 · 第 %d/%d 页**", n, b.page+1, (n+pageSize-1)/pageSize)}
	for i := b.page * pageSize; i < min(n, (b.page+1)*pageSize); i++ {
		r := b.choices[i]
		if r.Group != "" && (i == b.page*pageSize || r.Group != b.choices[i-1].Group) {
			lines = append(lines, "**"+r.Group+"**")
		}
		mark := ""
		if r.ID == b.state.ThreadID {
			mark = " · 当前"
		}
		lines = append(lines, fmt.Sprintf("**%d. %s**%s\n%s · %s · %s", i+1, r.label(), mark, filepath.Base(r.Cwd), time.Unix(r.UpdatedAt, 0).Format("01-02 15:04"), r.activity()))
	}
	return strings.Join(lines, "\n\n") + "\n\n发送 `/绑定 1` 继续原会话，`/接续 1` 复制上下文。可发「下一页」或「上一页」。"
}
func (s *server) checked(id, dir string) (thread, error) {
	var r struct{ Thread thread }
	err := s.call("thread/read", obj{"threadId": id, "includeTurns": false}, &r)
	if err != nil || r.Thread.ID != id || filepath.Clean(r.Thread.Cwd) != filepath.Clean(dir) {
		return thread{}, errors.New("thread changed")
	}
	return r.Thread, nil
}
func (b *bridge) manage(s *server, op, q string) string {
	if op == "current" || op == "history" {
		if b.state.ThreadID == "" {
			return "当前是新会话。"
		}
		t, err := s.checked(b.state.ThreadID, b.Project)
		if err != nil {
			return "原会话不可用，请重新选择。"
		}
		if op == "current" {
			return "**" + t.label() + "**\n\n" + t.Cwd + " · " + t.activity()
		}
		var h struct {
			Data []struct {
				Items []struct{ Type, Text, Phase string }
			}
		}
		if s.call("thread/turns/list", obj{"threadId": t.ID, "limit": 3, "itemsView": "full", "sortDirection": "desc"}, &h) != nil {
			return "暂时无法读取历史。"
		}
		lines := []string{"**最近回复 · " + t.label() + "**"}
		for _, turn := range h.Data {
			for i := len(turn.Items) - 1; i >= 0; i-- {
				v := turn.Items[i]
				if v.Type == "agentMessage" && v.Phase != "commentary" {
					lines = append(lines, clip(v.Text, 500))
					break
				}
			}
		}
		return strings.Join(lines, "\n\n")
	}
	if op == "prev" || op == "next" {
		if op == "next" {
			b.page++
		} else {
			b.page--
		}
		return b.pageText()
	}
	var target thread
	if op == "direct" {
		rows, err := s.list(b.roots())
		if err != nil {
			return "读取失败，请重试。"
		}
		for _, r := range rows {
			if r.ID == q {
				target = r
				break
			}
		}
		if target.ID == "" {
			return "会话已失效，请重新打开会话列表。"
		}
	} else if i, err := strconv.Atoi(q); err == nil && op != "list" {
		if i < 1 || i > len(b.choices) {
			return "请先发送「会话列表」，再按序号选择。"
		}
		target = b.choices[i-1]
	} else {
		rows, err := s.list(b.roots())
		if err != nil {
			return "获取会话列表失败。"
		}
		b.page = 0
		b.choices = match(rows, q)
		if op == "list" || q == "" || len(b.choices) != 1 {
			return b.pageText()
		}
		target = b.choices[0]
	}
	if !b.roots().contains(target.Cwd) {
		return "项目已移动或超出允许范围。"
	}
	t, err := s.checked(target.ID, target.Cwd)
	if err != nil {
		return "会话已变化，请刷新列表。"
	}
	if op != "copy" && t.ID == b.state.ThreadID {
		return "已是当前会话：" + target.label()
	}
	if activity := t.activity(); activity != "空闲" && !(activity == "运行中" && op != "copy" && b.AllowWrite) {
		return "「" + t.label() + "」状态为" + activity + "，未切换。请等桌面任务结束后再试。"
	}
	note := "已绑定原会话"
	if op == "copy" {
		t, err = s.open(target.Cwd, target.ID, true)
		if err != nil {
			return "复制失败，未切换。"
		}
		note = "已复制上下文"
	}
	old := b.state
	b.state.ThreadID = t.ID
	b.state.ActiveDir = t.Cwd
	b.state.Original = op != "copy"
	if b.save() != nil {
		b.state = old
		return "保存失败，未切换。"
	}
	b.Project = t.Cwd
	if op != "copy" {
		return target.label()
	}
	return "**" + note + " · " + target.label() + "**\n\n项目　" + target.Cwd + "\n\n可以直接继续提问。"
}
func (b *bridge) root() string {
	if b.state.Project != "" {
		return b.state.Project
	}
	return b.Project
}

func (b *bridge) switchNotice(s *server, op, q string) (string, string) {
	oldID := b.state.ThreadID
	previous := "新会话（尚未提问）"
	if oldID != "" {
		previous = "原会话（名称暂不可用）"
		if t, err := s.checked(oldID, b.Project); err == nil {
			previous = t.label()
		}
	}
	reply := b.manage(s, op, q)
	return notification(oldID != b.state.ThreadID, previous, reply)
}
func notification(changed bool, previous, reply string) (string, string) {
	switch {
	case changed:
		return "✅ 成功切换到 " + reply, "之前　" + previous + "\n\n接下来的消息会发送到此会话。 "
	case strings.HasPrefix(reply, "已是当前会话"):
		return "当前会话 · 无需切换", reply
	case strings.HasPrefix(reply, "**共 "):
		return "请选择会话 · 尚未切换", reply
	default:
		return "未切换 · 保持原绑定", reply + "\n\n当前　" + previous
	}
}
