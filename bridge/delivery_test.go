package main

import (
	"context"
	"fmt"
	"strings"
	"testing"
	"time"
)

func TestDeliveryModes(t *testing.T) {
	for _, v := range [][4]string{{"/引导  补充", "排队", "引导", "补充"}, {"/排队 等待", "引导", "排队", "等待"}, {"普通消息", "引导", "引导", "普通消息"}} {
		m, x := deliveryMode(v[0], v[1])
		if m != v[2] || x != v[3] {
			t.Fatal(v)
		}
	}
	d := deliveryChoice{Text: "text", Token: "abc", Thread: "one", Expires: time.Now().Add(time.Minute)}
	if !d.valid("one", "abc") || d.valid("other", "abc") || d.valid("one", "xyz") {
		t.Fatal("wrong target")
	}
	d.Expires = time.Now().Add(-time.Minute)
	if d.valid("one", "abc") {
		t.Fatal("stale choice")
	}
}
func TestGuideScope(t *testing.T) {
	dir := t.TempDir()
	id := strings.Repeat("a", 36)
	turn := strings.Repeat("b", 36)
	call := func(k, agent, turn string) obj {
		return guideOutput(dir, strings.NewReader(fmt.Sprintf(`{"session_id":"%s","turn_id":"%s","agent_id":"%s","hook_event_name":"%s"}`, id, turn, agent, k)))
	}
	for _, event := range []string{"PostToolUse", "Stop"} {
		if _, err := leaveGuide(context.Background(), dir, thread{ID: id}, turn, "new instruction"); err != nil {
			t.Fatal(err)
		}
		if len(call(event, "agent", turn)) > 0 || len(call(event, "", id)) > 0 {
			t.Fatal("cross turn")
		}
		out := call(event, "", turn)
		if !strings.Contains(fmt.Sprint(out), "new instruction") || len(call(event, "", turn)) != 0 {
			t.Fatal("delivery")
		}
		if event == "Stop" && out["decision"] != "block" {
			t.Fatal("continuation")
		}
	}
}

func TestDefaultGuide(t *testing.T) {
	b := bridge{}
	if b.mode() != "引导" {
		t.Fatal(b.mode())
	}
	b.state.Delivery = "排队"
	if b.mode() != "排队" {
		t.Fatal(b.mode())
	}
}
