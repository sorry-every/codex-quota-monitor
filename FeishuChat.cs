using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace CodexQuotaMonitor
{
    internal sealed class FeishuChat : Form
    {
        private readonly string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CodexQuotaMonitor");
        private readonly TextBox app = new TextBox(), secret = new TextBox(), project = new TextBox();
        private readonly CheckBox write = new CheckBox();
        private readonly Label status = new Label();
        private Process child;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private class Settings
        {
            public string AppID, ProtectedSecret, Project;
            public bool AllowWrite, Enabled;
        }
        private string FileName { get { return Path.Combine(dir, "bridge.json"); } }
        private void Add(Control c, string text, int x, int y, int width, int height)
        {
            c.SetBounds(x, y, width, height);
            c.Text = text;
            Controls.Add(c);
        }
        private void ActionButton(string title, int x, int y, int w, EventHandler action)
        {
            Button button = new Button();
            Add(button, title, x, y, w, 32);
            button.Click += action;
        }
        public FeishuChat()
        {
            Text = "飞书私聊";
            Font = new Font("Microsoft YaHei UI", 9F);
            ClientSize = new Size(534, 352);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Add(new Label(), "连接飞书应用机器人", 22, 16, 465, 26);
            Add(new Label(), "仅接受已配对账号的私聊。应用密钥由当前 Windows 用户加密保存。", 22, 48, 496, 24);
            Add(new Label(), "App ID", 22, 86, 90, 25);
            Add(app, "", 120, 82, 386, 26);
            Add(new Label(), "App Secret", 22, 125, 94, 25);
            secret.UseSystemPasswordChar = true;
            Add(secret, "", 120, 121, 386, 26);
            Add(new Label(), "项目目录", 22, 164, 90, 25);
            Add(project, "", 120, 160, 300, 26);
            ActionButton("选择…", 430, 156, 76, delegate {
                using (var picker = new FolderBrowserDialog())
                    if (picker.ShowDialog(this) == DialogResult.OK) project.Text = picker.SelectedPath;
            });
            Add(write, "允许申请写入及同聊（同聊沿用桌面权限）", 120, 198, 380, 24);
            Add(status, "尚未连接。保存后，请在飞书私聊机器人完成配对。", 22, 236, 492, 48);
            ActionButton("解除配对", 22, 298, 98, delegate {
                Disconnect();
                try { File.Delete(Path.Combine(dir, "bridge-state.json")); status.Text = "已解除配对。"; }
                catch { status.Text = "无法解除配对。"; }
            });
            ActionButton("断开", 286, 298, 88, delegate { Disconnect(); });
            ActionButton("保存并连接", 387, 298, 119, delegate { Connect(); });
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            };
            try {
                if (!File.Exists(FileName)) return;
                var c = json.Deserialize<Settings>(File.ReadAllText(FileName));
                app.Text = c.AppID;
                secret.Text = Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(c.ProtectedSecret), null, DataProtectionScope.CurrentUser));
                project.Text = c.Project;
                write.Checked = c.AllowWrite;
                if (c.Enabled) Connect();
            } catch { status.Text = "读取配置失败，请重新填写。"; }
        }
        private void Stop()
        {
            var p = child; child = null;
            if (p == null) return;
            try { p.StandardInput.Close(); if (!p.WaitForExit(1500)) p.Kill(); } catch { }
            p.Dispose();
        }
        protected override void Dispose(bool disposing) { if (disposing) Stop(); base.Dispose(disposing); }
        private void Disconnect()
        {
            Stop();
            try {
                if (File.Exists(FileName)) {
                    var c = json.Deserialize<Settings>(File.ReadAllText(FileName));
                    c.Enabled = false;
                    File.WriteAllText(FileName, json.Serialize(c));
                }
                status.Text = "已断开。";
            } catch { status.Text = "已停止本次连接，但未能保存断开设置。"; }
        }
        private void Connect()
        {
            if (!app.Text.Trim().StartsWith("cli_") || secret.Text.Trim().Length == 0 || !Directory.Exists(project.Text)) {
                status.Text = "请填写自建应用凭据并选择有效项目目录。"; return;
            }
            Stop();
            try {
                string cli = CodexExecutableResolver.Find();
                var c = new Settings { AppID = app.Text.Trim(), Project = Path.GetFullPath(project.Text), AllowWrite = write.Checked, Enabled = true,
                    ProtectedSecret = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(secret.Text.Trim()), null, DataProtectionScope.CurrentUser)) };
                Directory.CreateDirectory(dir);
                File.WriteAllText(FileName, json.Serialize(c));
                var proc = new Process();
                proc.StartInfo = new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"FeishuBridge.exe")) {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                    RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
                };
                proc.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) {
                    if (e.Data == null || !IsHandleCreated) return;
                    try { BeginInvoke((Action)delegate { if (child == proc) status.Text = e.Data; }); } catch (InvalidOperationException) { }
                };
                var handle = Handle;
                proc.Start();
                child = proc;
                status.Text = "正在连接飞书…";
                proc.BeginOutputReadLine();
                var bytes = Encoding.UTF8.GetBytes(json.Serialize(new { c.AppID, c.Project, c.AllowWrite, Secret = secret.Text.Trim(), Dir = dir, Codex = cli }) + "\n");
                proc.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                proc.StandardInput.BaseStream.Flush();
            } catch { Stop(); status.Text = "连接失败，请检查 Codex 安装和本地配置。"; }
        }
    }
}
