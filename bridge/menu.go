package main

import (
	"context"
	"errors"
	larkevent "github.com/larksuite/oapi-sdk-go/v3/event"
	"github.com/larksuite/oapi-sdk-go/v3/event/dispatcher/callback"
	app "github.com/larksuite/oapi-sdk-go/v3/service/application/v6"
	"strconv"
	"strings"
	"time"
)

var actions = map[string]string{"guideMode": "/默认引导", "queueMode": "/默认排队", "queueOnce": "/改为排队", "mode": "/模式", "share": "/确认同聊", "sessions": "/会话", "quota": "/额度", "menu": "/", "current": "/当前", "history": "/历史", "new": "/新建", "stop": "/停止", "help": "/帮助", "next": "/下一页", "prev": "/上一页", "retry": "/复制并继续", "bind": "/绑定"}

// Feishu sends card callbacks in microseconds and menu events in milliseconds.
func eventMillis(raw string) (int64, error) {
	n, err := strconv.ParseInt(raw, 10, 64)
	if err != nil || n <= 0 {
		return 0, errors.New("invalid timestamp")
	}
	switch len(raw) {
	case 10:
		return n * 1000, nil
	case 13:
		return n, nil
	case 16:
		return n / 1000, nil
	case 19:
		return n / 1000000, nil
	default:
		return 0, errors.New("unknown timestamp unit")
	}
}
func (b *bridge) click(h *larkevent.EventHeader, user, key, target string) error {
	cmd := actions[key]
	if h == nil || h.AppID != b.AppID || h.EventID == "" || cmd == "" || user == "" || (key == "bind" || key == "retry" || key == "share" || key == "queueOnce") != (target != "") {
		return errors.New("invalid action")
	}
	ms, err := eventMillis(h.CreateTime)
	age := time.Since(time.UnixMilli(ms))
	if err != nil || age > 5*time.Minute || age < -time.Minute {
		return errors.New("expired action")
	}
	b.control.Lock()
	authorized := user == b.state.Owner
	b.control.Unlock()
	if !authorized {
		return errors.New("not paired")
	}
	return b.enqueue(message{id: h.EventID, user: user, text: cmd, target: target, created: ms})
}
func (b *bridge) menuEvent(_ context.Context, e *app.P2BotMenuV6) error {
	if e == nil || e.EventV2Base == nil || e.Event == nil || e.Event.Operator == nil || e.Event.Operator.OperatorId == nil {
		return nil
	}
	return b.click(e.EventV2Base.Header, value(e.Event.Operator.OperatorId.OpenId), value(e.Event.EventKey), "")
}
func (b *bridge) callbackEvent(_ context.Context, e *callback.CardActionTriggerEvent) (*callback.CardActionTriggerResponse, error) {
	r := &callback.CardActionTriggerResponse{}
	if e == nil || e.EventV2Base == nil || e.Event == nil || e.Event.Operator == nil || e.Event.Action == nil {
		return r, nil
	}
	v := e.Event.Action.Value
	key, _ := v["cmd"].(string)
	target, _ := v["thread"].(string)
	err := b.click(e.EventV2Base.Header, e.Event.Operator.OpenID, key, target)
	if key == "bind" {
		r.Toast = &callback.Toast{Type: "info", Content: "正在请求切换，请等候私聊确认"}
		if err != nil {
			r.Toast = &callback.Toast{Type: "error", Content: "请求未提交，请稍后重试"}
		}
	}
	if key != "bind" {
		return r, err
	}
	return r, nil
}
func button(label, key, id string) obj {
	return obj{"tag": "button", "text": obj{"tag": "plain_text", "content": label}, "type": "default", "behaviors": []obj{{"type": "callback", "value": obj{"cmd": key, "thread": id}}}}
}
func row(buttons ...obj) obj {
	cols := []obj{}
	for _, v := range buttons {
		cols = append(cols, obj{"tag": "column", "width": "weighted", "weight": 1, "elements": []obj{v}})
	}
	return obj{"tag": "column_set", "columns": cols}
}
func menuButtons() []obj {
	return []obj{row(button("会话列表", "sessions", ""), button("当前会话", "current", "")), row(button("最近回复", "history", ""), button("账号额度", "quota", "")), row(button("新建会话", "new", ""), button("停止任务", "stop", "")), row(button("发送方式", "mode", ""), button("使用帮助", "help", ""))}
}
func (b *bridge) listButtons(text string) []obj {
	if !strings.HasPrefix(text, "**共 ") {
		return nil
	}
	var out []obj
	for i := b.page * pageSize; i < min(len(b.choices), (b.page+1)*pageSize); i++ {
		t := b.choices[i]
		out = append(out, button(strconv.Itoa(i+1)+" · "+clip(t.label(), 24), "bind", t.ID))
	}
	nav := []obj{}
	if b.page > 0 {
		nav = append(nav, button("上一页", "prev", ""))
	}
	if (b.page+1)*pageSize < len(b.choices) {
		nav = append(nav, button("下一页", "next", ""))
	}
	if len(nav) > 0 {
		out = append(out, row(nav...))
	}
	return out
}
