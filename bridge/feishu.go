package main

import (
	"bytes"
	"context"
	"encoding/base64"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"net/url"
	"regexp"
	"strings"
	"sync"
	"time"
)

type obj = map[string]any
type api struct {
	root, id, secret string
	http             *http.Client
	mu               sync.Mutex
	token            string
	expires          time.Time
}
type response struct {
	Code              int
	TenantAccessToken string `json:"tenant_access_token"`
	Expire            int
	Data              struct {
		MessageID string `json:"message_id"`
	}
}

func (a *api) request(ctx context.Context, method, path string, payload any, auth string) (*http.Response, error) {
	var b []byte
	if payload != nil {
		b, _ = json.Marshal(payload)
	}
	req, err := http.NewRequestWithContext(ctx, method, a.root+path, bytes.NewReader(b))
	if err != nil {
		return nil, err
	}
	if auth != "" {
		req.Header.Set("Authorization", "Bearer "+auth)
	}
	req.Header.Set("Content-Type", "application/json; charset=utf-8")
	res, err := a.http.Do(req)
	if err != nil {
		return nil, err
	}
	if res.StatusCode/100 != 2 {
		res.Body.Close()
		return nil, fmt.Errorf("HTTP %d", res.StatusCode)
	}
	return res, nil
}
func (a *api) call(ctx context.Context, method, path string, payload any, auth string) (response, error) {
	var data response
	data.Code = -1
	res, err := a.request(ctx, method, path, payload, auth)
	if err != nil {
		return data, err
	}
	defer res.Body.Close()
	if json.NewDecoder(io.LimitReader(res.Body, 1<<20)).Decode(&data) != nil || data.Code != 0 {
		return data, fmt.Errorf("Feishu %d", data.Code)
	}
	return data, nil
}
func (a *api) access(ctx context.Context) (string, error) {
	a.mu.Lock()
	defer a.mu.Unlock()
	if time.Now().Before(a.expires) {
		return a.token, nil
	}
	r, err := a.call(ctx, "POST", "/auth/v3/tenant_access_token/internal", obj{"app_id": a.id, "app_secret": a.secret}, "")
	if err != nil || r.TenantAccessToken == "" {
		return "", errors.New("auth failed")
	}
	a.token = r.TenantAccessToken
	a.expires = time.Now().Add(time.Duration(r.Expire-120) * time.Second)
	return a.token, nil
}

var mention = regexp.MustCompile(`(?i)<(/?at\b)`)

func clip(s string, n int) string {
	r := []rune(s)
	if len(r) > n {
		return string(r[:n-1]) + "…"
	}
	return s
}
func card(title, text string, buttons ...obj) string {
	text = mention.ReplaceAllString(text, "&#60;$1")
	if len(text) > 14000 {
		for len(text) > 13900 {
			text = clip(text, len([]rune(text))*9/10)
		}
		text += "\n\n…内容已截断，请在 Codex 查看完整回复。"
	}
	b, _ := json.Marshal(obj{"schema": "2.0", "config": obj{"update_multi": true},
		"header": obj{"template": "blue", "title": obj{"tag": "plain_text", "content": clip(strings.Join(strings.Fields(title), " "), 80)}},
		"body":   obj{"elements": append([]obj{{"tag": "markdown", "content": text}}, buttons...)}})
	return string(b)
}

// All replies go to the bound user's private chat. No incoming chat ID is used.
func (a *api) send(ctx context.Context, owner, id, title, text string, buttons ...obj) (string, error) {
	tok, err := a.access(ctx)
	if err != nil {
		return "", err
	}
	content := card(title, text, buttons...)
	if id != "" {
		_, err = a.call(ctx, "PATCH", "/im/v1/messages/"+url.PathEscape(id), obj{"content": content}, tok)
		return id, err
	}
	r, err := a.call(ctx, "POST", "/im/v1/messages?receive_id_type=open_id", obj{"receive_id": owner, "msg_type": "interactive", "content": content}, tok)
	if err == nil && r.Data.MessageID == "" {
		err = errors.New("missing ID")
	}
	return r.Data.MessageID, err
}
func (a *api) image(ctx context.Context, id, key string) (string, error) {
	tok, err := a.access(ctx)
	if err != nil {
		return "", err
	}
	res, err := a.request(ctx, "GET", "/im/v1/messages/"+url.PathEscape(id)+"/resources/"+url.PathEscape(key)+"?type=image", nil, tok)
	if err != nil {
		return "", err
	}
	defer res.Body.Close()
	const max = 8 << 20
	b, err := io.ReadAll(io.LimitReader(res.Body, max+1))
	typ := http.DetectContentType(b)
	if err != nil || len(b) > max || (typ != "image/png" && typ != "image/jpeg" && typ != "image/webp") {
		return "", errors.New("invalid image")
	}
	return "data:" + typ + ";base64," + base64.StdEncoding.EncodeToString(b), nil
}
