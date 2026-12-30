package main

import (
	"context"
	"encoding/json"
	im "github.com/larksuite/oapi-sdk-go/v3/service/im/v1"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"testing"
	"time"
)

func TestPair(t *testing.T) {
	b := bridge{config: config{Dir: t.TempDir(), AppID: "cli_test", Project: "test"}}
	b.load()
	m := message{user: "ou_owner", id: "m1", created: time.Now().UnixMilli(), text: "hello"}
	if ok, _ := b.accept(m); ok {
		t.Fatal("unpaired")
	}
	m.text = "/配对 " + b.pair
	if ok, newPair := b.accept(m); !ok || !newPair {
		t.Fatal("pair failed")
	}
	restarted := bridge{config: b.config}
	restarted.load()
	if ok, _ := restarted.accept(m); ok {
		t.Fatal("duplicate")
	}
	m.id = "m2"
	m.user = "ou_other"
	if ok, _ := restarted.accept(m); ok {
		t.Fatal("wrong owner")
	}
	m.user = "ou_owner"
	m.created -= 600000
	if ok, _ := restarted.accept(m); ok {
		t.Fatal("stale request")
	}
	m.created = time.Now().UnixMilli()
	if ok, _ := restarted.accept(m); !ok {
		t.Fatal("owner rejected")
	}
}
func TestPrivateOnly(t *testing.T) {
	raw := `{"event":{"sender":{"sender_type":"user","sender_id":{"open_id":"owner"}},"message":{"message_id":"m","chat_type":"p2p","message_type":"text","content":"{\"text\":\"test\"}"}}}`
	for _, s := range []string{raw, strings.Replace(raw, "p2p", "group", 1), strings.Replace(raw, `"user"`, `"bot"`, 1)} {
		var e im.P2MessageReceiveV1
		if err := json.Unmarshal([]byte(s), &e); err != nil {
			t.Fatal(err)
		}
		if _, ok := decode(&e); ok != (s == raw) {
			t.Fatal("sender filter")
		}
	}
}
func TestLiveList(t *testing.T) {
	bin := os.Getenv("BRIDGE_TEST_CLI")
	if bin == "" {
		t.Skip("no local CLI")
	}
	ctx, cancel := context.WithTimeout(context.Background(), 30*time.Second)
	defer cancel()
	dir := os.Getenv("BRIDGE_TEST_DIR")
	s, err := launch(ctx, bin, dir)
	if err != nil {
		t.Fatal(err)
	}
	defer s.close()
	rows, err := s.list(projectRoots{dir})
	if err != nil {
		t.Fatal(err)
	}
	for _, v := range rows {
		if v.ID == os.Getenv("CODEX_THREAD_ID") {
			t.Log("local thread matched")
			return
		}
	}
	t.Fatalf("no local thread in %d named threads", len(rows))
}
func TestConversation(t *testing.T) {
	if os.PathSeparator == '\\' {
		t.Skip("uses POSIX test stub")
	}
	dir := t.TempDir()
	dir, _ = filepath.EvalSymlinks(dir)
	bin := filepath.Join(dir, "mock")
	body := `#!/bin/sh
while read -r line; do
case "$line" in
 *initialize*) echo '{"id":1,"result":{}}';;
 *thread/start*|*thread/resume*) echo '{"id":2,"result":{"thread":{"id":"t","name":"Demo","cwd":"` + dir + `"}}}';;
 *turn/start*) echo '{"id":3,"result":{}}'
 echo '{"method":"item/agentMessage/delta","params":{"threadId":"t","delta":"draft"}}'
 echo '{"method":"item/completed","params":{"threadId":"t","item":{"type":"agentMessage","text":"**ok**"}}}'
 echo '{"method":"turn/completed","params":{"threadId":"t","turn":{"status":"completed"}}}';;
 *thread/read*) echo '{"id":4,"result":{"thread":{"name":"Final"}}}';;
esac
done`
	if err := os.WriteFile(bin, []byte(body), 0700); err != nil {
		t.Fatal(err)
	}
	var mu sync.Mutex
	var calls []string
	host := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		mu.Lock()
		defer mu.Unlock()
		if strings.HasPrefix(r.URL.Path, "/auth/") {
			w.Write([]byte(`{"code":0,"tenant_access_token":"fake","expire":500}`))
			return
		}
		if r.Header.Get("Authorization") != "Bearer fake" {
			t.Error("missing auth")
		}
		var data struct{ Content string }
		json.NewDecoder(r.Body).Decode(&data)
		calls = append(calls, r.Method+" "+r.URL.Path+" "+data.Content)
		w.Write([]byte(`{"code":0,"data":{"message_id":"om_1"}}`))
	}))
	defer host.Close()
	b := bridge{config: config{Dir: dir, Project: dir, Codex: bin}, client: &api{http: host.Client(), root: host.URL}}
	ctx, cancel := context.WithTimeout(context.Background(), 8*time.Second)
	defer cancel()
	b.handle(ctx, message{user: "u", text: "hello"})
	b.handle(ctx, message{user: "u", text: "again"})
	b.handle(ctx, message{user: "u", text: "/写入 test"})
	mu.Lock()
	defer mu.Unlock()
	if b.state.ThreadID != "t" || len(calls) != 5 || !strings.Contains(calls[1], "PATCH /im/v1/messages/om_1") || !strings.Contains(calls[3], "**ok**") || !strings.Contains(calls[1], "Final") || !strings.Contains(calls[4], "只读") {
		t.Fatalf("unexpected paths %v", calls)
	}
}
