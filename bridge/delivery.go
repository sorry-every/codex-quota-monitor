package main

import (
	"context"
	"os/exec"
	"strings"
	"time"
)

type deliveryChoice struct {
	Text    string
	Thread  string
	Token   string
	Expires time.Time
}

func (d deliveryChoice) valid(id, token string) bool {
	return token != "" && d.Token == token && d.Thread == id && time.Now().Before(d.Expires)
}
func deliveryMode(text, mode string) (string, string) {
	for _, cmd := range []string{"引导", "排队"} {
		if strings.HasPrefix(text, "/"+cmd+" ") {
			return cmd, strings.TrimSpace(strings.TrimPrefix(text, "/"+cmd))
		}
	}
	return mode, text
}

// Only the server owning the current turn may steer it. Never issue a
// second delivery on an ambiguous transport error.
func steer(ctx context.Context, bin string, t thread, turn, text string) (bool, bool) {
	ctx, cancel := context.WithTimeout(ctx, 5*time.Second)
	defer cancel()
	s, err := connectServer(exec.CommandContext(ctx, bin, "app-server", "proxy"), t.Cwd)
	if err != nil {
		return false, false
	}
	defer s.close()
	live, err := s.checked(t.ID, t.Cwd)
	if err != nil || live.Status.Type != "active" {
		return false, false
	}
	err = s.call("turn/steer", obj{"threadId": t.ID, "expectedTurnId": turn, "input": []obj{{"type": "text", "text": text}}}, nil)
	return err == nil, true
}

func (b *bridge) mode() string {
	if b.state.Delivery == "排队" {
		return "排队"
	}
	return "引导"
}
