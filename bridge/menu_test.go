package main

import (
	"encoding/json"
	"strings"
	"testing"
)

func TestButtons(t *testing.T) {
	b := bridge{choices: []thread{{ID: "stable-id", Name: "test"}}}
	for _, spec := range []struct {
		buttons []obj
		want    string
	}{{menuButtons(), "sessions"}, {b.listButtons("**共 1"), "stable-id"}} {
		s := card("test", "test", spec.buttons...)
		if !json.Valid([]byte(s)) || !strings.Contains(s, spec.want) || !strings.Contains(s, "callback") {
			t.Fatal("missing callback")
		}
	}
}

func TestSwitchNotice(t *testing.T) {
	for _, v := range []struct {
		changed     bool
		reply, want string
	}{{true, "新项目", "成功切换到 新项目"}, {false, "保存失败", "保持原绑定"}, {false, "已是当前会话：项目", "无需切换"}, {false, "**共 2", "请选择"}} {
		title, body := notification(v.changed, "旧项目", v.reply)
		if !strings.Contains(title, v.want) || !strings.Contains(title+body, v.reply) {
			t.Fatal(title)
		}
	}
}
