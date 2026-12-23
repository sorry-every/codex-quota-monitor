using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using Microsoft.Win32;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyVersion("0.3.15.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.3.15.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("0.3.15")]
[assembly: System.Reflection.AssemblyProduct("Codex Quota Monitor")]

namespace CodexQuotaMonitor
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length >= 3 && string.Equals(args[0], "--render-icon", StringComparison.OrdinalIgnoreCase))
            {
                int iconValue;
                if (!int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out iconValue))
                {
                    iconValue = 50;
                }
                RenderTrayIcon(Math.Max(0, Math.Min(100, iconValue)), args[2]);
                return;
            }

            if (args.Length >= 2 && string.Equals(args[0], "--diagnostics", StringComparison.OrdinalIgnoreCase))
            {
                RunDiagnostics(args[1]);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool isFirstInstance;
            using (Mutex singleInstance = new Mutex(true, "Local\\CodexQuotaMonitor.SingleInstance", out isFirstInstance))
            {
                if (!isFirstInstance)
                {
                    return;
                }
                bool silentStart = HasArgument(args, "--silent")
                    || (HasArgument(args, "--startup") && StartupSettings.ReadSilentStart());
                if (silentStart)
                {
                    using (MainForm form = new MainForm(true))
                    using (ApplicationContext context = new ApplicationContext())
                    {
                        form.Disposed += delegate { context.ExitThread(); };
                        Application.Run(context);
                    }
                }
                else
                {
                    Application.Run(new MainForm(false));
                }
            }
        }

        private static bool HasArgument(string[] args, string expected)
        {
            foreach (string arg in args)
            {
                if (string.Equals(arg, expected, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static void RunDiagnostics(string outputPath)
        {
            CodexDataService service = new CodexDataService();
            Dictionary<string, object> report = new Dictionary<string, object>();

            try
            {
                QuotaSnapshot snapshot = service.FetchAsync().GetAwaiter().GetResult();
                report["ok"] = true;
                report["plan"] = snapshot.Plan;
                if (snapshot.IsBalance)
                {
                    report["balance"] = snapshot.BalanceAmount;
                    report["unit"] = snapshot.BalanceUnit;
                }
                else
                {
                    report["remainingPercent"] = snapshot.RemainingPercent;
                    report["window"] = snapshot.WindowLabel;
                    report["hasResetTime"] = snapshot.ResetsAt.HasValue;
                }
            }
            catch (Exception ex)
            {
                report["ok"] = false;
                report["error"] = ex.Message;
            }
            finally
            {
                service.Dispose();
            }

            string fullPath = Path.GetFullPath(outputPath);
            string directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            JavaScriptSerializer serializer = new JavaScriptSerializer();
            File.WriteAllText(fullPath, serializer.Serialize(report));
        }

        private static void RenderTrayIcon(int value, string outputPath)
        {
            string fullPath = Path.GetFullPath(outputPath);
            string directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            using (Icon icon = TrayIconFactory.Create(value))
            using (Bitmap bitmap = icon.ToBitmap())
            {
                bitmap.Save(fullPath, System.Drawing.Imaging.ImageFormat.Png);
            }
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly Color _pageColor = Color.FromArgb(247, 249, 252);
        private readonly Color _cardColor = Color.White;
        private readonly Color _textColor = Color.FromArgb(24, 31, 44);
        private readonly Color _mutedColor = Color.FromArgb(103, 112, 127);
        private readonly Font _uiFont = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);
        private readonly Font _titleFont = new Font("Microsoft YaHei UI", 16F, FontStyle.Bold);
        private readonly Font _smallBoldFont = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);

        private readonly QuotaRingControl _quotaRing;
        private readonly Label _accountLabel;
        private readonly Label _planLabel;
        private readonly Label _statusLabel;
        private readonly Label _windowLabel;
        private readonly Label _resetLabel;
        private readonly Label _lastUpdatedLabel;
        private readonly Button _refreshButton;
        private readonly CheckBox _trayToggle;
        private readonly Button _autoStartButton;
        private readonly Button _silentStartButton;
        private readonly Button _balanceSettingsButton;
        private readonly TextBox _feishuWebhookBox;
        private readonly Label _feishuStatusLabel;
        private readonly Button _saveFeishuButton;
        private readonly Button _testFeishuButton;
        private readonly NotifyIcon _notifyIcon;
        private readonly ToolStripMenuItem _menuOpen;
        private readonly ToolStripMenuItem[] _trayPeriods = new ToolStripMenuItem[2];
        private readonly ToolStripMenuItem _menuAccounts;
        private readonly CheckBox _accountsToggle;
        private readonly ToolStripSeparator _accountAnchor = new ToolStripSeparator();
        private readonly List<ToolStripItem> _accountItems = new List<ToolStripItem>();
        private int _accountGeneration;
        private bool _readingAccounts;
        private readonly ToolStripMenuItem _menuRefresh;
        private readonly ToolStripMenuItem _menuFeishu;
        private readonly ToolStripMenuItem _menuAutoStart;
        private readonly ToolStripMenuItem _menuSilentStart;
        private readonly System.Windows.Forms.Timer _refreshTimer;

        private CodexDataService _dataService;
        private Icon _dynamicTrayIcon;
        private bool _isRefreshing;
        private bool _allowExit;
        private bool _shownBackgroundNotice;
        private bool _updatingStartupSettings;
        private readonly ComboBox _quotaModeBox;
        private readonly ToolStripMenuItem[] _quotaModeItems = new ToolStripMenuItem[3];
        private string _quotaMode = StartupSettings.ReadQuotaMode();
        private bool _syncingQuotaMode;
        private QuotaSnapshot _lastSnapshot;
        private static readonly string[] QuotaModes = { "auto", "fiveHour", "weekly" };
        private static readonly string[] QuotaModeLabels = { "自动显示最低额度", "固定显示 5 小时额度", "固定显示每周额度" };
        private readonly NumericUpDown _refreshSecondsBox;
        private int _refreshSeconds = StartupSettings.ReadRefreshSeconds();
        private bool _syncingRefreshInterval;
        private readonly ToolStripMenuItem[] _intervalItems = new ToolStripMenuItem[5];
        private static readonly int[] IntervalPresets = { 30, 60, 120, 300, 600 };

        public MainForm(bool silentStart)
        {
            Text = "Codex Quota";
            Font = _uiFont;
            BackColor = _pageColor;
            ForeColor = _textColor;
            ClientSize = new Size(430, 844);
            MinimumSize = new Size(446, 883);
            MaximumSize = new Size(446, 883);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;

            Panel header = new Panel();
            header.BackColor = _cardColor;
            header.Dock = DockStyle.Top;
            header.Height = 92;
            Controls.Add(header);

            Panel logo = new Panel();
            logo.BackColor = Color.FromArgb(31, 41, 55);
            logo.Location = new Point(24, 24);
            logo.Size = new Size(44, 44);
            logo.Paint += delegate(object sender, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (Pen pen = new Pen(Color.White, 3F))
                {
                    e.Graphics.DrawArc(pen, 10, 10, 24, 24, -90, 275);
                }
            };
            header.Controls.Add(logo);

            Label title = new Label();
            title.Text = "Codex Quota";
            title.Font = _titleFont;
            title.AutoSize = true;
            title.Location = new Point(82, 18);
            header.Controls.Add(title);

            _accountLabel = new Label();
            _accountLabel.Text = "正在读取当前 Codex 账号…";
            _accountLabel.ForeColor = _mutedColor;
            _accountLabel.AutoEllipsis = true;
            _accountLabel.Location = new Point(84, 52);
            _accountLabel.Size = new Size(315, 24);
            header.Controls.Add(_accountLabel);

            RoundedPanel card = new RoundedPanel();
            card.BackColor = _cardColor;
            card.BorderColor = Color.FromArgb(226, 231, 239);
            card.Location = new Point(20, 112);
            card.Size = new Size(390, 355);
            Controls.Add(card);

            _quotaRing = new QuotaRingControl();
            _quotaRing.Location = new Point(80, 20);
            _quotaRing.Size = new Size(230, 230);
            _quotaRing.RemainingPercent = null;
            card.Controls.Add(_quotaRing);

            _statusLabel = new Label();
            _statusLabel.Text = "正在同步";
            _statusLabel.Font = _smallBoldFont;
            _statusLabel.TextAlign = ContentAlignment.MiddleCenter;
            _statusLabel.BackColor = Color.FromArgb(232, 236, 242);
            _statusLabel.ForeColor = _textColor;
            _statusLabel.Location = new Point(145, 243);
            _statusLabel.Size = new Size(100, 28);
            card.Controls.Add(_statusLabel);

            _windowLabel = new Label();
            _windowLabel.Text = "当前 Codex 剩余额度";
            _windowLabel.TextAlign = ContentAlignment.MiddleCenter;
            _windowLabel.Location = new Point(25, 278);
            _windowLabel.Size = new Size(340, 24);
            card.Controls.Add(_windowLabel);

            _resetLabel = new Label();
            _resetLabel.Text = "正在获取额度周期";
            _resetLabel.ForeColor = _mutedColor;
            _resetLabel.TextAlign = ContentAlignment.MiddleCenter;
            _resetLabel.Location = new Point(25, 306);
            _resetLabel.Size = new Size(340, 24);
            card.Controls.Add(_resetLabel);

            RoundedPanel settings = new RoundedPanel();
            settings.BackColor = _cardColor;
            settings.BorderColor = Color.FromArgb(226, 231, 239);
            settings.Location = new Point(20, 484);
            settings.Size = new Size(390, 304);
            Controls.Add(settings);

            _trayToggle = new CheckBox();
            _trayToggle.Text = "在任务栏通知区域显示";
            _trayToggle.Checked = true;
            _trayToggle.AutoSize = true;
            _trayToggle.Location = new Point(18, 12);
            _trayToggle.CheckedChanged += OnTrayToggleChanged;
            settings.Controls.Add(_trayToggle);

            _accountsToggle = new CheckBox {
                Text = "显示 CC Switch 账号", AutoSize = true,
                Location = new Point(208, 12), Checked = StartupSettings.ReadAccountsVisible(),
                AutoCheck = false
            };
            _accountsToggle.Click += delegate { SetAccountsVisible(!_accountsToggle.Checked); };
            settings.Controls.Add(_accountsToggle);

            _autoStartButton = CreateStartupButton(
                StartupSettings.IsEnabled() ? "开机自启：已开启" : "开机自启：未开启",
                new Point(18, 40),
                new Size(128, 34));
            _autoStartButton.Click += delegate
            {
                ApplyStartupSettings(!StartupSettings.IsEnabled(), StartupSettings.ReadSilentStart());
            };
            settings.Controls.Add(_autoStartButton);

            _silentStartButton = CreateStartupButton(
                StartupSettings.ReadSilentStart() ? "静默启动：已开启" : "静默启动：未开启",
                new Point(154, 40),
                new Size(128, 34));
            _silentStartButton.Click += delegate
            {
                ApplyStartupSettings(StartupSettings.IsEnabled(), !StartupSettings.ReadSilentStart());
            };
            settings.Controls.Add(_silentStartButton);

            _planLabel = new Label();
            _planLabel.Text = RefreshIntervalDescription();
            _planLabel.ForeColor = _mutedColor;
            _planLabel.AutoSize = true;
            _planLabel.Location = new Point(18, 76);
            settings.Controls.Add(_planLabel);

            _refreshButton = new Button();
            _refreshButton.Text = "立即刷新";
            _refreshButton.FlatStyle = FlatStyle.Flat;
            _refreshButton.FlatAppearance.BorderColor = Color.FromArgb(199, 207, 219);
            _refreshButton.Location = new Point(290, 40);
            _refreshButton.Size = new Size(82, 34);
            _refreshButton.Click += delegate { RefreshQuotaAsync(); };
            settings.Controls.Add(_refreshButton);

            Label feishuTitle = new Label();
            feishuTitle.Text = "完成任务后通知飞书";
            feishuTitle.Font = _smallBoldFont;
            feishuTitle.AutoSize = true;
            feishuTitle.Location = new Point(18, 99);
            settings.Controls.Add(feishuTitle);

            _feishuWebhookBox = new TextBox();
            _feishuWebhookBox.Location = new Point(18, 120);
            _feishuWebhookBox.Size = new Size(354, 28);
            _feishuWebhookBox.Font = new Font("Consolas", 9F);
            _feishuWebhookBox.UseSystemPasswordChar = true;
            settings.Controls.Add(_feishuWebhookBox);

            _saveFeishuButton = new Button();
            _saveFeishuButton.Text = "保存并启用";
            _saveFeishuButton.FlatStyle = FlatStyle.Flat;
            _saveFeishuButton.FlatAppearance.BorderColor = Color.FromArgb(199, 207, 219);
            _saveFeishuButton.Location = new Point(18, 156);
            _saveFeishuButton.Size = new Size(110, 34);
            _saveFeishuButton.Click += SaveFeishuSettings;
            settings.Controls.Add(_saveFeishuButton);

            _testFeishuButton = new Button();
            _testFeishuButton.Text = "发送测试";
            _testFeishuButton.FlatStyle = FlatStyle.Flat;
            _testFeishuButton.FlatAppearance.BorderColor = Color.FromArgb(199, 207, 219);
            _testFeishuButton.Location = new Point(140, 156);
            _testFeishuButton.Size = new Size(95, 34);
            _testFeishuButton.Click += SendFeishuTestAsync;
            settings.Controls.Add(_testFeishuButton);

            _feishuStatusLabel = new Label();
            _feishuStatusLabel.Text = "可选：配置后，Codex 完成或失败时会发送通知。";
            _feishuStatusLabel.ForeColor = _mutedColor;
            _feishuStatusLabel.AutoEllipsis = true;
            _feishuStatusLabel.Location = new Point(18, 196);
            _feishuStatusLabel.Size = new Size(354, 24);
            settings.Controls.Add(_feishuStatusLabel);

            // Dedicated row keeps the quota selector clear of existing controls.
            Label quotaModeLabel = new Label();
            quotaModeLabel.Text = "托盘显示额度";
            quotaModeLabel.Location = new Point(18, 229);
            quotaModeLabel.Size = new Size(100, 24);
            settings.Controls.Add(quotaModeLabel);
            _quotaModeBox = new ComboBox();
            _quotaModeBox.DropDownStyle = ComboBoxStyle.DropDownList;
            _quotaModeBox.Location = new Point(122, 225);
            _quotaModeBox.Size = new Size(160, 28);
            _quotaModeBox.Items.AddRange(QuotaModeLabels);
            _quotaModeBox.SelectedIndexChanged += delegate
            {
                if (!_syncingQuotaMode && _quotaModeBox.SelectedIndex >= 0)
                    ChangeQuotaMode(QuotaModes[_quotaModeBox.SelectedIndex]);
            };
            settings.Controls.Add(_quotaModeBox);

            _balanceSettingsButton = new Button();
            _balanceSettingsButton.Text = "中转余额";
            _balanceSettingsButton.FlatStyle = FlatStyle.Flat;
            _balanceSettingsButton.FlatAppearance.BorderColor = Color.FromArgb(199, 207, 219);
            _balanceSettingsButton.Location = new Point(290, 225);
            _balanceSettingsButton.Size = new Size(82, 28);
            _balanceSettingsButton.Click += delegate { ShowThirdPartyBalanceSettings(); };
            settings.Controls.Add(_balanceSettingsButton);

            Label intervalLabel = new Label();
            intervalLabel.Text = "刷新间隔（秒）";
            intervalLabel.Location = new Point(18, 269);
            intervalLabel.Size = new Size(100, 24);
            settings.Controls.Add(intervalLabel);
            _refreshSecondsBox = new NumericUpDown();
            _refreshSecondsBox.Minimum = 10;
            _refreshSecondsBox.Maximum = 3600;
            _refreshSecondsBox.Location = new Point(122, 265);
            _refreshSecondsBox.Size = new Size(250, 28);
            _refreshSecondsBox.Value = _refreshSeconds;
            _refreshSecondsBox.ValueChanged += delegate
            {
                if (!_syncingRefreshInterval) ChangeRefreshInterval((int)_refreshSecondsBox.Value);
            };
            settings.Controls.Add(_refreshSecondsBox);

            _lastUpdatedLabel = new Label();
            _lastUpdatedLabel.Text = "";
            _lastUpdatedLabel.ForeColor = _mutedColor;
            _lastUpdatedLabel.TextAlign = ContentAlignment.MiddleCenter;
            _lastUpdatedLabel.Location = new Point(20, 796);
            _lastUpdatedLabel.Size = new Size(390, 20);
            Controls.Add(_lastUpdatedLabel);

            string savedWebhook = FeishuNotifier.ReadWebhook();
            if (!string.IsNullOrEmpty(savedWebhook))
            {
                _feishuWebhookBox.Text = savedWebhook;
                _feishuStatusLabel.Text = "已检测到 Webhook；点击“保存并启用”即可更新 Codex 配置。";
            }

            ContextMenuStrip trayMenu = new ContextMenuStrip();
            trayMenu.Font = _uiFont;
            _menuOpen = new ToolStripMenuItem("打开 Codex Quota");
            _menuOpen.Click += delegate { ShowWindow(); };
            trayMenu.Items.Add(_menuOpen);
            for (int i = 0; i < _trayPeriods.Length; i++)
            {
                var period = new ToolStripMenuItem { Available = false };
                period.Click += delegate { if (period.Tag != null) ChangeQuotaMode((string)period.Tag); };
                _trayPeriods[i] = period;
                trayMenu.Items.Add(period);
            }
            trayMenu.Items.Add(_accountAnchor);
            _menuRefresh = new ToolStripMenuItem("立即刷新");
            _menuRefresh.Click += delegate { RefreshQuotaAsync(); };
            trayMenu.Items.Add(_menuRefresh);
            ToolStripMenuItem quotaMenu = new ToolStripMenuItem("托盘显示额度");
            for (int i = 0; i < QuotaModes.Length; i++)
            {
                string mode = QuotaModes[i];
                _quotaModeItems[i] = new ToolStripMenuItem(QuotaModeLabels[i]);
                _quotaModeItems[i].Click += delegate { ChangeQuotaMode(mode); };
                quotaMenu.DropDownItems.Add(_quotaModeItems[i]);
            }
            trayMenu.Items.Add(quotaMenu);
            _menuAccounts = new ToolStripMenuItem("显示 CC Switch 账号") { Checked = _accountsToggle.Checked };
            _menuAccounts.Click += delegate { SetAccountsVisible(!_menuAccounts.Checked); };
            trayMenu.Items.Add(_menuAccounts);
            SyncQuotaModeControls();
            ToolStripMenuItem intervalMenu = new ToolStripMenuItem("自动刷新间隔");
            for (int i = 0; i < IntervalPresets.Length; i++)
            {
                int seconds = IntervalPresets[i];
                _intervalItems[i] = new ToolStripMenuItem(seconds < 60 ? seconds + " 秒" : seconds / 60 + " 分钟");
                _intervalItems[i].Click += delegate { ChangeRefreshInterval(seconds); };
                intervalMenu.DropDownItems.Add(_intervalItems[i]);
            }
            ToolStripMenuItem customInterval = new ToolStripMenuItem("自定义（10–3600 秒）…");
            customInterval.Click += delegate { ShowWindow(); _refreshSecondsBox.Focus(); };
            intervalMenu.DropDownItems.Add(customInterval);
            trayMenu.Items.Add(intervalMenu);
            _menuAutoStart = new ToolStripMenuItem("开机自动启动");
            _menuAutoStart.Click += delegate
            {
                ApplyStartupSettings(!StartupSettings.IsEnabled(), StartupSettings.ReadSilentStart());
            };
            trayMenu.Items.Add(_menuAutoStart);
            _menuSilentStart = new ToolStripMenuItem("静默启动（仅托盘）");
            _menuSilentStart.Click += delegate
            {
                ApplyStartupSettings(StartupSettings.IsEnabled(), !StartupSettings.ReadSilentStart());
            };
            trayMenu.Items.Add(_menuSilentStart);
            _menuFeishu = new ToolStripMenuItem("飞书通知设置");
            _menuFeishu.Click += delegate { ShowFeishuSettings(); };
            trayMenu.Items.Add(_menuFeishu);
            trayMenu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出");
            exitItem.Click += delegate { ExitApplication(); };
            trayMenu.Items.Add(exitItem);

            _notifyIcon = new NotifyIcon();
            _notifyIcon.Text = "Codex Quota · 正在读取额度";
            _notifyIcon.ContextMenuStrip = trayMenu;
            _notifyIcon.Visible = true;
            _notifyIcon.MouseClick += OpenTrayMenu;
            UpdateTrayIcon(null, null);
            UpdateStartupControls();

            _refreshTimer = new System.Windows.Forms.Timer();
            _refreshTimer.Interval = _refreshSeconds * 1000;
            _refreshTimer.Tick += delegate { RefreshQuotaAsync(); };
            _refreshTimer.Start();
            SyncRefreshIntervalControls();

            _dataService = new CodexDataService();
            if (silentStart)
            {
                Application.Idle += RefreshOnStartup;
            }
            else
            {
                Shown += delegate { RefreshQuotaAsync(); };
            }
            FormClosing += OnFormClosing;
            Resize += OnResize;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Application.Idle -= RefreshOnStartup;
                _refreshTimer.Dispose();
                _notifyIcon.Visible = false;
                _notifyIcon.ContextMenuStrip.Dispose();
                _notifyIcon.Dispose();
                if (_dynamicTrayIcon != null)
                {
                    _dynamicTrayIcon.Dispose();
                    _dynamicTrayIcon = null;
                }
                if (_dataService != null)
                {
                    _dataService.Dispose();
                    _dataService = null;
                }
                _uiFont.Dispose();
                _titleFont.Dispose();
                _smallBoldFont.Dispose();
            }

            base.Dispose(disposing);
        }

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr handle);

        private void OpenTrayMenu(object sender, MouseEventArgs e)
        {
            // Right clicks are already handled by NotifyIcon.ContextMenuStrip.
            if (e.Button != MouseButtons.Left) return;
            var menu = _notifyIcon.ContextMenuStrip;
            if (menu.Visible) { menu.Close(); return; }
            menu.Show(Cursor.Position);
            SetForegroundWindow(menu.Handle);
        }

        private void UpdatePeriodMenu()
        {
            var periods = CCSwitch.Periods(_lastSnapshot);
            if (periods.Count > 0)
            {
                var selected = CodexDataService.SelectWindow(_lastSnapshot.Windows, _quotaMode);
                long minutes = selected == null || !selected.ContainsKey("windowDurationMins") ? 0 : Convert.ToInt64(selected["windowDurationMins"]);
                periods.Sort((a, b) => (b.WindowMinutes == minutes).CompareTo(a.WindowMinutes == minutes));
                for (int i = 0; i < periods.Count; i++)
                {
                    var w = periods[i];
                    var item = _trayPeriods[i];
                    item.Text = w.WindowLabel + "额度  " + w.RemainingPercent + "%  ·  " + CCSwitch.Reset(w);
                    item.Checked = selected != null && i == 0;
                    item.Tag = w.WindowMinutes == 300 ? "fiveHour" : w.WindowMinutes == 10080 ? "weekly" : null;
                    item.Enabled = item.Tag != null;
                }
            }
            for (int i = 0; i < _trayPeriods.Length; i++) _trayPeriods[i].Available = i < periods.Count;
        }

        private void SetAccountsVisible(bool enabled)
        {
            try { StartupSettings.SaveAccountsVisible(enabled); }
            catch (Exception) { MessageBox.Show(this, "无法保存 CC Switch 显示设置。"); return; }
            _menuAccounts.Checked = enabled;
            _accountsToggle.Checked = enabled;
            _accountGeneration++;
            if (enabled) RefreshAccountsAsync();
            else RenderAccounts(null, null);
        }

        private async void RefreshAccountsAsync()
        {
            if (!_menuAccounts.Checked || IsDisposed || _readingAccounts) return;
            int generation = _accountGeneration;
            var active = _lastSnapshot;
            _readingAccounts = true;
            if (_accountItems.Count == 0) RenderAccounts(null, "正在读取 CC Switch 账号…");
            List<AccountRow> accounts = null;
            string notice = "授权中心暂无 ChatGPT 账号";
            try
            {
                accounts = await Task.Run(() => CCSwitch.Read(CCSwitch.DirectoryPath, active, CCSwitch.Query));
            }
            catch (FileNotFoundException) { notice = "未找到 CC Switch 的 ChatGPT 授权记录"; }
            catch (DirectoryNotFoundException) { notice = "未找到 CC Switch 配置目录"; }
            catch (Exception) { notice = "暂时无法读取 CC Switch 账号"; }
            finally { _readingAccounts = false; }
            if (IsDisposed || !_menuAccounts.Checked) return;
            if (generation != _accountGeneration || !String.Equals(active == null ? null : active.Email,
                _lastSnapshot == null ? null : _lastSnapshot.Email, StringComparison.OrdinalIgnoreCase))
            {
                RefreshAccountsAsync();
                return;
            }
            RenderAccounts(accounts, notice);
        }

        private void RenderAccounts(List<AccountRow> accounts, string notice)
        {
            var menu = _notifyIcon.ContextMenuStrip;
            menu.SuspendLayout();
            try
            {
                foreach (var item in _accountItems) { menu.Items.Remove(item); item.Dispose(); }
                _accountItems.Clear();
                if (accounts == null && notice == null) return;
                _accountItems.Add(new ToolStripSeparator());
                _accountItems.Add(new ToolStripLabel(accounts == null || accounts.Count == 0 ? notice :
                    "CC Switch · ChatGPT  (" + accounts.Count + ")") { Font = _smallBoldFont });
                if (accounts != null)
                    foreach (var account in accounts) _accountItems.Add(new AccountMenuRow(account));
                int index = menu.Items.IndexOf(_accountAnchor);
                foreach (var item in _accountItems) menu.Items.Insert(index++, item);
            }
            finally { menu.ResumeLayout(true); }
        }

        private void RefreshOnStartup(object sender, EventArgs e)
        {
            Application.Idle -= RefreshOnStartup;
            RefreshQuotaAsync();
        }

        private async void RefreshQuotaAsync()
        {
            if (_isRefreshing)
            {
                return;
            }

            _isRefreshing = true;
            _refreshButton.Enabled = false;
            _menuRefresh.Enabled = false;
            _refreshButton.Text = "刷新中…";

            try
            {
                QuotaSnapshot snapshot = await _dataService.FetchAsync();
                _lastSnapshot = snapshot;
                DisplaySelectedQuota();
            }
            catch (Exception ex)
            {
                _lastSnapshot = null;
                UpdatePeriodMenu();
                ApplyError(ex.Message);
                _dataService.Dispose();
                _dataService = new CodexDataService();
            }
            finally
            {
                _refreshButton.Text = "立即刷新";
                _refreshButton.Enabled = true;
                _menuRefresh.Enabled = true;
                _isRefreshing = false;
                RefreshAccountsAsync();
            }
        }

        private string RefreshIntervalDescription()
        {
            return "每 " + (_refreshSeconds % 60 == 0 ? (_refreshSeconds / 60) + " 分钟" : _refreshSeconds + " 秒") + "自动刷新";
        }

        private void SyncRefreshIntervalControls()
        {
            _syncingRefreshInterval = true;
            try
            {
                _refreshSecondsBox.Value = _refreshSeconds;
                for (int i = 0; i < IntervalPresets.Length; i++)
                    _intervalItems[i].Checked = IntervalPresets[i] == _refreshSeconds;
                _planLabel.Text = (_lastSnapshot == null ? "" : FormatPlan(_lastSnapshot.Plan) + " · ") + RefreshIntervalDescription();
            }
            finally { _syncingRefreshInterval = false; }
        }

        private void ChangeRefreshInterval(int seconds)
        {
            try
            {
                StartupSettings.SaveRefreshSeconds(seconds);
                _refreshSeconds = seconds;
                _refreshTimer.Stop();
                _refreshTimer.Interval = seconds * 1000;
                _refreshTimer.Start();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法保存刷新间隔：" + ex.Message, "Codex Quota",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            SyncRefreshIntervalControls();
        }

        private void SyncQuotaModeControls()
        {
            _syncingQuotaMode = true;
            try
            {
                int index = Array.IndexOf(QuotaModes, _quotaMode);
                _quotaModeBox.SelectedIndex = index;
                for (int i = 0; i < _quotaModeItems.Length; i++)
                    _quotaModeItems[i].Checked = i == index;
            }
            finally { _syncingQuotaMode = false; }
        }

        private void ChangeQuotaMode(string mode)
        {
            try
            {
                StartupSettings.SaveQuotaMode(mode);
                _quotaMode = mode;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法保存额度显示设置：" + ex.Message, "Codex Quota",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            SyncQuotaModeControls();
            if (_lastSnapshot != null) DisplaySelectedQuota();
            else RefreshQuotaAsync();
        }

        private void DisplaySelectedQuota()
        {
            UpdatePeriodMenu();
            try
            {
                ApplySnapshot(_lastSnapshot.IsBalance
                    ? _lastSnapshot
                    : CodexDataService.SelectSnapshot(_lastSnapshot, _quotaMode));
            }
            catch (InvalidOperationException ex) { ApplyError(ex.Message); }
        }

        private void ApplySnapshot(QuotaSnapshot snapshot)
        {
            if (snapshot.IsBalance)
            {
                ApplyBalanceSnapshot(snapshot);
                return;
            }

            _quotaRing.DisplayValue = null;
            _quotaRing.DisplayUnit = null;
            int remaining = snapshot.RemainingPercent;
            Color stateColor = GetStateColor(remaining);
            string status = GetStatusText(remaining);

            _quotaRing.RemainingPercent = remaining;
            _quotaRing.StateColor = stateColor;
            _accountLabel.Text = snapshot.Email;
            _statusLabel.Text = status;
            _statusLabel.BackColor = BlendWithWhite(stateColor, 0.84F);
            _statusLabel.ForeColor = Darken(stateColor, 0.30F);
            _windowLabel.Text = snapshot.WindowLabel + "剩余额度";
            _resetLabel.Text = snapshot.ResetsAt.HasValue
                ? "重置：" + snapshot.ResetsAt.Value.ToLocalTime().ToString("M月d日 HH:mm", CultureInfo.CurrentCulture)
                : "重置时间暂不可用";
            _planLabel.Text = FormatPlan(snapshot.Plan) + " · " + RefreshIntervalDescription();
            _lastUpdatedLabel.Text = "最后更新：" + DateTime.Now.ToString("HH:mm:ss", CultureInfo.CurrentCulture);

            UpdateTrayIcon(remaining, null);
            SetNotifyText("Codex " + snapshot.WindowLabel + "剩余 " + remaining.ToString(CultureInfo.InvariantCulture) + "% · " + snapshot.Email);
        }

        private void ApplyBalanceSnapshot(QuotaSnapshot snapshot)
        {
            string value = ThirdPartyBalanceService.FormatBalance(snapshot.BalanceAmount);
            Color stateColor = snapshot.BalanceAmount > 10m
                ? Color.FromArgb(16, 185, 129)
                : (snapshot.BalanceAmount > 0m ? Color.FromArgb(245, 158, 11) : Color.FromArgb(239, 68, 68));

            _quotaRing.RemainingPercent = null;
            _quotaRing.DisplayValue = value;
            _quotaRing.DisplayUnit = snapshot.BalanceUnit + " 余额";
            _quotaRing.StateColor = stateColor;
            _accountLabel.Text = snapshot.Email;
            _statusLabel.Text = snapshot.BalanceAmount > 0m ? "余额可用" : "余额不足";
            _statusLabel.BackColor = BlendWithWhite(stateColor, 0.84F);
            _statusLabel.ForeColor = Darken(stateColor, 0.30F);
            _windowLabel.Text = "第三方 API 账户余额";
            _resetLabel.Text = "查询方式：" + snapshot.Plan;
            _planLabel.Text = "第三方 API · " + RefreshIntervalDescription();
            _lastUpdatedLabel.Text = "最后更新：" + DateTime.Now.ToString("HH:mm:ss", CultureInfo.CurrentCulture);

            UpdateTrayIcon(null, ThirdPartyBalanceService.FormatTrayBalance(snapshot.BalanceAmount), stateColor);
            SetNotifyText("中转余额 " + value + " " + snapshot.BalanceUnit + " · " + snapshot.Email);
        }

        private void ApplyError(string message)
        {
            CodexProviderConfiguration activeProvider = null;
            try { activeProvider = CodexProviderConfiguration.Read(); }
            catch { }
            var balanceSettings = StartupSettings.ReadThirdPartyBalanceSettings();
            bool thirdPartyEnabled = balanceSettings.Enabled
                && activeProvider != null && activeProvider.UsesRelay(balanceSettings);

            _quotaRing.DisplayValue = null;
            _quotaRing.DisplayUnit = null;
            _quotaRing.RemainingPercent = null;
            _quotaRing.StateColor = Color.FromArgb(148, 163, 184);
            _statusLabel.Text = "暂不可用";
            _statusLabel.BackColor = Color.FromArgb(235, 238, 243);
            _statusLabel.ForeColor = _mutedColor;
            _windowLabel.Text = thirdPartyEnabled ? "无法读取第三方 API 余额" : "无法读取当前 Codex 额度";
            _resetLabel.Text = ShortenError(message);
            _lastUpdatedLabel.Text = "刷新失败：" + DateTime.Now.ToString("HH:mm:ss", CultureInfo.CurrentCulture);
            UpdateTrayIcon(null, null);
            SetNotifyText(thirdPartyEnabled ? "第三方 API 余额暂不可用" : "Codex 额度暂不可用");
        }

        private void SaveFeishuSettings(object sender, EventArgs e)
        {
            string webhook = _feishuWebhookBox.Text.Trim();
            if (string.IsNullOrEmpty(webhook))
            {
                _feishuStatusLabel.Text = "请先粘贴飞书机器人的 Webhook。";
                return;
            }

            try
            {
                FeishuNotifier.SaveAndEnable(webhook);
                _feishuStatusLabel.Text = "已启用。请重启 Codex 后开始接收完成/失败通知。";
                _notifyIcon.ShowBalloonTip(2500, "飞书通知已启用", "Codex 完成任务后会发送到飞书。", ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                _feishuStatusLabel.Text = "启用失败：" + ShortenError(ex.Message);
            }
        }

        private async void SendFeishuTestAsync(object sender, EventArgs e)
        {
            string webhook = _feishuWebhookBox.Text.Trim();
            if (string.IsNullOrEmpty(webhook))
            {
                _feishuStatusLabel.Text = "请先粘贴飞书机器人的 Webhook。";
                return;
            }

            _testFeishuButton.Enabled = false;
            _testFeishuButton.Text = "发送中…";
            try
            {
                string testText = "Codex 飞书通知测试\n时间：" +
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture);
                await FeishuNotifier.SendHookTestAsync(webhook);
                _feishuStatusLabel.Text = "测试消息已发送，请查看飞书群。";
                _notifyIcon.ShowBalloonTip(2500, "测试成功", "飞书已经收到测试消息。", ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                _feishuStatusLabel.Text = "发送失败：" + ShortenError(ex.Message);
            }
            finally
            {
                _testFeishuButton.Text = "发送测试";
                _testFeishuButton.Enabled = true;
            }
        }

        private void UpdateTrayIcon(int? remaining, string balanceText, Color? balanceColor = null)
        {
            Icon next = TrayIconFactory.Create(remaining, balanceText, balanceColor);
            Icon previous = _dynamicTrayIcon;
            _dynamicTrayIcon = next;
            _notifyIcon.Icon = next;
            if (previous != null)
            {
                previous.Dispose();
            }
        }

        private void SetNotifyText(string text)
        {
            _notifyIcon.Text = text.Length <= 63 ? text : text.Substring(0, 63);
        }

        private void ShowWindow()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        private void ShowFeishuSettings()
        {
            ShowWindow();
            _feishuWebhookBox.Focus();
        }

        private void ShowThirdPartyBalanceSettings()
        {
            using (ThirdPartyBalanceSettingsDialog dialog = new ThirdPartyBalanceSettingsDialog(
                StartupSettings.ReadThirdPartyBalanceSettings()))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    StartupSettings.SaveThirdPartyBalanceSettings(dialog.Settings);
                    RefreshQuotaAsync();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "无法保存第三方余额设置：" + ex.Message, "Codex Quota",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void ExitApplication()
        {
            _allowExit = true;
            Close();
        }

        private void OnTrayToggleChanged(object sender, EventArgs e)
        {
            _notifyIcon.Visible = _trayToggle.Checked;
        }

        private Button CreateStartupButton(string text, Point location, Size size)
        {
            Button button = new Button();
            button.Text = text;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = Color.FromArgb(199, 207, 219);
            button.Location = location;
            button.Size = size;
            button.Font = _uiFont;
            return button;
        }

        private void ApplyStartupSettings(bool autoStart, bool silentStart)
        {
            if (_updatingStartupSettings)
            {
                return;
            }

            try
            {
                StartupSettings.Apply(autoStart, silentStart);
                UpdateStartupControls();
                string message = autoStart
                    ? (silentStart ? "已开启开机自启和静默启动。" : "已开启开机自启。")
                    : "已关闭开机自启。";
                _notifyIcon.ShowBalloonTip(2200, "启动设置已更新", message, ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                UpdateStartupControls();
                _notifyIcon.ShowBalloonTip(3000, "启动设置保存失败", ShortenError(ex.Message), ToolTipIcon.Error);
            }
        }

        private void UpdateStartupControls()
        {
            _updatingStartupSettings = true;
            try
            {
                bool autoStart = StartupSettings.IsEnabled();
                bool silentStart = StartupSettings.ReadSilentStart();
                _autoStartButton.Text = autoStart ? "开机自启：已开启" : "开机自启：未开启";
                _silentStartButton.Text = silentStart ? "静默启动：已开启" : "静默启动：未开启";
                _menuAutoStart.Checked = autoStart;
                _menuSilentStart.Checked = silentStart;
            }
            finally
            {
                _updatingStartupSettings = false;
            }
        }

        private void OnResize(object sender, EventArgs e)
        {
            if (WindowState == FormWindowState.Minimized)
            {
                HideToTray(true);
            }
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (!_allowExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray(true);
            }
        }

        private void HideToTray(bool showNotice)
        {
            Hide();
            if (showNotice && !_shownBackgroundNotice && _notifyIcon.Visible)
            {
                _shownBackgroundNotice = true;
                _notifyIcon.BalloonTipTitle = "Codex Quota 仍在运行";
                _notifyIcon.BalloonTipText = "额度将在后台" + RefreshIntervalDescription() + "。";
                _notifyIcon.ShowBalloonTip(2500);
            }
        }

        private static Color GetStateColor(int value)
        {
            if (value <= 10)
            {
                return Color.FromArgb(239, 68, 68);
            }
            if (value <= 30)
            {
                return Color.FromArgb(245, 158, 11);
            }
            return Color.FromArgb(16, 185, 129);
        }

        private static string GetStatusText(int value)
        {
            if (value <= 10)
            {
                return "额度不足";
            }
            if (value <= 30)
            {
                return "注意额度";
            }
            return "额度充足";
        }

        private static string FormatPlan(string plan)
        {
            if (string.IsNullOrEmpty(plan))
            {
                return "当前 Codex 账号";
            }

            return char.ToUpperInvariant(plan[0]) + plan.Substring(1) + " 账号";
        }

        private static string ShortenError(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return "请确认 Codex 已登录";
            }

            string clean = message.Replace("\r", " ").Replace("\n", " ").Trim();
            return clean.Length <= 48 ? clean : clean.Substring(0, 45) + "…";
        }

        private static Color BlendWithWhite(Color color, float whiteAmount)
        {
            int r = (int)(color.R * (1F - whiteAmount) + 255F * whiteAmount);
            int g = (int)(color.G * (1F - whiteAmount) + 255F * whiteAmount);
            int b = (int)(color.B * (1F - whiteAmount) + 255F * whiteAmount);
            return Color.FromArgb(r, g, b);
        }

        private static Color Darken(Color color, float amount)
        {
            return Color.FromArgb(
                (int)(color.R * (1F - amount)),
                (int)(color.G * (1F - amount)),
                (int)(color.B * (1F - amount)));
        }
    }

    internal sealed class RoundedPanel : Panel
    {
        public Color BorderColor { get; set; }

        public RoundedPanel()
        {
            DoubleBuffered = true;
            BorderColor = Color.LightGray;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = CreateRoundedPath(rect, 14))
            using (Pen pen = new Pen(BorderColor))
            {
                e.Graphics.DrawPath(pen, path);
            }
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            using (GraphicsPath path = CreateRoundedPath(new Rectangle(0, 0, Width, Height), 14))
            {
                Region = new Region(path);
            }
        }

        private static GraphicsPath CreateRoundedPath(Rectangle rectangle, int radius)
        {
            int diameter = radius * 2;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(rectangle.Left, rectangle.Top, diameter, diameter, 180, 90);
            path.AddArc(rectangle.Right - diameter, rectangle.Top, diameter, diameter, 270, 90);
            path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(rectangle.Left, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal sealed class QuotaRingControl : Control
    {
        private int? _remainingPercent;
        private Color _stateColor = Color.FromArgb(148, 163, 184);

        public int? RemainingPercent
        {
            get { return _remainingPercent; }
            set
            {
                _remainingPercent = value;
                Invalidate();
            }
        }

        public string DisplayValue { get; set; }
        public string DisplayUnit { get; set; }

        public Color StateColor
        {
            get { return _stateColor; }
            set
            {
                _stateColor = value;
                Invalidate();
            }
        }

        public QuotaRingControl()
        {
            DoubleBuffered = true;
            BackColor = Color.White;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = Math.Min(Width, Height) / 230F;
            float stroke = 14F * scale;
            RectangleF ring = new RectangleF(stroke, stroke, Width - stroke * 2F, Height - stroke * 2F);

            using (Pen track = new Pen(Color.FromArgb(229, 233, 240), stroke))
            {
                track.StartCap = LineCap.Round;
                track.EndCap = LineCap.Round;
                e.Graphics.DrawEllipse(track, ring);
            }

            if (_remainingPercent.HasValue)
            {
                using (Pen progress = new Pen(_stateColor, stroke))
                {
                    progress.StartCap = LineCap.Round;
                    progress.EndCap = LineCap.Round;
                    float sweep = 360F * _remainingPercent.Value / 100F;
                    if (sweep > 0F)
                    {
                        e.Graphics.DrawArc(progress, ring, -90F, sweep);
                    }
                }
            }

            string value = DisplayValue ?? (_remainingPercent.HasValue
                ? _remainingPercent.Value.ToString(CultureInfo.InvariantCulture)
                : "--");

            float numberFontSize = DisplayValue == null ? 46F : (value.Length >= 5 ? 31F : 42F);
            string numberFontFamily = DisplayValue == null ? "Segoe UI" : "Microsoft YaHei UI";
            using (Font numberFont = new Font(numberFontFamily, numberFontSize * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font unitFont = new Font("Microsoft YaHei UI", 16F * scale, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Brush textBrush = new SolidBrush(Color.FromArgb(24, 31, 44)))
            using (Brush mutedBrush = new SolidBrush(Color.FromArgb(103, 112, 127)))
            {
                SizeF numberSize = e.Graphics.MeasureString(value, numberFont);
                e.Graphics.DrawString(
                    value,
                    numberFont,
                    textBrush,
                    (Width - numberSize.Width) / 2F,
                    Height / 2F - numberSize.Height * 0.72F);

                string unit = DisplayUnit ?? (_remainingPercent.HasValue ? "% 剩余" : "等待同步");
                SizeF unitSize = e.Graphics.MeasureString(unit, unitFont);
                e.Graphics.DrawString(
                    unit,
                    unitFont,
                    mutedBrush,
                    (Width - unitSize.Width) / 2F,
                    Height / 2F + numberSize.Height * 0.34F);
            }
        }
    }

    internal static class TrayIconFactory
    {
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        public static Icon Create(int? remainingPercent)
        {
            return Create(remainingPercent, null, null);
        }

        public static Icon Create(int? remainingPercent, string balanceText)
        {
            return Create(remainingPercent, balanceText, null);
        }

        public static Icon Create(int? remainingPercent, string balanceText, Color? balanceColor)
        {
            using (Bitmap bitmap = new Bitmap(64, 64, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.CompositingQuality = CompositingQuality.HighQuality;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                graphics.Clear(Color.Transparent);

                if (!string.IsNullOrEmpty(balanceText))
                {
                    DrawBalanceBadge(graphics, balanceText,
                        balanceColor ?? Color.FromArgb(16, 185, 129));
                }
                else
                {
                    int? percent = remainingPercent;
                    Color stateColor = percent.HasValue ? GetStateColor(percent.Value) : Color.FromArgb(148, 163, 184);
                    RectangleF ring = new RectangleF(2.5F, 2.5F, 59F, 59F);
                    using (Brush center = new SolidBrush(Color.FromArgb(31, 41, 55)))
                    using (Pen track = new Pen(Color.FromArgb(176, 184, 196), 4.5F))
                    using (Pen progress = new Pen(stateColor, 4.5F))
                    {
                        graphics.FillEllipse(center, 6F, 6F, 52F, 52F);
                        track.StartCap = LineCap.Round;
                        track.EndCap = LineCap.Round;
                        progress.StartCap = LineCap.Round;
                        progress.EndCap = LineCap.Round;
                        graphics.DrawEllipse(track, ring);
                        if (percent.HasValue && percent.Value > 0)
                            graphics.DrawArc(progress, ring, -90F, 360F * percent.Value / 100F);
                    }

                    string number = percent.HasValue ? percent.Value.ToString(CultureInfo.InvariantCulture) : "--";
                    float fontSize = number.Length >= 3 ? 28F : (number.Length == 2 ? 35F : 39F);
                    using (Font font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (Brush brush = new SolidBrush(Color.White))
                    using (StringFormat format = StringFormat.GenericTypographic)
                    {
                        SizeF size = graphics.MeasureString(number, font, PointF.Empty, format);
                        graphics.DrawString(number, font, brush,
                            (64F - size.Width) / 2F, (64F - size.Height) / 2F - 1F, format);
                    }
                }

                IntPtr handle = bitmap.GetHicon();
                try
                {
                    return (Icon)Icon.FromHandle(handle).Clone();
                }
                finally
                {
                    DestroyIcon(handle);
                }
            }
        }

        private static void DrawBalanceBadge(Graphics graphics, string value, Color stateColor)
        {
            if (value == "充足" || value == "欠费")
                DrawOutlinedText(graphics, value, "Microsoft YaHei UI", stateColor, new RectangleF(1F, 1F, 62F, 62F));
            else
                DrawPixelDigits(graphics, value, stateColor);
        }

        private static void DrawPixelDigits(Graphics graphics, string value, Color textColor)
        {
            int textWidth = PixelTextWidth(value);
            const int sideInset = 1;
            const int availableWidth = 16 - sideInset * 2;
            float horizontalScale = textWidth > availableWidth ? (float)availableWidth / textWidth : 1F;
            int columnOffset = sideInset + (availableWidth - Math.Min(textWidth, availableWidth)) / 2;
            int rowOffset = (16 - 10) / 2;
            int x = columnOffset;
            using (Brush fill = new SolidBrush(textColor))
            {
                for (int charIndex = 0; charIndex < value.Length; charIndex++)
                {
                    string[] rows = PixelGlyph(value[charIndex]);
                    int glyphWidth = PixelGlyphWidth(value[charIndex]);
                    for (int row = 0; row < rows.Length; row++)
                        for (int column = 0; column < glyphWidth; column++)
                            if (rows[row][column] == '1')
                            {
                                int px = (int)((x + column) * horizontalScale * 4F + 0.5F);
                                int nextPx = (int)((x + column + 1) * horizontalScale * 4F + 0.5F);
                                int py = (rowOffset + row + (value[charIndex] == '.' ? 2 : 0)) * 4;
                                graphics.FillRectangle(fill, px, py,
                                    Math.Max(1, nextPx - px), 4);
                            }

                    x += glyphWidth;
                    if (charIndex + 1 < value.Length)
                        x += PixelGlyphGap(value[charIndex], value[charIndex + 1]);
                }
            }
        }

        private static int PixelTextWidth(string value)
        {
            int width = 0;
            for (int i = 0; i < value.Length; i++)
            {
                width += PixelGlyphWidth(value[i]);
                if (i + 1 < value.Length) width += PixelGlyphGap(value[i], value[i + 1]);
            }
            return width;
        }

        private static int PixelGlyphGap(char left, char right)
        {
            return left == '.' || right == '.' ? 0 : 1;
        }

        private static int PixelGlyphWidth(char value)
        {
            return value == '.' ? 1 : 4;
        }

        private static string[] PixelGlyph(char value)
        {
            // 4x10 rows are transcribed from the supplied SVG glyphs.
            switch (value)
            {
                case '0': return new[] { "1111", "1111", "1001", "1001", "1001", "1001", "1001", "1001", "1111", "1111" };
                case '1': return new[] { "0110", "1110", "1110", "0110", "0110", "0110", "0110", "0110", "1111", "1111" };
                case '2': return new[] { "1111", "1111", "0011", "0011", "1111", "1111", "1100", "1100", "1111", "1111" };
                case '3': return new[] { "1111", "1111", "0011", "0011", "1111", "1111", "0011", "0011", "1111", "1111" };
                case '4': return new[] { "1001", "1001", "1001", "1001", "1111", "1111", "0001", "0001", "0001", "0001" };
                case '5': return new[] { "1111", "1111", "1000", "1000", "1111", "1111", "0011", "0011", "1111", "1111" };
                case '6': return new[] { "1111", "1111", "1000", "1000", "1111", "1111", "1001", "1001", "1111", "1111" };
                case '7': return new[] { "1111", "1111", "0011", "0011", "0011", "0011", "0011", "0011", "0011", "0011" };
                case '8': return new[] { "1111", "1001", "1001", "1001", "1111", "1111", "1001", "1001", "1001", "1111" };
                case '9': return new[] { "1111", "1111", "1001", "1001", "1111", "1111", "0001", "0001", "1111", "1111" };
                case '.': return new[] { "0", "0", "0", "0", "0", "0", "0", "0", "0", "1" };
                case '-': return new[] { "0000", "0000", "0000", "0000", "1111", "1111", "0000", "0000", "0000", "0000" };
                default: return new[] { "0000", "0000", "0000", "0000", "0000", "0000", "0000", "0000", "0000", "0000" };
            }
        }

        private static void DrawOutlinedText(Graphics graphics, string value, string family, Color textColor, RectangleF bounds)
        {
            float size = 56F;
            Font font = new Font(family, size, FontStyle.Bold, GraphicsUnit.Pixel);
            try
            {
                using (Brush outline = new SolidBrush(Color.FromArgb(230, 15, 23, 42)))
                using (Brush fill = new SolidBrush(textColor))
                {
                    StringFormat format = StringFormat.GenericTypographic;
                    SizeF measured = graphics.MeasureString(value, font, PointF.Empty, format);
                    while ((measured.Width > bounds.Width - 4F || measured.Height > bounds.Height - 4F) && size > 20F)
                    {
                        size -= 1F;
                        font.Dispose();
                        font = new Font(family, size, FontStyle.Bold, GraphicsUnit.Pixel);
                        measured = graphics.MeasureString(value, font, PointF.Empty, format);
                    }

                    float x = bounds.X + (bounds.Width - measured.Width) / 2F;
                    float y = bounds.Y + (bounds.Height - measured.Height) / 2F;
                    const float stroke = 1.75F;
                    for (int offsetX = -1; offsetX <= 1; offsetX++)
                        for (int offsetY = -1; offsetY <= 1; offsetY++)
                            if (offsetX != 0 || offsetY != 0)
                                graphics.DrawString(value, font, outline,
                                    x + offsetX * stroke, y + offsetY * stroke, format);
                    graphics.DrawString(value, font, fill, x, y, format);
                }
            }
            finally { font.Dispose(); }
        }

        internal static Color GetStateColor(int value)
        {
            if (value <= 10)
            {
                return Color.FromArgb(239, 68, 68);
            }
            if (value <= 30)
            {
                return Color.FromArgb(245, 158, 11);
            }
            return Color.FromArgb(16, 185, 129);
        }
    }

    internal static class FeishuNotifier
    {
        private static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer();
        private static readonly string ConfigDirectory =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CodexQuotaMonitor");
        private static readonly string ConfigPath = Path.Combine(ConfigDirectory, "config.json");
        private static readonly string HookPath = Path.Combine(ConfigDirectory, "codex-feishu-hook.ps1");
        private static readonly string LegacyConfigPath =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CodexFeishuNotifier", "config.json");

        public static string ReadWebhook()
        {
            string webhook = ReadWebhookFrom(ConfigPath);
            if (!string.IsNullOrEmpty(webhook))
            {
                return webhook;
            }
            return ReadWebhookFrom(LegacyConfigPath);
        }

        public static void SaveAndEnable(string webhook)
        {
            if (string.IsNullOrWhiteSpace(webhook))
            {
                throw new InvalidOperationException("Webhook 不能为空。");
            }

            Directory.CreateDirectory(ConfigDirectory);
            Dictionary<string, object> config = new Dictionary<string, object>();
            config["webhook"] = webhook.Trim();
            config["max_message_chars"] = 6000;
            File.WriteAllText(
                ConfigPath,
                Serializer.Serialize(config),
                new UTF8Encoding(false));

            string bundledHook = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "codex-feishu-hook.ps1");
            if (!File.Exists(bundledHook))
            {
                throw new FileNotFoundException("找不到飞书通知组件，请重新解压完整软件包。", bundledHook);
            }
            File.Copy(bundledHook, HookPath, true);
            InstallCodexNotifyHook();
        }

        public static Task SendTextAsync(string webhook, string text)
        {
            return Task.Run(delegate
            {
                Dictionary<string, object> content = new Dictionary<string, object>();
                content["text"] = text;
                Dictionary<string, object> payload = new Dictionary<string, object>();
                payload["msg_type"] = "text";
                payload["content"] = content;

                string responseText;
                using (WebClient client = new WebClient())
                {
                    client.Headers[HttpRequestHeader.ContentType] = "application/json; charset=utf-8";
                    client.Encoding = Encoding.UTF8;
                    responseText = client.UploadString(webhook.Trim(), "POST", Serializer.Serialize(payload));
                }

                if (string.IsNullOrWhiteSpace(responseText))
                {
                    return;
                }

                Dictionary<string, object> response = Serializer.DeserializeObject(responseText) as Dictionary<string, object>;
                if (response == null || !response.ContainsKey("code"))
                {
                    return;
                }

                int code = Convert.ToInt32(response["code"], CultureInfo.InvariantCulture);
                if (code != 0)
                {
                    string message = response.ContainsKey("msg")
                        ? Convert.ToString(response["msg"], CultureInfo.InvariantCulture)
                        : "飞书返回错误";
                    throw new InvalidOperationException(message);
                }
            });
        }

        public static Task SendHookTestAsync(string webhook)
        {
            return Task.Run(delegate
            {
                SaveAndEnable(webhook);
                string powerShellPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.System),
                    "WindowsPowerShell\\v1.0\\powershell.exe");
                if (!File.Exists(powerShellPath)) powerShellPath = "powershell.exe";

                Dictionary<string, object> testEvent = new Dictionary<string, object>();
                testEvent["type"] = "agent-turn-complete";
                testEvent["turn-id"] = "codex-quota-monitor-test";
                testEvent["input-messages"] = new[] { "Codex Quota Monitor 通知链路测试" };
                testEvent["last-assistant-message"] = "这是一条通过 Codex notify 回调脚本发送的测试消息。";

                ProcessStartInfo startInfo = new ProcessStartInfo();
                startInfo.FileName = powerShellPath;
                startInfo.Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File " + QuoteProcessArgument(HookPath);
                startInfo.UseShellExecute = false;
                startInfo.CreateNoWindow = true;
                startInfo.RedirectStandardError = true;
                startInfo.EnvironmentVariables["CODEX_QUOTA_TEST_EVENT"] = Serializer.Serialize(testEvent);
                startInfo.EnvironmentVariables["CODEX_QUOTA_TEST_MODE"] = "1";

                using (Process process = Process.Start(startInfo))
                {
                    if (!process.WaitForExit(15000))
                    {
                        try { process.Kill(); } catch { }
                        throw new InvalidOperationException("通知脚本超过 15 秒没有返回。");
                    }
                    string error = process.StandardError.ReadToEnd();
                    if (process.ExitCode != 0)
                    {
                        throw new InvalidOperationException("通知脚本发送失败。" + error);
                    }
                }
            });
        }

        private static string QuoteProcessArgument(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private static string ReadWebhookFrom(string path)
        {
            if (!File.Exists(path))
            {
                return "";
            }

            try
            {
                Dictionary<string, object> config =
                    Serializer.DeserializeObject(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
                if (config == null || !config.ContainsKey("webhook"))
                {
                    return "";
                }
                return Convert.ToString(config["webhook"], CultureInfo.InvariantCulture).Trim();
            }
            catch
            {
                return "";
            }
        }

        private static void InstallCodexNotifyHook()
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string codexDirectory = Path.Combine(userProfile, ".codex");
            string codexConfig = Path.Combine(codexDirectory, "config.toml");
            if (!File.Exists(codexConfig))
            {
                throw new FileNotFoundException("找不到 Codex 配置文件，请先登录并运行一次 Codex。", codexConfig);
            }

            string content = File.ReadAllText(codexConfig, Encoding.UTF8);
            string backupPath = codexConfig + ".bak-" + DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            File.Copy(codexConfig, backupPath, true);

            string cleaned = RemoveNotifySetting(content);
            string hookPathForToml = HookPath.Replace("\\", "/").Replace("\"", "\\\"");
            string powerShellPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "WindowsPowerShell\\v1.0\\powershell.exe");
            if (!File.Exists(powerShellPath))
            {
                powerShellPath = "powershell.exe";
            }
            string powerShellPathForToml = powerShellPath.Replace("\\", "/").Replace("\"", "\\\"");
            string notifyLine =
                "notify = [\"" + powerShellPathForToml + "\", \"-NoProfile\", \"-NonInteractive\", \"-ExecutionPolicy\", \"Bypass\", \"-File\", \"" +
                hookPathForToml + "\"]";
            string updated = notifyLine + Environment.NewLine + cleaned.TrimStart();
            File.WriteAllText(codexConfig, updated + Environment.NewLine, new UTF8Encoding(false));
        }

        private static string RemoveNotifySetting(string content)
        {
            string normalized = content.Replace("\r\n", "\n").Replace("\r", "\n");
            string[] lines = normalized.Split(new[] { '\n' }, StringSplitOptions.None);
            List<string> kept = new List<string>();
            bool skipping = false;

            foreach (string line in lines)
            {
                if (!skipping && Regex.IsMatch(line, @"^\s*notify\s*=", RegexOptions.IgnoreCase))
                {
                    skipping = line.IndexOf("]", StringComparison.Ordinal) < 0;
                    continue;
                }
                if (skipping)
                {
                    if (line.IndexOf("]", StringComparison.Ordinal) >= 0)
                    {
                        skipping = false;
                    }
                    continue;
                }
                kept.Add(line);
            }

            return string.Join(Environment.NewLine, kept).TrimStart();
        }
    }

    internal static class StartupSettings
    {
        private const string RunKeyPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
        private const string RunValueName = "CodexQuotaMonitor";
        private static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer();
        private static readonly string ConfigDirectory =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CodexQuotaMonitor");
        private static readonly string SettingsPath = Path.Combine(ConfigDirectory, "settings.json");

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    return key != null && key.GetValue(RunValueName) != null;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool ReadSilentStart()
        {
            try
            {
                object rawValue;
                if (ReadSettings().TryGetValue("silentStart", out rawValue))
                {
                    return Convert.ToBoolean(rawValue, CultureInfo.InvariantCulture);
                }
            }
            catch
            {
            }

            return true;
        }

        public static void Apply(bool autoStart, bool silentStart)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
            {
                if (key == null)
                {
                    throw new InvalidOperationException("无法打开 Windows 开机启动设置。");
                }

                if (autoStart)
                {
                    string executablePath = Process.GetCurrentProcess().MainModule.FileName;
                    string command = "\"" + executablePath + "\" --startup";
                    key.SetValue(RunValueName, command, RegistryValueKind.String);
                }
                else
                {
                    key.DeleteValue(RunValueName, false);
                }
            }

            Directory.CreateDirectory(ConfigDirectory);
            Dictionary<string, object> settings = ReadSettings();
            settings["silentStart"] = silentStart;
            File.WriteAllText(SettingsPath, Serializer.Serialize(settings), new UTF8Encoding(false));
        }

        private static Dictionary<string, object> ReadSettings()
        {
            if (!File.Exists(SettingsPath)) return new Dictionary<string, object>();
            return Serializer.DeserializeObject(File.ReadAllText(SettingsPath, Encoding.UTF8))
                as Dictionary<string, object> ?? new Dictionary<string, object>();
        }

        public static bool ReadAccountsVisible()
        {
            try
            {
                object value;
                return ReadSettings().TryGetValue("showCCSwitchAccounts", out value) && value is bool && (bool)value;
            }
            catch { return false; }
        }

        public static void SaveAccountsVisible(bool visible)
        {
            var settings = ReadSettings();
            settings["showCCSwitchAccounts"] = visible;
            Directory.CreateDirectory(ConfigDirectory);
            File.WriteAllText(SettingsPath, Serializer.Serialize(settings), new UTF8Encoding(false));
        }

        public static string ReadQuotaMode()
        {
            try
            {
                object value;
                if (ReadSettings().TryGetValue("quotaDisplayMode", out value))
                {
                    string mode = value as string;
                    if (mode == "fiveHour" || mode == "weekly") return mode;
                }
            }
            catch { }
            return "auto";
        }

        public static void SaveQuotaMode(string mode)
        {
            Dictionary<string, object> settings = ReadSettings();
            settings["quotaDisplayMode"] = mode;
            Directory.CreateDirectory(ConfigDirectory);
            File.WriteAllText(SettingsPath, Serializer.Serialize(settings), new UTF8Encoding(false));
        }

        public static int ReadRefreshSeconds()
        {
            try
            {
                object value;
                int seconds;
                if (ReadSettings().TryGetValue("refreshIntervalSeconds", out value)
                    && int.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), out seconds)
                    && seconds >= 10 && seconds <= 3600) return seconds;
            }
            catch { }
            return 60;
        }

        public static void SaveRefreshSeconds(int seconds)
        {
            if (seconds < 10 || seconds > 3600) throw new ArgumentOutOfRangeException("seconds");
            Dictionary<string, object> settings = ReadSettings();
            settings["refreshIntervalSeconds"] = seconds;
            Directory.CreateDirectory(ConfigDirectory);
            File.WriteAllText(SettingsPath, Serializer.Serialize(settings), new UTF8Encoding(false));
        }

        public static ThirdPartyBalanceSettings ReadThirdPartyBalanceSettings()
        {
            ThirdPartyBalanceSettings result = new ThirdPartyBalanceSettings();
            try
            {
                object raw;
                Dictionary<string, object> root = ReadSettings();
                if (!root.TryGetValue("thirdPartyBalance", out raw)) return result;
                Dictionary<string, object> saved = raw as Dictionary<string, object>;
                if (saved == null) return result;

                result.Enabled = ReadBoolean(saved, "enabled", false);
                result.Mode = ReadString(saved, "mode", "auto");
                result.BaseUrl = ReadString(saved, "baseUrl", "");
                result.EndpointUrl = ReadString(saved, "endpointUrl", "");
                result.UserId = ReadString(saved, "userId", "");
                result.JsonPath = ReadString(saved, "jsonPath", "balance");
                result.Unit = ReadString(saved, "unit", "USD");
                result.Secret = UnprotectSecret(ReadString(saved, "secretProtected", ""));
            }
            catch
            {
                return result;
            }
            return result;
        }

        public static void SaveThirdPartyBalanceSettings(ThirdPartyBalanceSettings value)
        {
            Dictionary<string, object> root = ReadSettings();
            Dictionary<string, object> saved = new Dictionary<string, object>();
            saved["enabled"] = value.Enabled;
            saved["mode"] = value.Mode;
            saved["baseUrl"] = value.BaseUrl;
            saved["endpointUrl"] = value.EndpointUrl;
            saved["userId"] = value.UserId;
            saved["jsonPath"] = value.JsonPath;
            saved["unit"] = value.Unit;
            saved["secretProtected"] = ProtectSecret(value.Secret);
            root["thirdPartyBalance"] = saved;
            Directory.CreateDirectory(ConfigDirectory);
            File.WriteAllText(SettingsPath, Serializer.Serialize(root), new UTF8Encoding(false));
        }

        private static string ProtectSecret(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            byte[] clear = Encoding.UTF8.GetBytes(value);
            byte[] entropy = Encoding.UTF8.GetBytes("CodexQuotaMonitor.third-party-balance.v1");
            return Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(
                clear, entropy, System.Security.Cryptography.DataProtectionScope.CurrentUser));
        }

        private static string UnprotectSecret(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            try
            {
                byte[] encrypted = Convert.FromBase64String(value);
                byte[] entropy = Encoding.UTF8.GetBytes("CodexQuotaMonitor.third-party-balance.v1");
                return Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(
                    encrypted, entropy, System.Security.Cryptography.DataProtectionScope.CurrentUser));
            }
            catch { return ""; }
        }

        private static string ReadString(Dictionary<string, object> values, string key, string fallback)
        {
            object value;
            return values.TryGetValue(key, out value) && value != null
                ? Convert.ToString(value, CultureInfo.InvariantCulture)
                : fallback;
        }

        private static bool ReadBoolean(Dictionary<string, object> values, string key, bool fallback)
        {
            object value;
            if (!values.TryGetValue(key, out value) || value == null) return fallback;
            try { return Convert.ToBoolean(value, CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }
    }

    internal sealed class ThirdPartyBalanceSettings
    {
        public bool Enabled { get; set; }
        public string Mode { get; set; }
        public string BaseUrl { get; set; }
        public string EndpointUrl { get; set; }
        public string Secret { get; set; }
        public string UserId { get; set; }
        public string JsonPath { get; set; }
        public string Unit { get; set; }

        public ThirdPartyBalanceSettings()
        {
            Mode = "auto";
            BaseUrl = "";
            EndpointUrl = "";
            Secret = "";
            UserId = "";
            JsonPath = "balance";
            Unit = "USD";
        }
    }

    internal sealed class ThirdPartyBalanceSettingsDialog : Form
    {
        private readonly CheckBox _enabledBox;
        private readonly ComboBox _modeBox;
        private readonly TextBox _baseUrlBox;
        private readonly TextBox _secretBox;
        private readonly TextBox _userIdBox;
        private readonly TextBox _endpointBox;
        private readonly TextBox _jsonPathBox;
        private readonly TextBox _unitBox;
        private readonly Label _baseUrlLabel;
        private readonly Label _secretLabel;
        private readonly Label _userIdLabel;
        private readonly Label _endpointLabel;
        private readonly Label _jsonPathLabel;
        private readonly Label _unitLabel;
        private readonly Label _statusLabel;
        private readonly Button _testButton;
        private readonly Button _saveButton;

        public ThirdPartyBalanceSettings Settings { get; private set; }

        public ThirdPartyBalanceSettingsDialog(ThirdPartyBalanceSettings settings)
        {
            Text = "第三方 API 余额设置";
            ClientSize = new Size(500, 448);
            MinimumSize = new Size(516, 487);
            MaximumSize = new Size(516, 487);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);

            _enabledBox = new CheckBox();
            _enabledBox.Text = "启用第三方余额（随 Codex 当前 provider 自动切换）";
            _enabledBox.Location = new Point(20, 16);
            _enabledBox.Size = new Size(450, 24);
            _enabledBox.Checked = settings.Enabled;
            Controls.Add(_enabledBox);

            Label modeLabel = CreateLabel("查询方式", 20, 54);
            Controls.Add(modeLabel);
            _modeBox = new ComboBox();
            _modeBox.DropDownStyle = ComboBoxStyle.DropDownList;
            _modeBox.Items.AddRange(new object[] { "Sub2API", "New API 账户（Access Token）", "自定义 JSON", "自动识别（API Key）", "New API 令牌（API Key）" });
            _modeBox.Location = new Point(150, 50);
            _modeBox.Size = new Size(320, 26);
            _modeBox.SelectedIndexChanged += delegate { UpdateModeControls(); };
            Controls.Add(_modeBox);

            _baseUrlLabel = CreateLabel("Base URL（可留空）", 20, 91);
            Controls.Add(_baseUrlLabel);
            _baseUrlBox = CreateTextBox(150, 87, 320, 26);
            _baseUrlBox.Text = settings.BaseUrl;
            Controls.Add(_baseUrlBox);

            _secretLabel = CreateLabel("API Key", 20, 128);
            Controls.Add(_secretLabel);
            _secretBox = CreateTextBox(150, 124, 320, 26);
            _secretBox.UseSystemPasswordChar = true;
            _secretBox.Text = settings.Secret;
            Controls.Add(_secretBox);

            _userIdLabel = CreateLabel("New API User ID", 20, 165);
            Controls.Add(_userIdLabel);
            _userIdBox = CreateTextBox(150, 161, 320, 26);
            _userIdBox.Text = settings.UserId;
            Controls.Add(_userIdBox);

            _endpointLabel = CreateLabel("余额查询 URL", 20, 202);
            Controls.Add(_endpointLabel);
            _endpointBox = CreateTextBox(150, 198, 320, 26);
            _endpointBox.Text = settings.EndpointUrl;
            Controls.Add(_endpointBox);

            _jsonPathLabel = CreateLabel("余额字段路径", 20, 239);
            Controls.Add(_jsonPathLabel);
            _jsonPathBox = CreateTextBox(150, 235, 320, 26);
            _jsonPathBox.Text = settings.JsonPath;
            Controls.Add(_jsonPathBox);

            _unitLabel = CreateLabel("单位", 20, 276);
            Controls.Add(_unitLabel);
            _unitBox = CreateTextBox(150, 272, 320, 26);
            _unitBox.Text = settings.Unit;
            Controls.Add(_unitBox);

            Label helpLabel = new Label();
            helpLabel.Text = "留空地址和密钥时复用当前 provider 配置；可单独覆盖。";
            helpLabel.ForeColor = Color.FromArgb(103, 112, 127);
            helpLabel.Location = new Point(20, 307);
            helpLabel.Size = new Size(455, 34);
            Controls.Add(helpLabel);

            _statusLabel = new Label();
            _statusLabel.Text = "官方账号模式仍显示 Codex 原生额度。";
            _statusLabel.ForeColor = Color.FromArgb(103, 112, 127);
            _statusLabel.AutoEllipsis = true;
            _statusLabel.Location = new Point(20, 348);
            _statusLabel.Size = new Size(455, 36);
            Controls.Add(_statusLabel);

            _testButton = new Button();
            _testButton.Text = "测试查询";
            _testButton.Location = new Point(250, 398);
            _testButton.Size = new Size(100, 32);
            _testButton.Click += async delegate { await TestAsync(); };
            Controls.Add(_testButton);

            _saveButton = new Button();
            _saveButton.Text = "保存";
            _saveButton.Location = new Point(370, 398);
            _saveButton.Size = new Size(100, 32);
            _saveButton.Click += delegate { SaveAndClose(); };
            Controls.Add(_saveButton);
            AcceptButton = _saveButton;

            Button cancelButton = new Button();
            cancelButton.Text = "取消";
            cancelButton.Location = new Point(20, 398);
            cancelButton.Size = new Size(100, 32);
            cancelButton.DialogResult = DialogResult.Cancel;
            Controls.Add(cancelButton);
            CancelButton = cancelButton;

            string[] modes = { "sub2api", "newapi", "custom", "auto", "token" };
            int modeIndex = Array.IndexOf(modes, settings.Mode);
            if (modeIndex < 0) modeIndex = 3;
            _modeBox.SelectedIndex = modeIndex;
            UpdateModeControls();
        }

        private static Label CreateLabel(string text, int x, int y)
        {
            Label label = new Label();
            label.Text = text;
            label.Location = new Point(x, y);
            label.Size = new Size(126, 24);
            return label;
        }

        private static TextBox CreateTextBox(int x, int y, int width, int height)
        {
            TextBox box = new TextBox();
            box.Location = new Point(x, y);
            box.Size = new Size(width, height);
            return box;
        }

        private void UpdateModeControls()
        {
            bool newApi = _modeBox.SelectedIndex == 1;
            bool custom = _modeBox.SelectedIndex == 2;
            _secretLabel.Text = newApi ? "Access Token" : "API Key";
            _userIdLabel.Visible = newApi;
            _userIdBox.Visible = newApi;
            _endpointLabel.Visible = custom;
            _endpointBox.Visible = custom;
            _jsonPathLabel.Visible = custom;
            _jsonPathBox.Visible = custom;
            _unitLabel.Visible = custom || _modeBox.SelectedIndex >= 3;
            _unitBox.Visible = _unitLabel.Visible;
            _unitLabel.Text = custom ? "单位" : "备用单位";
            _baseUrlLabel.Text = custom ? "Base URL（可选）" : "Base URL（可留空）";
        }

        private ThirdPartyBalanceSettings ReadFormSettings()
        {
            ThirdPartyBalanceSettings value = new ThirdPartyBalanceSettings();
            value.Enabled = _enabledBox.Checked;
            string[] modes = { "sub2api", "newapi", "custom", "auto", "token" };
            value.Mode = modes[_modeBox.SelectedIndex];
            value.BaseUrl = _baseUrlBox.Text.Trim();
            value.Secret = _secretBox.Text.Trim();
            value.UserId = _userIdBox.Text.Trim();
            value.EndpointUrl = _endpointBox.Text.Trim();
            value.JsonPath = _jsonPathBox.Text.Trim();
            value.Unit = string.IsNullOrWhiteSpace(_unitBox.Text) ? "USD" : _unitBox.Text.Trim();
            return value;
        }

        private async Task TestAsync()
        {
            _testButton.Enabled = false;
            _testButton.Text = "查询中…";
            _statusLabel.Text = "正在请求余额接口…";
            try
            {
                QuotaSnapshot result = await ThirdPartyBalanceService.FetchAsync(ReadFormSettings(), true);
                _statusLabel.Text = "查询成功：" + ThirdPartyBalanceService.FormatBalance(result.BalanceAmount)
                    + " " + result.BalanceUnit + " · " + result.Plan;
                _statusLabel.ForeColor = Color.FromArgb(16, 140, 85);
            }
            catch (Exception ex)
            {
                string message = ex.Message ?? "查询失败";
                if (message.Length > 110) message = message.Substring(0, 110) + "…";
                _statusLabel.Text = "查询失败：" + message;
                _statusLabel.ForeColor = Color.FromArgb(190, 55, 55);
            }
            finally
            {
                _testButton.Text = "测试查询";
                _testButton.Enabled = true;
            }
        }

        private void SaveAndClose()
        {
            Settings = ReadFormSettings();
            if (Settings.Enabled && Settings.Mode == "custom"
                && string.IsNullOrWhiteSpace(Settings.EndpointUrl)
                && string.IsNullOrWhiteSpace(Settings.BaseUrl))
            {
                MessageBox.Show(this, "自定义查询需要填写余额查询 URL 或 Base URL。", Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    internal static class ThirdPartyBalanceService
    {
        private const int MaxResponseBytes = 1024 * 1024;
        private const int QuotaUnitsPerUsd = 500000;

        static ThirdPartyBalanceService()
        {
            // This executable is built with the .NET Framework compiler's legacy protocol defaults.
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        }

        public static Task<QuotaSnapshot> FetchAsync(ThirdPartyBalanceSettings settings, bool allowOfficialProvider)
        {
            return Task.Run(delegate { return Fetch(settings, allowOfficialProvider); });
        }

        public static string FormatBalance(decimal value)
        {
            if (value > 999m) return "充足";
            if (value < -999m) return "欠费";
            decimal magnitude = Math.Abs(value);
            if (magnitude >= 100m) return value.ToString("0", CultureInfo.InvariantCulture);
            if (magnitude >= 10m) return value.ToString("0.0", CultureInfo.InvariantCulture);
            return value.ToString("0.00", CultureInfo.InvariantCulture);
        }

        public static string FormatTrayBalance(decimal value)
        {
            return FormatBalance(value);
        }

        private static QuotaSnapshot Fetch(ThirdPartyBalanceSettings settings, bool allowOfficialProvider)
        {
            CodexProviderConfiguration active = CodexProviderConfiguration.Read();
            if (!allowOfficialProvider && (active == null || !active.UsesRelay(settings)))
            {
                throw new InvalidOperationException("Codex 当前使用的是官方 provider；切换到中转站后再测试。");
            }
            if (allowOfficialProvider && (active == null || !active.UsesRelay(settings))
                && string.IsNullOrWhiteSpace(settings.BaseUrl)
                && !(settings.Mode == "custom" && !string.IsNullOrWhiteSpace(settings.EndpointUrl)))
            {
                throw new InvalidOperationException("测试前请填写中转站 Base URL，或先切换到第三方 provider。");
            }

            string mode = settings.Mode;
            if ((mode == "newapi" || mode == "sub2api")
                && string.IsNullOrWhiteSpace(settings.BaseUrl)
                && string.IsNullOrWhiteSpace(settings.Secret)
                && string.IsNullOrWhiteSpace(settings.UserId))
            {
                // Older versions saved a fixed mode even when following the current provider.
                mode = "auto";
            }

            string baseUrl = FirstNonEmpty(settings.BaseUrl, active == null ? null : active.BaseUrl);
            if (mode != "auto") return FetchMode(settings, active, baseUrl, mode);

            string[] candidates = active != null && active.IsSub2Api
                ? new[] { "sub2api", "token" } : new[] { "token", "sub2api" };
            List<string> errors = new List<string>();
            foreach (string candidate in candidates)
            {
                try { return FetchMode(settings, active, baseUrl, candidate); }
                catch (InvalidOperationException ex)
                {
                    errors.Add((candidate == "token" ? "/api/usage/token/" : "/v1/usage") + " " + ex.Message);
                }
            }
            throw new InvalidOperationException("自动识别失败。" + string.Join("\n", errors)
                + "\n可在中转余额设置中配置账户凭证或自定义接口。");
        }

        private static QuotaSnapshot FetchMode(ThirdPartyBalanceSettings settings,
            CodexProviderConfiguration active, string baseUrl, string mode)
        {
            string url;
            Dictionary<string, object> response;
            if (mode == "newapi")
            {
                url = BuildBaseUrl(baseUrl, "/api/user/self");
                response = RequestJson(url, ResolveSecret(settings, active, url), settings.UserId);
            }
            else if (mode == "token")
            {
                url = BuildBaseUrl(baseUrl, "/api/usage/token/");
                response = RequestJson(url, ResolveSecret(settings, active, url), null);
            }
            else if (mode == "custom")
            {
                url = FirstNonEmpty(settings.EndpointUrl,
                    string.IsNullOrWhiteSpace(baseUrl) ? null : BuildBaseUrl(baseUrl, "/user/balance"));
                if (string.IsNullOrWhiteSpace(url))
                    throw new InvalidOperationException("请设置余额查询 URL，或在 Codex 中选择第三方 provider。");
                response = RequestJson(url, ResolveSecret(settings, active, url), null);
            }
            else
            {
                url = BuildBaseUrl(baseUrl, "/v1/usage");
                response = RequestJson(url, ResolveSecret(settings, active, url), null);
            }

            decimal balance;
            string unit;
            string plan = mode == "newapi" ? "New API" : (mode == "custom" ? "自定义 JSON" : "Sub2API");
            if (mode == "newapi")
            {
                object success;
                if (response.TryGetValue("success", out success) && success is bool && !(bool)success)
                    throw new InvalidOperationException(ReadStringValue(response, "message", "New API 查询失败"));
                object dataValue;
                Dictionary<string, object> data = response.TryGetValue("data", out dataValue)
                    ? dataValue as Dictionary<string, object>
                    : null;
                decimal? rawQuota = data == null ? null : ReadDecimal(data, "quota");
                if (!rawQuota.HasValue)
                    throw new InvalidOperationException("New API 响应中缺少 data.quota。");
                balance = rawQuota.Value / QuotaUnitsPerUsd;
                unit = "USD";
            }
            else if (mode == "token")
            {
                bool accountBalance;
                decimal rawQuota = ReadTokenQuota(response, out accountBalance);
                Dictionary<string, object> status = ReadTokenStatus(baseUrl);
                balance = ConvertTokenQuota(rawQuota, status, settings.Unit, out unit);
                plan = accountBalance ? "New API 账户余额" : "New API 令牌余额";
            }
            else if (mode == "custom")
            {
                decimal? value = ReadDecimalPath(response, settings.JsonPath);
                if (!value.HasValue)
                    throw new InvalidOperationException("余额字段不存在或不是数字：" + settings.JsonPath);
                balance = value.Value;
                unit = CleanUnit(settings.Unit);
            }
            else
            {
                if (string.Equals(ReadStringPath(response, "success"), "False", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(ReadStringValue(response, "message", "Sub2API 查询失败"));
                decimal? value = ReadDecimalPath(response, "remaining");
                if (!value.HasValue) value = ReadDecimalPath(response, "balance");
                if (!value.HasValue) value = ReadDecimalPath(response, "data.remaining");
                if (!value.HasValue) value = ReadDecimalPath(response, "data.balance");
                if (!value.HasValue) value = ReadDecimalPath(response, "quota.remaining");
                if (value.HasValue)
                {
                    balance = value.Value;
                }
                else
                {
                    decimal? limit = ReadDecimalPath(response, "quota.limit");
                    decimal? used = ReadDecimalPath(response, "quota.used");
                    if (!limit.HasValue || !used.HasValue)
                        throw new InvalidOperationException("Sub2API 响应中缺少余额或剩余额度字段。");
                    balance = limit.Value - used.Value;
                }
                unit = FirstNonEmpty(ReadStringPath(response, "unit"), ReadStringPath(response, "quota.unit"), "USD");
            }

            return new QuotaSnapshot
            {
                IsBalance = true,
                BalanceAmount = balance,
                BalanceUnit = CleanUnit(unit),
                Email = "第三方 API · " + (active == null || string.IsNullOrWhiteSpace(active.Name) ? "当前 provider" : active.Name),
                Plan = plan
            };
        }

        private static decimal ReadTokenQuota(Dictionary<string, object> response, out bool accountBalance)
        {
            object code;
            if (!response.TryGetValue("code", out code) || !(code is bool) || !(bool)code)
                throw new InvalidOperationException(ReadStringValue(response, "message", "令牌余额查询失败"));
            accountBalance = string.Equals(ReadStringPath(response, "data.unlimited_quota"), "True", StringComparison.OrdinalIgnoreCase);
            string path = accountBalance ? "data.user_quota.total_available" : "data.total_available";
            decimal? quota = ReadDecimalPath(response, path);
            if (!quota.HasValue)
                throw new InvalidOperationException(accountBalance
                    ? "此无限额度密钥未返回账户余额 data.user_quota.total_available。"
                    : "令牌接口缺少 data.total_available。");
            return quota.Value;
        }

        private static decimal ConvertTokenQuota(decimal quota, Dictionary<string, object> status,
            string fallbackUnit, out string unit)
        {
            unit = CleanUnit(fallbackUnit);
            decimal divisor = QuotaUnitsPerUsd;
            decimal rate = 1m;
            if (status != null && string.Equals(ReadStringPath(status, "success"), "True", StringComparison.OrdinalIgnoreCase))
            {
                decimal? configuredDivisor = ReadDecimalPath(status, "data.quota_per_unit");
                if (configuredDivisor.HasValue && configuredDivisor.Value > 0m) divisor = configuredDivisor.Value;
                string displayType = ReadStringPath(status, "data.quota_display_type");
                if (string.Equals(displayType, "CNY", StringComparison.OrdinalIgnoreCase))
                {
                    unit = "CNY";
                    rate = ReadDecimalPath(status, "data.usd_exchange_rate") ?? 1m;
                }
                else if (string.Equals(displayType, "CUSTOM", StringComparison.OrdinalIgnoreCase))
                {
                    unit = CleanUnit(ReadStringPath(status, "data.custom_currency_symbol"));
                    rate = ReadDecimalPath(status, "data.custom_currency_exchange_rate") ?? 1m;
                }
                else if (string.Equals(displayType, "USD", StringComparison.OrdinalIgnoreCase)) unit = "USD";
            }
            if (rate <= 0m) rate = 1m;
            return quota / divisor * rate;
        }

        private static Dictionary<string, object> ReadTokenStatus(string baseUrl)
        {
            string root = BuildBaseUrl(baseUrl, "");
            string cacheKey;
            using (System.Security.Cryptography.SHA256 hash = System.Security.Cryptography.SHA256.Create())
                cacheKey = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(root))).Replace("-", "");
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "CodexQuotaMonitor", "balance-site-cache");
            string path = Path.Combine(directory, cacheKey + ".json");
            Dictionary<string, object> cached = null;
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length <= MaxResponseBytes)
                {
                    cached = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path, Encoding.UTF8))
                        as Dictionary<string, object>;
                    if (cached != null && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < TimeSpan.FromHours(1))
                        return cached;
                }
            }
            catch { }

            Dictionary<string, object> status;
            try { status = RequestJson(root + "/api/status", null, null); }
            catch (InvalidOperationException) { return cached; }
            if (!string.Equals(ReadStringPath(status, "success"), "True", StringComparison.OrdinalIgnoreCase))
                return cached;
            object rawData;
            Dictionary<string, object> data = status.TryGetValue("data", out rawData)
                ? rawData as Dictionary<string, object> : null;
            if (data == null) return cached;

            // Persist only public conversion settings, scoped to this API root.
            Dictionary<string, object> conversion = new Dictionary<string, object>();
            foreach (string key in new[] { "quota_per_unit", "quota_display_type", "usd_exchange_rate",
                "custom_currency_symbol", "custom_currency_exchange_rate" })
            {
                object value;
                if (data.TryGetValue(key, out value)) conversion[key] = value;
            }
            if (conversion.Count == 0) return cached;
            status = new Dictionary<string, object> { { "success", true }, { "data", conversion } };
            string temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(temporaryPath, new JavaScriptSerializer().Serialize(status), Encoding.UTF8);
                if (File.Exists(path)) File.Replace(temporaryPath, path, null);
                else File.Move(temporaryPath, path);
            }
            catch { }
            finally
            {
                try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
                catch { }
            }
            return status;
        }

        private static string BuildBaseUrl(string baseUrl, string path)
        {
            if (string.IsNullOrWhiteSpace(baseUrl))
                throw new InvalidOperationException("请填写 Base URL，或配置 Codex 当前 provider 的地址。");
            string value = baseUrl.Trim().TrimEnd('/');
            if (value.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
                value = value.Substring(0, value.Length - 3).TrimEnd('/');
            return value + path;
        }

        private static string ResolveSecret(
            ThirdPartyBalanceSettings settings,
            CodexProviderConfiguration active,
            string requestUrl)
        {
            if (!string.IsNullOrWhiteSpace(settings.Secret)) return settings.Secret;
            if (active == null || string.IsNullOrWhiteSpace(active.ApiKey)
                || string.IsNullOrWhiteSpace(active.BaseUrl)) return null;

            Uri requestUri;
            Uri providerUri;
            if (!Uri.TryCreate(requestUrl, UriKind.Absolute, out requestUri)
                || !Uri.TryCreate(active.BaseUrl, UriKind.Absolute, out providerUri)) return null;

            bool sameAuthority = string.Equals(requestUri.Scheme, providerUri.Scheme, StringComparison.OrdinalIgnoreCase)
                && string.Equals(requestUri.Host, providerUri.Host, StringComparison.OrdinalIgnoreCase)
                && requestUri.Port == providerUri.Port;
            return sameAuthority ? active.ApiKey : null;
        }

        private static Dictionary<string, object> RequestJson(string url, string secret, string userId)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)
                || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
                || !string.IsNullOrEmpty(uri.UserInfo))
                throw new InvalidOperationException("余额查询地址必须是有效的 HTTP 或 HTTPS URL。");

            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(uri);
            request.Method = "GET";
            request.Accept = "application/json";
            request.UserAgent = "CodexQuotaMonitor/0.3.14";
            request.Timeout = 10000;
            request.ReadWriteTimeout = 10000;
            if (!string.IsNullOrWhiteSpace(secret))
                request.Headers[HttpRequestHeader.Authorization] = "Bearer " + secret.Trim();
            if (!string.IsNullOrWhiteSpace(userId))
                request.Headers["New-Api-User"] = userId.Trim();

            string body;
            try
            {
                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                {
                    if (response.ContentLength > MaxResponseBytes)
                        throw new InvalidOperationException("余额接口响应过大。");
                    using (Stream stream = response.GetResponseStream())
                    using (MemoryStream buffer = new MemoryStream())
                    {
                        byte[] chunk = new byte[8192];
                        int read;
                        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
                        {
                            if (buffer.Length + read > MaxResponseBytes)
                                throw new InvalidOperationException("余额接口响应过大。");
                            buffer.Write(chunk, 0, read);
                        }
                        body = Encoding.UTF8.GetString(buffer.ToArray());
                    }
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse response = ex.Response as HttpWebResponse;
                if (response != null)
                {
                    using (response) throw new InvalidOperationException("余额接口返回 HTTP " + (int)response.StatusCode + ".");
                }
                throw new InvalidOperationException("无法连接余额接口：" + ex.Status);
            }

            try
            {
                Dictionary<string, object> parsed = new JavaScriptSerializer().DeserializeObject(body)
                    as Dictionary<string, object>;
                if (parsed == null) throw new InvalidOperationException("余额接口返回的 JSON 根节点不是对象。");
                return parsed;
            }
            catch (InvalidOperationException) { throw; }
            catch (Exception ex)
            {
                throw new InvalidOperationException("无法解析余额接口 JSON：" + ex.Message);
            }
        }

        private static decimal? ReadDecimalPath(object root, string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            object current = root;
            foreach (string part in path.Split('.'))
            {
                Dictionary<string, object> values = current as Dictionary<string, object>;
                object next;
                if (values == null || !TryGetValueIgnoreCase(values, part, out next)) return null;
                current = next;
            }
            return ToDecimal(current);
        }

        private static decimal? ReadDecimal(Dictionary<string, object> values, string key)
        {
            object value;
            return TryGetValueIgnoreCase(values, key, out value) ? ToDecimal(value) : null;
        }

        private static decimal? ToDecimal(object value)
        {
            if (value == null) return null;
            decimal result;
            try
            {
                if (decimal.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
                    NumberStyles.Number, CultureInfo.InvariantCulture, out result)) return result;
            }
            catch { }
            return null;
        }

        private static string ReadStringPath(object root, string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            object current = root;
            foreach (string part in path.Split('.'))
            {
                Dictionary<string, object> values = current as Dictionary<string, object>;
                object next;
                if (values == null || !TryGetValueIgnoreCase(values, part, out next)) return null;
                current = next;
            }
            return current == null ? null : Convert.ToString(current, CultureInfo.InvariantCulture);
        }

        private static string ReadStringValue(Dictionary<string, object> values, string key, string fallback)
        {
            string result = ReadStringPath(values, key);
            return string.IsNullOrWhiteSpace(result) ? fallback : result;
        }

        private static bool TryGetValueIgnoreCase(Dictionary<string, object> values, string key, out object value)
        {
            if (values.TryGetValue(key, out value)) return true;
            foreach (KeyValuePair<string, object> item in values)
                if (string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    value = item.Value;
                    return true;
                }
            value = null;
            return false;
        }

        private static string CleanUnit(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "USD";
            string unit = Regex.Replace(value.Trim(), @"[\r\n\t]", " ");
            return unit.Length > 12 ? unit.Substring(0, 12) : unit;
        }

        private static string FirstNonEmpty(params string[] values)
        {
            foreach (string value in values)
                if (!string.IsNullOrWhiteSpace(value)) return value.Trim();
            return null;
        }
    }

    internal sealed class CodexProviderConfiguration
    {
        public string Name { get; private set; }
        public bool IsSub2Api { get; private set; }
        public string BaseUrl { get; private set; }
        public string EnvKey { get; private set; }
        public string ApiKey { get; private set; }

        public bool UsesRelay(ThirdPartyBalanceSettings settings)
        {
            if (string.IsNullOrWhiteSpace(BaseUrl))
                return !String.Equals(Name, "openai", StringComparison.OrdinalIgnoreCase)
                    && (!String.IsNullOrWhiteSpace(settings.BaseUrl)
                        || (settings.Mode == "custom" && !String.IsNullOrWhiteSpace(settings.EndpointUrl)));
            Uri uri;
            return !Uri.TryCreate(BaseUrl, UriKind.Absolute, out uri)
                || (!String.Equals(uri.Host, "api.openai.com", StringComparison.OrdinalIgnoreCase)
                    && !String.Equals(uri.Host, "chatgpt.com", StringComparison.OrdinalIgnoreCase));
        }

        private CodexProviderConfiguration() { }

        public static CodexProviderConfiguration Read()
        {
            string codexHome = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (string.IsNullOrWhiteSpace(codexHome))
                codexHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
            string path = Path.Combine(codexHome, "config.toml");
            if (!File.Exists(path)) return null;
            string[] lines;
            try { lines = File.ReadAllLines(path, Encoding.UTF8); }
            catch { return null; }

            string activeName = "openai";
            string currentSection = null;
            string providerLabel = null;
            string baseUrl = null;
            string envKey = null;
            string bearerToken = null;
            Regex sectionPattern = new Regex(@"^\s*\[model_providers\.(?:""((?:\\.|[^""])*)""|'([^']*)'|([^\]]+))\]\s*(?:#.*)?$", RegexOptions.IgnoreCase);
            foreach (string line in lines)
            {
                Match section = sectionPattern.Match(line);
                if (section.Success)
                {
                    currentSection = FirstGroup(section, 1, 2, 3).Trim();
                    continue;
                }
                if (Regex.IsMatch(line, @"^\s*\["))
                {
                    currentSection = null;
                    continue;
                }

                if (currentSection == null)
                {
                    string parsedName = ParseTomlString(line, "model_provider");
                    if (parsedName != null) activeName = parsedName;
                    continue;
                }
                if (string.Equals(currentSection, activeName, StringComparison.OrdinalIgnoreCase))
                {
                    string parsedLabel = ParseTomlString(line, "name");
                    if (parsedLabel != null) providerLabel = parsedLabel;
                    string parsedBase = ParseTomlString(line, "base_url");
                    if (parsedBase != null) baseUrl = parsedBase;
                    string parsedEnv = ParseTomlString(line, "env_key");
                    if (parsedEnv != null) envKey = parsedEnv;
                    string parsedBearer = ParseTomlString(line, "experimental_bearer_token");
                    if (parsedBearer != null) bearerToken = parsedBearer;
                }
            }

            string apiKey = bearerToken;
            if (string.IsNullOrWhiteSpace(apiKey) && !string.IsNullOrWhiteSpace(envKey))
            {
                apiKey = Environment.GetEnvironmentVariable(envKey);
                if (string.IsNullOrWhiteSpace(apiKey))
                    apiKey = Environment.GetEnvironmentVariable(envKey, EnvironmentVariableTarget.User);
                if (string.IsNullOrWhiteSpace(apiKey))
                    apiKey = Environment.GetEnvironmentVariable(envKey, EnvironmentVariableTarget.Machine);
            }
            return new CodexProviderConfiguration
            {
                Name = activeName,
                IsSub2Api = string.Equals(activeName, "Sub2API", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(providerLabel, "Sub2API", StringComparison.OrdinalIgnoreCase),
                BaseUrl = baseUrl,
                EnvKey = envKey,
                ApiKey = apiKey
            };
        }

        private static string ParseTomlString(string line, string key)
        {
            Match match = Regex.Match(line,
                @"^\s*" + Regex.Escape(key) + @"\s*=\s*(?:""((?:\\.|[^""])*)""|'([^']*)')");
            if (!match.Success) return null;
            string value = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            return value.Replace("\\\"", "\"").Replace("\\\\", "\\");
        }

        private static string FirstGroup(Match match, params int[] indexes)
        {
            foreach (int index in indexes)
                if (match.Groups[index].Success) return match.Groups[index].Value;
            return "";
        }
    }

    internal sealed class QuotaSnapshot
    {
        public Dictionary<string, object> Windows { get; set; }
        public string Email { get; set; }
        public string Plan { get; set; }
        public int RemainingPercent { get; set; }
        public DateTime? ResetsAt { get; set; }
        public string WindowLabel { get; set; }
        public long WindowMinutes { get; set; }
        public bool IsBalance { get; set; }
        public decimal BalanceAmount { get; set; }
        public string BalanceUnit { get; set; }
    }

    internal sealed class CodexDataService : IDisposable
    {
        private readonly CodexAppServerClient _client = new CodexAppServerClient();

        public async Task<QuotaSnapshot> FetchAsync()
        {
            ThirdPartyBalanceSettings balanceSettings = StartupSettings.ReadThirdPartyBalanceSettings();
            CodexProviderConfiguration activeProvider = CodexProviderConfiguration.Read();
            if (balanceSettings.Enabled && activeProvider != null && activeProvider.UsesRelay(balanceSettings))
            {
                _client.Stop();
                return await ThirdPartyBalanceService.FetchAsync(balanceSettings, false);
            }

            Dictionary<string, object> accountResult = await _client.RequestAsync(
                "account/read",
                new Dictionary<string, object> { { "refreshToken", false } });
            Dictionary<string, object> limitsResult = await _client.RequestAsync(
                "account/rateLimits/read",
                new Dictionary<string, object>());

            Dictionary<string, object> account = GetDictionary(accountResult, "account");
            if (account == null)
            {
                throw new InvalidOperationException("Codex 当前未登录 ChatGPT 账号");
            }

            Dictionary<string, object> bucket = SelectCodexBucket(limitsResult);
            if (bucket == null)
            {
                throw new InvalidOperationException("Codex 未返回可用的额度信息");
            }

            QuotaSnapshot snapshot = new QuotaSnapshot();
            snapshot.Windows = bucket;
            snapshot.Email = Convert.ToString(GetValue(account, "email"), CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(snapshot.Email))
            {
                snapshot.Email = "当前 Codex 账号";
            }
            snapshot.Plan = Convert.ToString(GetValue(account, "planType"), CultureInfo.InvariantCulture);
            return SelectSnapshot(snapshot, "auto");
        }

        internal static QuotaSnapshot SelectSnapshot(QuotaSnapshot source, string mode)
        {
            Dictionary<string, object> selectedWindow = SelectWindow(source.Windows, mode);
            if (selectedWindow == null)
                throw new InvalidOperationException(mode == "auto" ? "当前账号没有可显示的额度窗口"
                    : (mode == "fiveHour" ? "5 小时额度暂不可用" : "每周额度暂不可用"));
            int usedPercent = Clamp(ConvertToInt(GetValue(selectedWindow, "usedPercent")), 0, 100);
            long? resetSeconds = ConvertToNullableLong(GetValue(selectedWindow, "resetsAt"));
            long? durationMinutes = ConvertToNullableLong(GetValue(selectedWindow, "windowDurationMins"));
            QuotaSnapshot snapshot = new QuotaSnapshot();
            snapshot.Windows = source.Windows;
            snapshot.Email = source.Email;
            snapshot.Plan = source.Plan;
            snapshot.RemainingPercent = 100 - usedPercent;
            snapshot.ResetsAt = resetSeconds.HasValue ? FromUnixTimeSeconds(resetSeconds.Value) : (DateTime?)null;
            snapshot.WindowLabel = FormatWindow(durationMinutes);
            snapshot.WindowMinutes = durationMinutes ?? 0;
            return snapshot;
        }

        public void Dispose()
        {
            _client.Dispose();
        }

        private static Dictionary<string, object> SelectCodexBucket(Dictionary<string, object> result)
        {
            Dictionary<string, object> byLimitId = GetDictionary(result, "rateLimitsByLimitId");
            if (byLimitId != null)
            {
                object codexValue;
                if (byLimitId.TryGetValue("codex", out codexValue))
                {
                    Dictionary<string, object> codex = codexValue as Dictionary<string, object>;
                    if (codex != null)
                    {
                        return codex;
                    }
                }
            }

            return GetDictionary(result, "rateLimits");
        }

        internal static Dictionary<string, object> SelectWindow(Dictionary<string, object> bucket, string mode)
        {
            Dictionary<string, object> primary = GetDictionary(bucket, "primary");
            Dictionary<string, object> secondary = GetDictionary(bucket, "secondary");
            if (primary != null && GetValue(primary, "usedPercent") == null) primary = null;
            if (secondary != null && GetValue(secondary, "usedPercent") == null) secondary = null;
            if (mode == "fiveHour" || mode == "weekly")
            {
                long duration = mode == "fiveHour" ? 300L : 10080L;
                foreach (Dictionary<string, object> window in new[] { primary, secondary })
                    if (window != null && ConvertToNullableLong(GetValue(window, "windowDurationMins")) == duration)
                        return window;
                return null;
            }
            if (primary == null)
            {
                return secondary;
            }
            if (secondary == null)
            {
                return primary;
            }

            int primaryUsed = ConvertToInt(GetValue(primary, "usedPercent"));
            int secondaryUsed = ConvertToInt(GetValue(secondary, "usedPercent"));
            return primaryUsed >= secondaryUsed ? primary : secondary;
        }

        private static string FormatWindow(long? minutes)
        {
            if (!minutes.HasValue || minutes.Value <= 0)
            {
                return "当前周期";
            }
            if (minutes.Value % 10080 == 0)
            {
                long weeks = minutes.Value / 10080;
                return weeks == 1 ? "每周" : weeks.ToString(CultureInfo.InvariantCulture) + " 周";
            }
            if (minutes.Value % 1440 == 0)
            {
                return (minutes.Value / 1440).ToString(CultureInfo.InvariantCulture) + " 天";
            }
            if (minutes.Value % 60 == 0)
            {
                return (minutes.Value / 60).ToString(CultureInfo.InvariantCulture) + " 小时";
            }
            return minutes.Value.ToString(CultureInfo.InvariantCulture) + " 分钟";
        }

        private static DateTime FromUnixTimeSeconds(long seconds)
        {
            DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            return epoch.AddSeconds(seconds);
        }

        private static object GetValue(Dictionary<string, object> dictionary, string key)
        {
            if (dictionary == null)
            {
                return null;
            }
            object value;
            return dictionary.TryGetValue(key, out value) ? value : null;
        }

        private static Dictionary<string, object> GetDictionary(Dictionary<string, object> dictionary, string key)
        {
            return GetValue(dictionary, key) as Dictionary<string, object>;
        }

        private static int ConvertToInt(object value)
        {
            if (value == null)
            {
                return 0;
            }
            return Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }

        private static long? ConvertToNullableLong(object value)
        {
            if (value == null)
            {
                return null;
            }
            return Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min)
            {
                return min;
            }
            if (value > max)
            {
                return max;
            }
            return value;
        }
    }

    internal sealed class CodexAppServerClient : IDisposable
    {
        private readonly JavaScriptSerializer _serializer = new JavaScriptSerializer();
        private readonly Dictionary<int, TaskCompletionSource<Dictionary<string, object>>> _pending =
            new Dictionary<int, TaskCompletionSource<Dictionary<string, object>>>();
        private readonly object _pendingLock = new object();
        private readonly object _writeLock = new object();
        private readonly SemaphoreSlim _startLock = new SemaphoreSlim(1, 1);

        private Process _process;
        private int _nextRequestId;
        private bool _initialized;
        private bool _disposed;
        private string _lastError;

        public async Task<Dictionary<string, object>> RequestAsync(string method, Dictionary<string, object> parameters)
        {
            await EnsureStartedAsync();
            return await SendRequestAsync(method, parameters, 15000);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            StopProcess();
            _startLock.Dispose();
        }

        public void Stop()
        {
            StopProcess();
        }

        private async Task EnsureStartedAsync()
        {
            if (_initialized && _process != null && !_process.HasExited)
            {
                return;
            }

            await _startLock.WaitAsync();
            try
            {
                if (_initialized && _process != null && !_process.HasExited)
                {
                    return;
                }

                StopProcess();
                StartProcess();

                Dictionary<string, object> clientInfo = new Dictionary<string, object>();
                clientInfo["name"] = "codex-quota-monitor";
                clientInfo["title"] = "Codex Quota Monitor";
                clientInfo["version"] = "1.0.0";

                Dictionary<string, object> initializeParams = new Dictionary<string, object>();
                initializeParams["clientInfo"] = clientInfo;
                initializeParams["capabilities"] = null;

                await SendRequestAsync("initialize", initializeParams, 15000);
                SendNotification("initialized");
                _initialized = true;
            }
            finally
            {
                _startLock.Release();
            }
        }

        private void StartProcess()
        {
            string codexPath = CodexExecutableResolver.Find();
            ProcessStartInfo startInfo = new ProcessStartInfo();
            startInfo.FileName = codexPath;
            startInfo.Arguments = "app-server --stdio";
            startInfo.UseShellExecute = false;
            startInfo.CreateNoWindow = true;
            startInfo.WindowStyle = ProcessWindowStyle.Hidden;
            startInfo.RedirectStandardInput = true;
            startInfo.RedirectStandardOutput = true;
            startInfo.RedirectStandardError = true;
            startInfo.StandardOutputEncoding = System.Text.Encoding.UTF8;
            startInfo.StandardErrorEncoding = System.Text.Encoding.UTF8;

            _process = new Process();
            _process.StartInfo = startInfo;
            _process.EnableRaisingEvents = true;
            _process.OutputDataReceived += OnOutputDataReceived;
            _process.ErrorDataReceived += OnErrorDataReceived;
            _process.Exited += OnProcessExited;

            if (!_process.Start())
            {
                throw new InvalidOperationException("无法启动 Codex app-server");
            }

            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }

        private async Task<Dictionary<string, object>> SendRequestAsync(
            string method,
            Dictionary<string, object> parameters,
            int timeoutMilliseconds)
        {
            if (_process == null || _process.HasExited)
            {
                throw new InvalidOperationException("Codex app-server 未运行");
            }

            int requestId = Interlocked.Increment(ref _nextRequestId);
            TaskCompletionSource<Dictionary<string, object>> completion =
                new TaskCompletionSource<Dictionary<string, object>>();
            lock (_pendingLock)
            {
                _pending[requestId] = completion;
            }

            Dictionary<string, object> request = new Dictionary<string, object>();
            request["id"] = requestId;
            request["method"] = method;
            request["params"] = parameters;
            WriteMessage(request);

            Task winner = await Task.WhenAny(completion.Task, Task.Delay(timeoutMilliseconds));
            if (winner != completion.Task)
            {
                lock (_pendingLock)
                {
                    _pending.Remove(requestId);
                }
                throw new TimeoutException("读取 Codex 额度超时");
            }

            return await completion.Task;
        }

        private void SendNotification(string method)
        {
            Dictionary<string, object> notification = new Dictionary<string, object>();
            notification["method"] = method;
            WriteMessage(notification);
        }

        private void WriteMessage(Dictionary<string, object> message)
        {
            string line = _serializer.Serialize(message);
            lock (_writeLock)
            {
                if (_process == null || _process.HasExited)
                {
                    throw new InvalidOperationException("Codex app-server 已停止");
                }
                _process.StandardInput.WriteLine(line);
                _process.StandardInput.Flush();
            }
        }

        private void OnOutputDataReceived(object sender, DataReceivedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e.Data))
            {
                return;
            }

            try
            {
                object parsed = _serializer.DeserializeObject(e.Data);
                Dictionary<string, object> message = parsed as Dictionary<string, object>;
                if (message == null)
                {
                    return;
                }

                object idValue;
                if (!message.TryGetValue("id", out idValue) || idValue == null)
                {
                    return;
                }

                int requestId = Convert.ToInt32(idValue, CultureInfo.InvariantCulture);
                TaskCompletionSource<Dictionary<string, object>> completion = null;
                lock (_pendingLock)
                {
                    if (_pending.TryGetValue(requestId, out completion))
                    {
                        _pending.Remove(requestId);
                    }
                }

                if (completion == null)
                {
                    return;
                }

                object errorValue;
                if (message.TryGetValue("error", out errorValue) && errorValue != null)
                {
                    Dictionary<string, object> error = errorValue as Dictionary<string, object>;
                    string errorMessage = error != null && error.ContainsKey("message")
                        ? Convert.ToString(error["message"], CultureInfo.InvariantCulture)
                        : "Codex 返回了未知错误";
                    completion.TrySetException(new InvalidOperationException(errorMessage));
                    return;
                }

                object resultValue;
                Dictionary<string, object> result =
                    message.TryGetValue("result", out resultValue)
                        ? resultValue as Dictionary<string, object>
                        : null;
                completion.TrySetResult(result ?? new Dictionary<string, object>());
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
            }
        }

        private void OnErrorDataReceived(object sender, DataReceivedEventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                _lastError = e.Data.Trim();
            }
        }

        private void OnProcessExited(object sender, EventArgs e)
        {
            _initialized = false;
            string error = string.IsNullOrEmpty(_lastError)
                ? "Codex app-server 已退出"
                : "Codex app-server 已退出：" + _lastError;
            FailPending(new InvalidOperationException(error));
        }

        private void FailPending(Exception exception)
        {
            List<TaskCompletionSource<Dictionary<string, object>>> completions;
            lock (_pendingLock)
            {
                completions = new List<TaskCompletionSource<Dictionary<string, object>>>(_pending.Values);
                _pending.Clear();
            }
            foreach (TaskCompletionSource<Dictionary<string, object>> completion in completions)
            {
                completion.TrySetException(exception);
            }
        }

        private void StopProcess()
        {
            _initialized = false;
            Process process = _process;
            _process = null;
            if (process == null)
            {
                return;
            }

            try
            {
                process.OutputDataReceived -= OnOutputDataReceived;
                process.ErrorDataReceived -= OnErrorDataReceived;
                process.Exited -= OnProcessExited;
                if (!process.HasExited)
                {
                    process.Kill();
                    process.WaitForExit(2000);
                }
            }
            catch
            {
            }
            finally
            {
                process.Dispose();
            }

            FailPending(new ObjectDisposedException("Codex app-server"));
        }
    }

    internal static class CodexExecutableResolver
    {
        public static string Find()
        {
            string overridePath = Environment.GetEnvironmentVariable("CODEX_QUOTA_CODEX_PATH");
            if (!string.IsNullOrEmpty(overridePath) && File.Exists(overridePath))
            {
                return overridePath;
            }

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string npmPath = Path.Combine(
                appData,
                "npm",
                "node_modules",
                "@openai",
                "codex",
                "node_modules",
                "@openai",
                "codex-win32-x64",
                "vendor",
                "x86_64-pc-windows-msvc",
                "bin",
                "codex.exe");
            if (File.Exists(npmPath))
            {
                return npmPath;
            }

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string bundledBinRoot = Path.Combine(localAppData, "OpenAI", "Codex", "bin");
            string bundledPath = FindNewestCodexBinary(bundledBinRoot);
            if (!string.IsNullOrEmpty(bundledPath))
            {
                return bundledPath;
            }

            string fromPath = FindWithWhere();
            if (!string.IsNullOrEmpty(fromPath))
            {
                return fromPath;
            }

            throw new FileNotFoundException("没有找到 codex.exe。请先安装并登录 Codex。");
        }

        private static string FindNewestCodexBinary(string root)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                return null;
            }

            try
            {
                string newestPath = null;
                DateTime newestWriteTime = DateTime.MinValue;
                string[] candidates = Directory.GetFiles(root, "codex.exe", SearchOption.AllDirectories);
                foreach (string candidate in candidates)
                {
                    if (!File.Exists(candidate))
                    {
                        continue;
                    }

                    DateTime writeTime = File.GetLastWriteTimeUtc(candidate);
                    if (newestPath == null || writeTime > newestWriteTime)
                    {
                        newestPath = candidate;
                        newestWriteTime = writeTime;
                    }
                }

                return newestPath;
            }
            catch
            {
                return null;
            }
        }

        private static string FindWithWhere()
        {
            try
            {
                ProcessStartInfo startInfo = new ProcessStartInfo();
                startInfo.FileName = "where.exe";
                startInfo.Arguments = "codex.exe";
                startInfo.UseShellExecute = false;
                startInfo.CreateNoWindow = true;
                startInfo.RedirectStandardOutput = true;
                startInfo.RedirectStandardError = true;

                using (Process process = Process.Start(startInfo))
                {
                    string output = process.StandardOutput.ReadToEnd();
                    process.WaitForExit(3000);
                    string[] lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (string line in lines)
                    {
                        string candidate = line.Trim();
                        if (candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(candidate))
                        {
                            return candidate;
                        }
                    }
                }
            }
            catch
            {
            }

            return null;
        }
    }
}
