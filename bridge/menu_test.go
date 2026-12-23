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
