package main

import (
	"context"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

func TestFile(t *testing.T) {
	host := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Query().Get("type") != "file" {
			t.Error("resource type")
		}
		w.Write([]byte("sample"))
	}))
	defer host.Close()
	a := api{root: host.URL, http: host.Client(), token: "test", expires: time.Now().Add(time.Hour)}
	dir := t.TempDir()
	for i := 0; i < 2; i++ {
		name, err := a.download(context.Background(), dir, "om_test", "file_key", "../../test.txt")
		if err != nil || !strings.HasPrefix(name, "Feishu-") || filepath.Base(name) != "attachment-test.txt" {
			t.Fatal(name, err)
		}
		b, err := os.ReadFile(filepath.Join(dir, name))
		if err != nil || string(b) != "sample" {
			t.Fatal(err)
		}
	}
}
