package main

import (
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func TestSessionSelection(t *testing.T) {
	op, q := command("切换到余额那个会话")
	rows := []thread{{Name: "余额 Mac"}, {Name: "余额 Windows"}}
	if op != "switch" || q != "余额" || len(match(rows, q)) != 2 || len(match(rows, "mac")) != 1 {
		t.Fatal("selection")
	}
	b := bridge{choices: make([]thread, 9), page: 3}
	if !strings.Contains(b.pageText(), "9. ") || b.page != 1 {
		t.Fatal("page")
	}
	root := t.TempDir()
	if !within(root, root) || within(root, filepath.Dir(root)) {
		t.Fatal("root")
	}
	path := filepath.Join(root, "log")
	r := thread{Path: path}
	if r.activity() != "未知" {
		t.Fatal("missing")
	}
	var log string
	for _, v := range [][2]string{{"task_started", "运行中"}, {"task_complete", "空闲"}, {"task_started", "运行中"}, {"turn_aborted", "空闲"}} {
		log += `{"type":"event_msg","payload":{"type":"` + v[0] + `"}}` + "\n"
		if os.WriteFile(path, []byte(log), 0600) != nil || r.activity() != v[1] {
			t.Fatal(v)
		}
	}
}

func TestAdditionalProjectScope(t *testing.T) {
	dir := t.TempDir()
	primary := filepath.Join(dir, "Codex")
	extra := primary + "Migrated"
	active := filepath.Join(extra, "chat")
	other := primary + "Other"
	for _, d := range []string{primary, active, other} {
		if err := os.MkdirAll(d, 0700); err != nil {
			t.Fatal(err)
		}
	}
	cfg := config{Project: primary, ExtraProject: extra, Dir: dir, AppID: "cli_test"}
	b := bridge{config: cfg}
	b.load()
	if !validProject(extra) || !b.roots().contains(primary) || !b.roots().contains(active) || b.roots().contains(other) || b.roots().contains(dir) {
		t.Fatal("project boundaries")
	}
	if link := filepath.Join(extra, "link"); os.Symlink(other, link) == nil && b.roots().contains(link) {
		t.Fatal("symlink escaped")
	}
	b.state.ActiveDir = active
	b.state.ThreadID = "migrated"
	if err := b.save(); err != nil {
		t.Fatal(err)
	}
	restored := bridge{config: cfg}
	restored.load()
	if restored.Project != active || !restored.roots().contains(primary) || restored.state.ThreadID != "migrated" {
		t.Fatal("lost binding")
	}
	cfg.ExtraProject = ""
	removed := bridge{config: cfg}
	removed.load()
	if removed.Project != primary || removed.state.ThreadID != "" || removed.roots().contains(active) {
		t.Fatal("removed project still accessible")
	}
}
