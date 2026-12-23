# Codex 账号额度状态栏监控工具

一个用于读取 Codex 账号额度和中转站余额的桌面工具。Windows 版在通知区域显示额度，macOS 版在菜单栏显示额度并提供主窗口。

macOS 版的安装和功能说明见 [macOS README](macos/README.md)。

## 功能

- 读取当前 Codex 账号的剩余额度、账号、套餐和额度窗口。
- 在 Windows 任务栏通知区域显示圆环数字。
- 主窗口显示额度百分比、额度周期和重置时间。
- 默认每分钟自动刷新；主界面可自定义 10–3600 秒，托盘右键提供常用间隔及自定义入口。设置立即生效并在重启后保留，也支持手动刷新。
- 左键单击或右键点击托盘图标可打开同一份菜单。选择首项可打开主窗口。菜单显示两个可用周期的剩余额度和各自的本地重置时间，点击某一行可固定显示该周期。
- 关闭主窗口后继续驻留托盘，右键可以打开、刷新或退出。
- 主界面提供“开机自启”和“静默启动”按钮，托盘右键菜单也可以修改这两个设置。
- 主界面和托盘右键菜单中的“托盘显示额度”支持自动显示最低、固定显示 5 小时、固定显示每周额度；选择立即生效并在重启后保留。主窗口与托盘显示同一周期，悬停提示包含周期名称。选定周期缺失时显示暂不可用，不切换到其他周期。
- 自动识别 Codex CLI 和 Codex 桌面版安装路径。
- 可选配置飞书机器人，在 Codex 任务完成后发送通知。

## 使用方法

1. 先安装 Codex，并在当前 Windows 用户下登录 ChatGPT 账号。
2. 从 GitHub Releases 下载最新版 Windows 安装包并运行安装程序。
3. 安装完成后，可以从开始菜单或桌面快捷方式启动。
4. 关闭主窗口后，程序会继续运行在 Windows 通知区域。

如果需要完全退出，请右键通知区域中的图标并选择“退出”。

## CC Switch 账号

在主窗口或托盘菜单中勾选“显示 CC Switch 账号”，再单击托盘图标。当前账号和默认账号优先列出。每个账号显示邮箱、套餐、可用的额度周期、剩余百分比及重置时间。此功能默认关闭，开启后跟随刷新间隔更新。关闭后会隐藏列表并停止新的账号查询。

应用只读访问 `%USERPROFILE%\.cc-switch` 下的 ChatGPT 授权记录。当前账号按唯一邮箱匹配，复用 Codex 额度。其他账号仅使用在 `codex-login-stash.json` 或 `cc-switch.db` 中按账号 ID 匹配的登录状态向 ChatGPT 查询。程序不切换账号、不更新授权、不另存令牌，不将账号列表发到飞书。没有可用登录状态时，列表会显示相应提示。此功能依赖 CC Switch 本地数据格式及 Windows 自带的 SQLite。

## 启动设置

- **开机自启**：将当前程序加入当前 Windows 用户的启动项。
- **静默启动**：默认开启，可在开机自启时直接进入通知区域。手动启动时显示主窗口，已在后台运行时可从托盘菜单打开主窗口。
- 两个按钮同时位于主界面和托盘右键菜单，修改后立即生效。

## 系统要求

- Windows 10 或 Windows 11（x64）。
- 已安装并登录 Codex。
- 当前用户需要能够启动 Codex 的 `app-server`。

## Codex 程序路径识别

程序按以下顺序查找 Codex：

1. 环境变量 `CODEX_QUOTA_CODEX_PATH`。
2. npm 全局安装目录中的 Codex。
3. `%LOCALAPPDATA%\OpenAI\Codex\bin\**\codex.exe`。
4. Windows PATH 中的 `codex.exe`。

如果仍然提示找不到 `codex.exe`，可以手动指定路径：

```powershell
[Environment]::SetEnvironmentVariable(
  "CODEX_QUOTA_CODEX_PATH",
  "C:\Users\你的用户名\AppData\Local\OpenAI\Codex\bin\版本目录\codex.exe",
  "User"
)
```

设置后重新启动本工具。

## 飞书私聊

从菜单栏或托盘的“飞书私聊”进入设置。此功能独立于群通知，默认关闭。需要本机 Codex 已登录、电脑联网并保持监测应用运行。每台设备请使用独立机器人，避免多个长连接分摊事件。

1. 在飞书开放平台创建企业自建应用，添加机器人。申请应用权限 `im:message.p2p_msg:readonly`、`im:message:send_as_bot`、`im:resource`。最后一项仅接收图片时需要。
2. 在本机填写 App ID、App Secret，选择具体项目目录，保存并连接。不要使用群 Webhook 或签名密钥。凭据保存在用户配置目录，macOS 使用权限 0600 的本地明文文件，Windows 用当前用户 DPAPI 加密密钥。
3. 在飞书后台选择长连接，订阅接收消息 `im.message.receive_v1`，发布版本并限制可用范围为本人。私聊机器人发送设置页显示的配对命令。配对码有效期十分钟，失效后重新连接。解除配对会清除本机绑定，保留飞书和 Codex 聊天记录。
4. 直接私聊提问或发送一张不超过 8 MB 的 PNG、JPEG、WebP。回复会更新同一张卡片。支持 `/帮助`、`/额度`（当前官方账号）、`/新建`、`/会话`、`/接续 1`（复制上下文）、`/停止`。单次任务最长 20 分钟。

