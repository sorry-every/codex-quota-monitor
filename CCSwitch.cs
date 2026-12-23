using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace CodexQuotaMonitor
{
    internal sealed class AccountRow
    {
        internal string Email, Error;
        internal bool Current, Default;
        internal QuotaSnapshot Snapshot;
    }

    internal static class CCSwitch
    {
        internal static readonly string DirectoryPath =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cc-switch");

        private static object Value(Json obj, string name)
        {
            object value;
            return obj != null && obj.TryGetValue(name, out value) ? value : null;
        }

        private static string Text(Json obj, string name)
        {
            return (Value(obj, name) as string ?? "").Trim();
        }

        private static Json Parse(string raw)
        {
            return new JavaScriptSerializer { MaxJsonLength = 8388608 }.DeserializeObject(raw) as Json;
        }

        internal static List<AccountRow> Read(string root, QuotaSnapshot active, Func<string, string, QuotaSnapshot> query)
        {
            var store = Parse(File.ReadAllText(Path.Combine(root, "codex_oauth_auth.json"), Encoding.UTF8));
            var accounts = Value(store, "accounts") as Json;
            if (accounts == null) throw new InvalidDataException();
            var entries = accounts.Where(kv => kv.Value is Json).Select(kv => new {
                Key = kv.Key, Email = Text((Json)kv.Value, "email"), Id = Text((Json)kv.Value, "chatgpt_account_id")
            }).ToList();
            var emails = entries.ToLookup(a => a.Email, StringComparer.OrdinalIgnoreCase);
            var ids = entries.ToLookup(a => a.Id, StringComparer.Ordinal);
            var rows = new List<AccountRow>();
            var pending = new Dictionary<string, AccountRow>(StringComparer.Ordinal);
            foreach (var item in entries)
            {
                var row = new AccountRow {
                    Email = item.Email.Length == 0 ? "未提供邮箱" : item.Email,
                    Default = item.Key == Text(store, "default_account_id"),
                    Current = active != null && !active.IsBalance && active.Windows != null &&
                        item.Email.Length != 0 && emails[item.Email].Count() == 1 &&
                        String.Equals(item.Email, active.Email, StringComparison.OrdinalIgnoreCase)
                };
                if (row.Current) row.Snapshot = active;
                else if (item.Id.Length != 0 && ids[item.Id].Count() == 1) pending.Add(item.Id, row);
                else row.Error = "无法唯一匹配登录状态";
                rows.Add(row);
            }
            if (pending.Count != 0)
            {
                var sessions = Sessions(root, pending);
                Parallel.ForEach(pending, new ParallelOptions { MaxDegreeOfParallelism = 3 }, pair => {
                    string access;
                    if (!sessions.TryGetValue(pair.Key, out access))
                    {
                        pair.Value.Error = "暂无可用登录状态，请在 CC Switch 中查看";
                        return;
                    }
                    try { pair.Value.Snapshot = query(pair.Key, access); }
                    catch (WebException e)
                    {
                        using (var response = e.Response as HttpWebResponse)
                        {
                            pair.Value.Error = response == null ? "网络异常，暂时无法查询" :
                                (response.StatusCode == HttpStatusCode.Unauthorized || response.StatusCode == HttpStatusCode.Forbidden
                                 ? "请在 CC Switch 中检查登录状态" : "额度查询失败 · HTTP " + (int)response.StatusCode);
                        }
                    }
                    catch (Exception) { pair.Value.Error = "暂时无法读取额度"; }
                });
            }
            return rows.OrderByDescending(a => a.Current).ThenByDescending(a => a.Default).ThenBy(a => a.Email).ToList();
        }

        private static Dictionary<string, string> Sessions(string root, Dictionary<string, AccountRow> pending)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            Action<Json> add = auth => {
                var tokens = Value(auth, "tokens") as Json;
                string id = Text(tokens, "account_id"), access = Text(tokens, "access_token");
                if (pending.ContainsKey(id) && access.Length != 0 && !result.ContainsKey(id)) result.Add(id, access);
            };
            string stash = Path.Combine(root, "codex-login-stash.json");
            try
            {
                if (File.Exists(stash))
                {
                    var logins = Value(Parse(File.ReadAllText(stash, Encoding.UTF8)), "logins") as Json;
                    if (logins != null) foreach (var login in logins.Values) add(login as Json);
                }
            }
            catch (Exception) { /* An unreadable stash does not prevent a database lookup. */ }
            string db = Path.Combine(root, "cc-switch.db");
            if (result.Count < pending.Count && File.Exists(db))
            {
                try
                {
                    ReadProviders(db, raw => {
                        try { add(Value(Parse(raw), "auth") as Json); }
                        catch (ArgumentException) { }
                        catch (InvalidOperationException) { }
                    });
                }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
            }
            return result;
        }

        // Windows 10/11 include SQLite. Open the provider database read-only and never refresh OAuth credentials.
        private const string SQLite = "winsqlite3.dll";
        [DllImport(SQLite, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(SQLite, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int size, out IntPtr stmt, IntPtr tail);
        [DllImport(SQLite, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_step(IntPtr stmt);
        [DllImport(SQLite, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr sqlite3_column_text16(IntPtr stmt, int index);
        [DllImport(SQLite, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(SQLite, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_close(IntPtr db);

        private static void ReadProviders(string file, Action<string> consume)
        {
            IntPtr db = IntPtr.Zero, stmt = IntPtr.Zero;
            try
            {
                const int readOnly = 1;
                if (sqlite3_open_v2(Encoding.UTF8.GetBytes(file + "\0"), out db, readOnly, IntPtr.Zero) != 0) return;
                byte[] sql = Encoding.UTF8.GetBytes("SELECT settings_config FROM providers WHERE app_type='codex'\0");
                if (sqlite3_prepare_v2(db, sql, -1, out stmt, IntPtr.Zero) != 0) return;
                while (sqlite3_step(stmt) == 100)
                {
                    IntPtr text = sqlite3_column_text16(stmt, 0);
                    if (text != IntPtr.Zero) consume(Marshal.PtrToStringUni(text));
                }
            }
            finally
            {
                if (stmt != IntPtr.Zero) sqlite3_finalize(stmt);
                if (db != IntPtr.Zero) sqlite3_close(db);
            }
        }

        internal static QuotaSnapshot Query(string id, string access)
        {
            // The .NET Framework compiler defaults to legacy TLS when no relay has run.
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create("https://chatgpt.com/backend-api/wham/usage");
            request.AllowAutoRedirect = false;
            request.Timeout = request.ReadWriteTimeout = 8000;
            request.UserAgent = "codex-cli";
            request.Accept = "application/json";
            request.Headers[HttpRequestHeader.Authorization] = "Bearer " + access;
            request.Headers["ChatGPT-Account-Id"] = id;
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                if (response.StatusCode != HttpStatusCode.OK) throw new InvalidDataException();
                return ParseUsage(reader.ReadToEnd());
            }
        }

        internal static QuotaSnapshot ParseUsage(string raw)
        {
            Json data = Parse(raw), limits = Value(data, "rate_limit") as Json, windows = new Json();
            foreach (string key in new[] { "primary", "secondary" })
            {
                var w = Value(limits, key + "_window") as Json;
                if (Value(w, "used_percent") == null) continue;
                windows[key] = new Json {
                    { "usedPercent", w["used_percent"] },
                    { "windowDurationMins", Convert.ToInt64(Value(w, "limit_window_seconds")) / 60 },
                    { "resetsAt", Value(w, "reset_at") }
                };
            }
            var result = CodexDataService.SelectSnapshot(new QuotaSnapshot { Plan = Text(data, "plan_type"), Windows = windows }, "auto");
            // Validate both reset values on the worker before the UI renders them.
            Periods(result);
            return result;
        }

        internal static List<QuotaSnapshot> Periods(QuotaSnapshot snapshot)
        {
            var rows = new List<QuotaSnapshot>();
            if (snapshot == null || snapshot.IsBalance || snapshot.Windows == null) return rows;
            foreach (string key in new[] { "primary", "secondary" })
            {
                var window = Value(snapshot.Windows, key) as Json;
                if (Value(window, "usedPercent") == null) continue;
                rows.Add(CodexDataService.SelectSnapshot(new QuotaSnapshot {Windows = new Json {{"primary", window}}}, "auto"));
            }
            return rows.OrderBy(w => w.WindowMinutes).ToList();
        }

        internal static string Reset(QuotaSnapshot snapshot)
        {
            return snapshot.ResetsAt.HasValue
                ? "重置 " + snapshot.ResetsAt.Value.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)
                : "重置时间未知";
        }
    }

    // Account rows are informational. They never activate a different CC Switch login.
    internal sealed class AccountMenuRow : ToolStripLabel
    {
        private readonly string _email, _badge, _error;
        private readonly List<QuotaSnapshot> _periods;
        internal AccountMenuRow(AccountRow row)
        {
            _email = row.Email;
            _periods = CCSwitch.Periods(row.Snapshot);
            string plan = row.Snapshot == null ? null : row.Snapshot.Plan;
            _badge = String.Join(" · ", new[] { String.IsNullOrEmpty(plan) ? null : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(plan),
                row.Current ? "当前" : null, row.Default ? "默认" : null }.Where(t => t != null).ToArray());
            _error = row.Error ?? "暂无可用额度";
            AccessibleName = _email + " " + _badge + " " + (_periods.Count == 0 ? _error :
                String.Join(" ", _periods.Select(w => w.WindowLabel + " " + w.RemainingPercent + "% " + CCSwitch.Reset(w))));
            ToolTipText = AccessibleName;
        }

        public override Size GetPreferredSize(Size constrainingSize)
        {
            int unit = Font.Height + 5;
            return new Size(unit * 19, (1 + Math.Max(1, _periods == null ? 1 : _periods.Count)) * unit + 8);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int u = Font.Height + 5, x = u + 4, right = Width - 10;
            Color ink = SystemColors.MenuText;
            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
            int badge = Math.Min(7 * u, TextRenderer.MeasureText(_badge, Font).Width);
            TextRenderer.DrawText(e.Graphics, _email, Font, new Rectangle(x, 4, right - x - badge - 4, u), ink, flags);
            TextRenderer.DrawText(e.Graphics, _badge, Font, new Rectangle(right - badge, 4, badge, u), SystemColors.HotTrack, flags | TextFormatFlags.Right);
            int y = u + 4;
            if (_periods.Count == 0)
                TextRenderer.DrawText(e.Graphics, _error, Font, new Rectangle(x, y, right - x, u), ink, flags);
            foreach (QuotaSnapshot w in _periods)
            {
                TextRenderer.DrawText(e.Graphics, w.WindowLabel, Font, new Rectangle(x, y, u * 3, u), ink, flags);
                int bar = x + u * 3, width = u * 4;
                e.Graphics.FillRectangle(SystemBrushes.ControlLight, bar, y + u / 2 - 2, width, 5);
                e.Graphics.FillRectangle(SystemBrushes.Highlight, bar, y + u / 2 - 2, width * w.RemainingPercent / 100, 5);
                TextRenderer.DrawText(e.Graphics, w.RemainingPercent + "%", Font, new Rectangle(bar + width, y, u * 3, u), ink, flags | TextFormatFlags.Right);
                TextRenderer.DrawText(e.Graphics, CCSwitch.Reset(w), Font, new Rectangle(x + 10 * u, y, right - x - 10 * u, u), ink, flags | TextFormatFlags.Right);
                y += u;
            }
        }
    }
}
