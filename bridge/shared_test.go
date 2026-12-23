package main

import (
	"context"
	"strings"
	"testing"
	"time"
)

func TestSharedReply(t *testing.T) {
	var r sharedTurn
	r.Status = "completed"
	r.Items = []struct{ Type, Phase, Text string }{{"agentMessage", "final_answer", "37"}, {"agentMessage", "commentary", "draft"}, {"userMessage", "", "private"}}
	if r.answer() != "37" {
		t.Fatal("final missing")
	}
	r.Status = "inProgress"
	if r.answer() != "" {
		t.Fatal("partial answer")
	}
}
func TestShareScope(t *testing.T) {
	b := bridge{}
	note, _ := b.invite(thread{ID: "one"}, message{text: "only once"})
	if b.offer.thread != "one" || b.offer.token == "" || time.Now().After(b.offer.expires) || !strings.Contains(note, "权限") {
		t.Fatal("invalid offer")
	}
	ctx, cancel := context.WithCancel(context.Background())
	b.shared = "one"
	b.unshare = cancel
	b.endShare()
	if b.offer.token != "" || b.shared != "" || ctx.Err() == nil {
		t.Fatal("still sharing")
	}
}