发送「会话列表」浏览项目目录及子目录的未归档会话，支持「下一页」「上一页」「搜索会话 关键词」。发送「切换到 会话名」或 `/绑定 1` 继续空闲原会话，项目目录随会话切换。多项匹配时按序号选择。发送「当前会话」「查看历史」核对绑定和最近三轮回复。运行中或状态未知时无法绑定，请避免桌面与飞书同时操作。

只接受已配对账号的单聊。默认使用 Codex 只读沙箱，仍可能读取项目之外的本机信息。请只绑定自己的账号，避免在不可信目录使用。勾选项目写入后可用 `/写入 任务描述` 请求修改，再按提示确认，仅对本次任务启用工作区写入。请勿发送机密内容。构建私聊组件需要 Go 1.25 或以上版本。

## 飞书通知

飞书通知是可选功能。程序设置页可以保存飞书自定义机器人的 Webhook。任务结束后，程序将最后一条助手回复作为一张飞书卡片发送，支持标题、加粗、列表、表格和代码块。标题为会话名。未命名时显示「【Codex】」。如果飞书明确返回关键词错误 19024，程序会加上「【Codex】」副标题再试一次。正文不附加设备名、提问或外层括号。超出单条消息大小限制时会截断并提示。“发送测试”会经过同一个 Codex `notify` 回调脚本验证配置、脚本和 Webhook 链路。

Webhook 只保存在当前用户的：

```text
%APPDATA%\CodexQuotaMonitor\config.json
```

通知脚本为 `codex-feishu-hook.ps1`。升级时安装程序会更新已启用的通知脚本，保留已有 Webhook。

## 第三方 API 余额

在主窗口点击“中转余额”，可以启用中转站余额查询。程序会读取当前 `~/.codex/config.toml`（或 `CODEX_HOME/config.toml`）中启用的 `model_provider`，并在该 provider 指向非官方地址时自动查询余额；切回官方 provider 后恢复显示 Codex 原生额度。

默认自动识别 New API 的 `/api/usage/token/` 和 Sub2API 的 `/v1/usage`，也支持使用账户 Access Token 的 New API `/api/user/self`，以及可填写 URL 和 JSON 字段路径的自定义接口。留空 Base URL 和密钥时，程序尝试使用当前 provider 的 `base_url` 和 `experimental_bearer_token` 或 `env_key` 环境变量。New API 的 Access Token、User ID 可单独填写。设置窗口提供“测试查询”按钮。

沿用 Codex 的地址和密钥、且未填写 New API 用户 ID 时，旧版保存的 Sub2API 或 New API 模式会自动识别查询接口。填写独立地址或凭证后，按所选方式查询。自动识别仅尝试上述两类 API Key 接口，失败时列出接口错误。

令牌接口按 `data.total_available` 读取剩余额度。无限额度密钥改读 `data.user_quota.total_available` 中的账户余额，字段缺失时报告查询失败。程序从站点公开 `/api/status` 读取额度换算基数、显示币种和汇率。换算配置按站点缓存，每小时更新，请求失败时复用该站点上一次成功配置。首次查询且配置不可用时，按 500000 换算并使用设置中的备用单位，默认 USD。

余额显示规则：大于 999 时显示“充足”；100 到 999 显示整数，10 到 99 显示一位小数，低于 10 显示两位小数。主窗口和悬停提示显示完整精度，托盘图标使用透明像素字遵循相同的精度规则。自定义接口默认读取 `balance` 字段，单位默认为 USD。

API 密钥和 Access Token 使用 Windows DPAPI 按当前用户加密保存在 `%APPDATA%\CodexQuotaMonitor\settings.json`。余额请求会按刷新间隔访问配置的第三方接口。

## 隐私与安全

- 本工具不保存 Codex 登录令牌。
- 当前登录账号的额度通过本机 Codex `app-server` 获取。
- 源码仓库不包含账号配置、登录凭据、Webhook、日志或诊断结果。
- 启用飞书通知后，最后一条回复会按飞书机器人的配置发送到对应群聊。

## 从源码构建

项目使用 Windows 自带的 .NET Framework C# 编译器构建，不需要额外安装 .NET SDK：

```powershell
.\build.ps1
```

构建产物为：

```text
CodexQuotaMonitor.exe
```

生成 Windows 安装程序（需安装 NSIS 3）：

```powershell
.\installer\build-installer.ps1
```

安装程序输出到：

```text
release\CodexQuotaMonitor-0.3.21-Setup.exe
```

安装为当前用户目录，不需要管理员权限；卸载入口位于 Windows 的“应用和功能”列表中。

## 开源协议

本项目采用 MIT License，详见 [LICENSE](LICENSE)。
