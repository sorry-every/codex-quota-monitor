# Codex Quota Monitor for macOS

原生菜单栏应用会读取当前 Codex 账号额度，或读取当前 Codex 配置中的中转站余额。主窗口提供手动刷新、额度周期选择和中转站设置。关闭窗口后应用继续在菜单栏运行，每 60 秒刷新一次。

中转站支持自动识别 New API 令牌余额和 Sub2API，也支持 New API 账户及自定义 JSON 接口。地址和密钥留空时使用当前 Codex provider 配置。手动填写的密钥存储在 macOS 钥匙串中。

主窗口中的“飞书通知”可填写消息中显示的设备名，保存飞书自定义机器人的 Webhook、启用 Codex 任务完成/失败通知，并发送测试消息。通知正文按两行展示，第一行为 `【设备名】`，第二行为 `【Codex 最后一条回复】`，不附加字段标签。Webhook 保存在 macOS 钥匙串。启用时会备份 `~/.codex/config.toml`，并串接保留现有的 Codex `notify` 命令。

## 安装

需要 macOS 13 或更新版本、Python 3 和 Apple Command Line Tools。克隆仓库后在终端执行：

```sh
cd macos
./install.sh
```

应用安装到当前用户的“应用程序”文件夹并自动启动。重新安装前请从菜单栏选择“退出”。点击菜单栏中的余额，再选择“打开主窗口”可打开界面。

程序默认查找 `/Applications/ChatGPT.app` 内的 Codex CLI，可通过环境变量 `CODEX_QUOTA_CODEX_PATH` 指定其他路径。Codex 配置默认位于 `~/.codex`，也支持 `CODEX_HOME`。

当前 macOS 版本的刷新间隔为 60 秒，开机自启尚未移植。
