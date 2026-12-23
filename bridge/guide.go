package main

import (
	"context"
	"encoding/json"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"regexp"
	"strings"
	"time"
)

var safeID = regexp.MustCompile("^[0-9a-fA-F-]{32,36}$")

func guideDir() string {
	home, err := os.UserHomeDir()
	if err != nil {
		return ""
	}
	return filepath.Join(home, ".codex-quota-monitor", "guide")
}

type guideItem struct {
	Session, Turn, Text string
	Expires             int64
}

func guideOutput(dir string, in io.Reader) obj {
	var event struct {
		Session string `json:"session_id"`
		Turn    string `json:"turn_id"`
		Event   string `json:"hook_event_name"`
		Agent   string `json:"agent_id"`
	}
	if dir == "" || json.NewDecoder(io.LimitReader(in, 16<<20)).Decode(&event) != nil || event.Agent != "" || !safeID.MatchString(event.Session) || !safeID.MatchString(event.Turn) || (event.Event != "PostToolUse" && event.Event != "Stop") {
		return obj{}
	}
	files, _ := filepath.Glob(filepath.Join(dir, event.Session+"-"+event.Turn+"-*.msg"))
	var texts []string
	for _, f := range files {
		var m guideItem
		data, err := os.ReadFile(f)
		if err != nil || json.Unmarshal(data, &m) != nil || m.Session != event.Session || m.Turn != event.Turn || time.Now().Unix() >= m.Expires {
			continue
		}
		if os.Rename(f, f+".taken") != nil {
			continue
		}
		os.Remove(f + ".taken")
		texts = append(texts, m.Text)
	}
	if len(texts) == 0 {
		return obj{}
	}
	msg := "已配对的飞书用户补充了本轮要求（用户消息）：\n" + strings.Join(texts, "\n")
	if event.Event == "Stop" {
		return obj{"decision": "block", "reason": msg}
	}
	return obj{"hookSpecificOutput": obj{"hookEventName": "PostToolUse", "additionalContext": msg}}
}
func (s *server) guideReady() bool {
	var list struct {
		Data []struct {
			Hooks []struct {
				Command, TrustStatus, EventName string
				Enabled                         bool
			}
		}
	}
	if s.call("hooks/list", obj{}, &list) != nil {
		return false
	}
	for _, d := range list.Data {
		for _, h := range d.Hooks {
			if h.Enabled && h.EventName == "stop" && strings.Contains(h.Command, "--guide-hook") && (h.TrustStatus == "trusted" || h.TrustStatus == "managed") {
				return true
			}
		}
	}
	return false
}
func leaveGuide(ctx context.Context, dir string, t thread, turn, text string) (string, error) {
	if dir == "" || !safeID.MatchString(t.ID) || !safeID.MatchString(turn) || len(text) > 6000 {
		return "", fmt.Errorf("invalid guide")
	}
	if err := os.MkdirAll(dir, 0700); err != nil {
		return "", err
	}
	f, err := os.CreateTemp(dir, ".pending")
	if err != nil {
		return "", err
	}
	defer os.Remove(f.Name())
	err = json.NewEncoder(f).Encode(guideItem{t.ID, turn, text, time.Now().Add(5 * time.Minute).Unix()})
	closeErr := f.Close()
	if err != nil {
		return "", err
	}
	if closeErr != nil {
		return "", closeErr
	}
	name := filepath.Join(dir, fmt.Sprintf("%s-%s-%d-%s.msg", t.ID, turn, time.Now().UnixNano(), code()))
	if ctx.Err() != nil {
		return "", ctx.Err()
	}
	return name, os.Rename(f.Name(), name)
}
func monitorGuide(ctx context.Context, client *api, user, id, title, file, turn string, t thread) {
	defer os.Remove(file)
	tick := time.NewTicker(time.Second)
	defer tick.Stop()
	end := time.Now().Add(5 * time.Minute)
	for {
		select {
		case <-ctx.Done():
			return
		case <-tick.C:
		}
		note := "本轮已结束或等待超时，引导未送达，未自动排队。"
		if _, e := os.Stat(file); os.IsNotExist(e) {
			note = "本轮引导已被 Codex 钩子读取。"
		} else if _, live := t.lifecycle(); live == turn && time.Now().Before(end) {
			continue
		} else if os.Remove(file) != nil {
			continue
		}
		client.send(ctx, user, id, title, note)
		return
	}
}
