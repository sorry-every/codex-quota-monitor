package main

import (
	"bufio"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"time"
)

var errWriter = errors.New("thread has another writer")

type thread struct {
	ID, Name, Cwd, Path, ProjectID, Group string
	UpdatedAt                             int64
	Status                                struct{ Type string }
}
type packet struct {
	ID     any
	Method string
	Error  json.RawMessage
	Result json.RawMessage
	Params struct {
		ThreadID, Delta string
		Item            struct{ Type, Text, Phase string }
		Turn            struct{ Status string }
	}
}
type server struct {
	cmd *exec.Cmd
	in  io.WriteCloser
	out *bufio.Scanner
	seq int
}

func launch(ctx context.Context, bin, dir string) (*server, error) {
	cmd := exec.CommandContext(ctx, bin, "app-server", "--stdio", "-c", "notify=[]", "--disable", "apps")
	return connectServer(cmd, dir)
}
func connectServer(cmd *exec.Cmd, dir string) (*server, error) {
	hide(cmd)
	cmd.Dir = dir
	cmd.Env = append(os.Environ(), "CODEX_QUOTA_DISPATCHING=1")
	in, err := cmd.StdinPipe()
	if err != nil {
		return nil, err
	}
	out, err := cmd.StdoutPipe()
	if err != nil {
		return nil, err
	}
	if err = cmd.Start(); err != nil {
		return nil, err
	}
	s := &server{cmd: cmd, in: in, out: bufio.NewScanner(out)}
	s.out.Buffer(nil, 32<<20)
	err = s.call("initialize", obj{"clientInfo": obj{"name": "codex_quota_feishu", "version": "1.0"}}, nil)
	if err == nil {
		err = json.NewEncoder(in).Encode(obj{"method": "initialized"})
	}
	if err != nil {
		s.close()
		return nil, err
	}
	return s, nil
}
func (s *server) close() { s.in.Close(); s.cmd.Process.Kill(); s.cmd.Wait() }
func (s *server) next() (packet, error) {
	for s.out.Scan() {
		var p packet
		if json.Unmarshal(s.out.Bytes(), &p) != nil {
			continue
		}
		if p.ID != nil && p.Method != "" {
			// Never grant an elevation or tool approval through a remote chat.
			if err := json.NewEncoder(s.in).Encode(obj{"id": p.ID, "error": obj{"code": -32601, "message": "Remote approval unavailable"}}); err != nil {
				return p, err
			}
			continue
		}
		return p, nil
	}
	return packet{}, io.EOF
}
func (s *server) call(method string, params obj, result any) error {
	s.seq++
	if err := json.NewEncoder(s.in).Encode(obj{"method": method, "id": s.seq, "params": params}); err != nil {
		return err
	}
	for {
		p, err := s.next()
		if err != nil {
			return err
		}
		if p.ID != float64(s.seq) {
			continue
		}
		if len(p.Error) > 0 && string(p.Error) != "null" {
			var rpc struct{ Message string }
			if method == "thread/resume" && json.Unmarshal(p.Error, &rpc) == nil && strings.Contains(rpc.Message, "already has an active writer") {
				return errWriter
			}
			return errors.New(method + " failed")
		}
		if result == nil {
			return nil
		}
		return json.Unmarshal(p.Result, result)
	}
}

type window struct{ UsedPercent, WindowDurationMins, ResetsAt int64 }
type limits struct{ Primary, Secondary *window }

func (s *server) quota() string {
	var r struct {
		RateLimits          limits
		RateLimitsByLimitId map[string]limits
	}
	if s.call("account/rateLimits/read", obj{}, &r) != nil {
		return "当前账号暂时无法查询官方额度。"
	}
	l := r.RateLimits
	if c, ok := r.RateLimitsByLimitId["codex"]; ok {
		l = c
	}
	var rows []string
	for _, w := range []*window{l.Primary, l.Secondary} {
		if w == nil {
			continue
		}
		label := fmt.Sprintf("%d 分钟", w.WindowDurationMins)
		switch w.WindowDurationMins {
		case 300:
			label = "5 小时"
		case 10080:
			label = "每周"
		}
		reset := "未知"
		if w.ResetsAt > 0 {
			reset = time.Unix(w.ResetsAt, 0).Local().Format("01-02 15:04")
		}
		rows = append(rows, fmt.Sprintf("**%s**　剩余 %d%%　重置 %s", label, 100-w.UsedPercent, reset))
	}
	if len(rows) == 0 {
		return "当前登录方式没有返回官方额度。"
	}
	return strings.Join(rows, "\n\n")
}
func (s *server) open(dir, id string, fork bool) (thread, error) {
	var out struct{ Thread thread }
	params := obj{"cwd": dir, "approvalPolicy": "never", "sandbox": "read-only", "config": obj{"notify": []string{}}}
	method := "thread/start"
	if id != "" {
		method = "thread/resume"
		if fork {
			method = "thread/fork"
		}
		params["threadId"] = id
		params["excludeTurns"] = true
	}
	err := s.call(method, params, &out)
	if err != nil {
		return thread{}, err
	}
	if out.Thread.ID == "" || (id != "" && !fork && out.Thread.ID != id) || (fork && out.Thread.ID == id) || filepath.Clean(out.Thread.Cwd) != dir {
		return thread{}, errors.New("thread unavailable")
	}
	return out.Thread, nil
}
func (s *server) turn(t thread, prompt, image string, write bool, progress func(string)) (string, error) {
	policy := obj{"type": "readOnly", "networkAccess": false}
	if write {
		policy = obj{"type": "workspaceWrite", "networkAccess": false, "excludeSlashTmp": true, "excludeTmpdirEnvVar": true, "writableRoots": []string{t.Cwd}}
	}
	input := []obj{{"type": "text", "text": prompt}}
	if image != "" {
		input = append(input, obj{"type": "image", "url": image})
	}
	if err := s.call("turn/start", obj{"threadId": t.ID, "cwd": t.Cwd, "approvalPolicy": "never", "sandboxPolicy": policy, "input": input}, nil); err != nil {
		return "", err
	}
	var draft strings.Builder
	last := ""
	for {
		p, err := s.next()
		if err != nil {
			return "", err
		}
		v := p.Params
		if v.ThreadID != t.ID {
			continue
		}
		switch p.Method {
		case "item/started":
			switch v.Item.Type {
			case "agentMessage":
				draft.Reset()
			case "commandExecution":
				progress("正在运行项目命令…")
			case "fileChange":
				progress("正在更新项目文件…")
			}
		case "item/agentMessage/delta":
			draft.WriteString(v.Delta)
			progress(draft.String())
		case "item/completed":
			if v.Item.Type == "agentMessage" && v.Item.Phase != "commentary" {
				last = v.Item.Text
			}
		case "turn/completed":
			if v.Turn.Status != "completed" {
				return "", errors.New("turn incomplete")
			}
			if last == "" {
				last = draft.String()
			}
			if last == "" {
				return "", errors.New("empty reply")
			}
			return last, nil
		}
	}
}
