package main

import (
	"context"
	"errors"
	"os/exec"
	"strings"
	"time"
)

// The desktop owns the writer. Only use Codex's own queue; never modify
// session files, release another client's lock, or retry an uncertain enqueue.
func desktopQueue(ctx context.Context, bin, dir, tid, text string) error {
	if tid == "" || strings.TrimSpace(text) == "" || strings.ContainsRune(text, 0) {
		return errors.New("invalid input")
	}
	ctx, cancel := context.WithTimeout(ctx, 15*time.Second)
	defer cancel()
	cmd := exec.CommandContext(ctx, bin, "queue", "--thread", tid, "--message="+text)
	cmd.Dir = dir
	hide(cmd)
	return cmd.Run()
}

type sharedTurn struct {
	ID, Status string
	Items      []struct{ Type, Phase, Text string }
}

func (t sharedTurn) answer() string {
	if t.Status != "completed" {
		return ""
	}
	for i := len(t.Items) - 1; i >= 0; i-- {
		v := t.Items[i]
		if v.Type == "agentMessage" && v.Phase != "commentary" && v.Text != "" {
			return v.Text
		}
	}
	return ""
}
func (s *server) recent(tid string) ([]sharedTurn, error) {
	var r struct{ Data []sharedTurn }
	err := s.call("thread/turns/list", obj{"threadId": tid, "limit": 12, "itemsView": "full", "sortDirection": "desc"}, &r)
	return r.Data, err
}
func (b *bridge) endShare() {
	if b.unshare != nil {
		b.unshare()
	}
	b.unshare = nil
	b.shared = ""
	b.choice = deliveryChoice{}
	b.offer = retryRequest{}
}
func (b *bridge) invite(t thread, m message) (string, obj) {
	b.offer = retryRequest{thread: t.ID, msg: m, token: code(), expires: time.Now().Add(5 * time.Minute)}
	note := "开启后，飞书文字将发往此会话（发送 /模式 可选引导或排队），使用桌面权限（可能含完全访问），不再逐条确认写入。该会话的新回复会同步至本私聊。切换、重启或发送 /关闭同聊 即结束同步。"
	label := "开启同聊"
	if m.text != "" {
		note += "\n\n确认后会发送刚才的问题。"
		label = "开启同聊并发送"
	}
	return note, button(label, "share", b.offer.token)
}
func (b *bridge) startShare(ctx context.Context, s *server, t thread, user string) error {
	rows, err := s.recent(t.ID)
	if err != nil {
		return err
	}
	seen := map[string]bool{}
	for _, r := range rows {
		if r.answer() != "" || r.Status == "failed" {
			seen[r.ID] = true
		}
	}
	b.endShare()
	parent := b.lifetime
	if parent == nil {
		parent = ctx
	}
	watch, cancel := context.WithCancel(parent)
	b.shared = t.ID
	b.shareCtx = watch
	b.unshare = cancel
	go watchDesktop(watch, b.Codex, b.roots(), b.client, t, user, seen)
	return nil
}
func watchDesktop(ctx context.Context, bin string, roots projectRoots, client *api, t thread, user string, seen map[string]bool) {
	ticker := time.NewTicker(4 * time.Second)
	defer ticker.Stop()
	var s *server
	defer func() {
		if s != nil {
			s.close()
		}
	}()
	for {
		select {
		case <-ctx.Done():
			return
		case <-ticker.C:
		}
		if !roots.contains(t.Cwd) {
			return
		}
		var err error
		if s == nil {
			s, err = launch(ctx, bin, t.Cwd)
			if err != nil {
				continue
			}
		}
		current, err := s.checked(t.ID, t.Cwd)
		if err != nil {
			s.close()
			s = nil
			continue
		}
		rows, err := s.recent(t.ID)
		if err != nil {
			s.close()
			s = nil
			continue
		}
		for i := len(rows) - 1; i >= 0; i-- {
			r := rows[i]
			if seen[r.ID] || r.ID == "" {
				continue
			}
			reply := r.answer()
			if r.Status == "failed" {
				reply = "桌面任务失败，请在 Codex 查看详情。"
			}
			if reply == "" {
				continue
			}
			if _, err = client.send(ctx, user, "", current.label()+" · 同聊", reply); err != nil {
				break
			}
			seen[r.ID] = true
		}
	}
}
