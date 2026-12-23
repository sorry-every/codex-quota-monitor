using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using CodexQuotaMonitor;

internal static class CCSwitchTests
{
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open(byte[] name, out IntPtr db);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr callback, IntPtr state, IntPtr error);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr db);

    private static void Check(bool pass, string message)
    {
        if (!pass) throw new Exception(message);
    }

    private static void Fixture(string file)
    {
        IntPtr db;
        Check(sqlite3_open(Encoding.UTF8.GetBytes(file + "\0"), out db) == 0, "Open fixture");
        try
        {
            string sql = @"CREATE TABLE providers(app_type TEXT, settings_config TEXT);
                INSERT INTO providers VALUES('codex','{""auth"":{""tokens"":{""account_id"":""other"",""access_token"":""sample""}}}');
                INSERT INTO providers VALUES('codex','bad json');
                INSERT INTO providers VALUES('claude','{""auth"":{""tokens"":{""account_id"":""missing"",""access_token"":""wrong""}}}');";
            Check(sqlite3_exec(db, Encoding.UTF8.GetBytes(sql + "\0"), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) == 0, "Create fixture");
        }
        finally { sqlite3_close(db); }
    }

    internal static void Run(MainForm form)
    {
        string root = Path.Combine(Path.GetTempPath(), "quota-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string oldHome = Environment.GetEnvironmentVariable("CODEX_HOME");
        try
        {
            Environment.SetEnvironmentVariable("CODEX_HOME", root);
            string config = Path.Combine(root, "config.toml");
            File.WriteAllText(config, "model_provider = 'custom'\n[model_providers.custom]\nrequires_openai_auth = true\n");
            Check(!CodexProviderConfiguration.Read().UsesRelay(new ThirdPartyBalanceSettings()), "ChatGPT provider without relay URL");
            File.AppendAllText(config, "base_url = 'https://relay.example.org/v1'\n");
            Check(CodexProviderConfiguration.Read().UsesRelay(new ThirdPartyBalanceSettings()), "Custom relay preserved");
            string db = Path.Combine(root, "cc-switch.db");
            Fixture(db);
            byte[] before = File.ReadAllBytes(db);
            string auth = Path.Combine(root, "codex_oauth_auth.json");
            string data = @"{""default_account_id"":""a"", ""accounts"":{
                ""a"":{""email"":""other@example.org"", ""chatgpt_account_id"":""other""},
                ""b"":{""email"":""active@example.org"", ""chatgpt_account_id"":""active""},
                ""c"":{""email"":""pending@example.org"", ""chatgpt_account_id"":""missing""}}}";
            File.WriteAllText(auth, data);
            string usage = @"{""plan_type"":""plus"", ""rate_limit"":{
                ""primary_window"":{""used_percent"":45,""limit_window_seconds"":604800,""reset_at"":1800500000},
                ""secondary_window"":{""used_percent"":6,""limit_window_seconds"":18000,""reset_at"":1800000000}}}";
            var current = CCSwitch.ParseUsage(usage.Replace("45,", "66,").Replace("6,\"limit_window_seconds\":18000", "32,\"limit_window_seconds\":18000"));
            current.Email = "active@example.org";
            var accounts = CCSwitch.Read(root, current, (id, token) => {
                Check(id == "other" && token == "sample", "Only authorized account session");
                return CCSwitch.ParseUsage(usage);
            });
            Check(accounts.Count == 3 && accounts[0].Current && accounts[0].Snapshot == current, "Active first");
            Check(accounts[1].Default && accounts[1].Snapshot != null && accounts[2].Error != null, "Default, unavailable");
            var periods = CCSwitch.Periods(accounts[1].Snapshot);
            Check(periods[0].RemainingPercent == 94 && periods[1].RemainingPercent == 55, "Periods ordered by duration");
            Check(periods[0].ResetsAt < periods[1].ResetsAt, "Each period retains its reset time");
            var failed = CCSwitch.Read(root, current, (id, token) => { throw new WebException("private"); });
            Check(failed[0].Snapshot == current && failed[1].Error != null && !failed[1].Error.Contains("private"), "Partial failure");
            Check(File.ReadAllText(auth) == data && before.SequenceEqual(File.ReadAllBytes(db)), "Source data unchanged");

            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(MainForm);
            var notify = (NotifyIcon)type.GetField("_notifyIcon", flags).GetValue(form);
            var menu = notify.ContextMenuStrip;
            type.GetField("_lastSnapshot", flags).SetValue(form, current);
            type.GetField("_quotaMode", flags).SetValue(form, "weekly");
            type.GetMethod("DisplaySelectedQuota", flags).Invoke(form, null);
            var render = type.GetMethod("RenderAccounts", flags);
            render.Invoke(form, new object[] { accounts, null });
            Check(((ToolStripMenuItem)menu.Items[1]).Checked && menu.Items[1].Text.Contains("每周") &&
                menu.Items[2].Text.Contains("5 小时"), "Pinned period first");
            type.GetField("_quotaMode", flags).SetValue(form, "fiveHour");
            type.GetMethod("DisplaySelectedQuota", flags).Invoke(form, null);
            Check(menu.Items[1].Text.Contains("5 小时") && menu.Items[2].Text.Contains("每周"), "Switch period");
            Check(menu.Items[5] is AccountMenuRow && menu.Items[6].AccessibleName.Contains("94%"), "Menu list below details");
            Check(!menu.Items[6].AccessibleName.Contains("sample"), "No session material in menu");
            type.GetMethod("OpenTrayMenu", flags).Invoke(form,
                new object[] {notify, new MouseEventArgs(MouseButtons.Left, 1, 0, 0, 0)});
            Application.DoEvents();
            Check(menu.Visible && !form.Visible, "Left click opens menu without main form");
            Check(menu.Items[5].Height > 50 && menu.Items[7].Visible, "Visible multi-line account list");
            using (var bmp = new System.Drawing.Bitmap(menu.Width, menu.Height))
            {
                menu.DrawToBitmap(bmp, menu.ClientRectangle);
                bmp.Save("release/windows-tray.png", System.Drawing.Imaging.ImageFormat.Png);
            }
            menu.Close();
            render.Invoke(form, new object[] {null, null});
            Check(!menu.Items.OfType<AccountMenuRow>().Any(), "Hide accounts");
            File.Delete(db);
            File.WriteAllText(Path.Combine(root, "codex-login-stash.json"),
                @"{""logins"":{""a"":{""tokens"":{""account_id"":""other"",""access_token"":""test""}}}}");
            Check(CCSwitch.Read(root, current, (id, token) => CCSwitch.ParseUsage(usage))[1].Snapshot != null, "Login stash fallback");
            Console.WriteLine("CC Switch read-only, tray click, period ordering and partial failure checks passed.");
        }
        finally
        {
            Environment.SetEnvironmentVariable("CODEX_HOME", oldHome);
            Directory.Delete(root, true);
        }
    }
}
