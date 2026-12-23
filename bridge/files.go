package main

import (
	"context"
	"errors"
	"io"
	"net/url"
	"os"
	"path/filepath"
	"regexp"
	"strings"
)

var resourceID = regexp.MustCompile(`^[a-zA-Z0-9_-]+$`)

// Use a new private directory for each attachment. A supplied name must never
// choose the destination or overwrite an existing file.
func (a *api) download(ctx context.Context, project, id, key, name string) (string, error) {
	if !resourceID.MatchString(id) || !resourceID.MatchString(key) {
		return "", errors.New("invalid resource")
	}
	token, err := a.access(ctx)
	if err != nil {
		return "", err
	}
	res, err := a.request(ctx, "GET", "/im/v1/messages/"+url.PathEscape(id)+"/resources/"+url.PathEscape(key)+"?type=file", nil, token)
	if err != nil {
		return "", err
	}
	defer res.Body.Close()
	const limit = 30 << 20
	if res.ContentLength >= limit {
		return "", errors.New("file too large")
	}
	name = filepath.Base(strings.ReplaceAll(name, "\\", "/"))
	name = regexp.MustCompile(`[^\pL\pN._ -]`).ReplaceAllString(name, "_")
	name = strings.Trim(name, " .")
	if name == "" {
		name = "file"
	}
	dir, err := os.MkdirTemp(project, "Feishu-")
	if err != nil {
		return "", err
	}
	dest := filepath.Join(dir, "attachment-"+clip(name, 72))
	out, err := os.OpenFile(dest, os.O_CREATE|os.O_EXCL|os.O_WRONLY, 0600)
	if err != nil {
		os.Remove(dir)
		return "", err
	}
	n, err := io.Copy(out, io.LimitReader(res.Body, limit))
	closeErr := out.Close()
	if err != nil || closeErr != nil || n == 0 || n >= limit {
		os.Remove(dest)
		os.Remove(dir)
		return "", errors.New("incomplete file")
	}
	return filepath.Base(dir) + "/" + filepath.Base(dest), nil
}
