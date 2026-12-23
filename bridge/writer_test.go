package main

import (
	"bufio"
	"errors"
	"io"
	"strings"
	"testing"
)

func TestResumeWriter(t *testing.T) {
	for _, v := range []struct {
		message string
		busy    bool
	}{{"thread abc already has an active writer", true}, {"permission denied", false}} {
		s := server{in: discardInput{io.Discard}, out: bufio.NewScanner(strings.NewReader(`{"id":1,"error":{"message":"` + v.message + `"}}`))}
		_, err := s.open(t.TempDir(), "abc", false)
		if err == nil || errors.Is(err, errWriter) != v.busy {
			t.Fatal(err)
		}
	}
}

type discardInput struct{ io.Writer }

func (discardInput) Close() error { return nil }
