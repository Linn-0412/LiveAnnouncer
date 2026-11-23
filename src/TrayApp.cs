using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LiveAnnouncer
{
    /// <summary>
    /// タスクトレイに常駐し、OBS の配信開始を検知したら X の投稿画面を開く。
    /// </summary>
    internal sealed class TrayApp : ApplicationContext
    {
        private readonly Control _ui = new Control(); // 受信スレッドから UI スレッドへ戻すため
        private readonly NotifyIcon _tray;
        private readonly ObsClient _obs = new ObsClient();
        private readonly ToolStripMenuItem _miEnabled, _miUpdate, _miStatus;
        private SettingsForm _form;
        private Updater.ReleaseInfo _pendingUpdate;
        private bool _announcing, _exiting;

        public string ObsStatus { get; private set; } = "未接続";

        public TrayApp(EventWaitHandle showEvent, bool justUpdated, bool fromStartup)
        {
            _ui.CreateControl();
            _ = _ui.Handle;
            Startup.RefreshIfMoved(Application.ExecutablePath);

            var menu = new ContextMenuStrip();
            _miStatus = new ToolStripMenuItem("OBS: 未接続") { Enabled = false };
            _miEnabled = new ToolStripMenuItem("配信開始時に自動で告知する", null, (s, e) => ToggleEnabled());
            _miUpdate = new ToolStripMenuItem("更新を確認", null, async (s, e) => await UpdateAsync(manual: true));
            menu.Items.Add(_miStatus);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("設定を開く", null, (s, e) => ShowSettings());
            menu.Items.Add("今すぐ告知する", null, async (s, e) => await AnnounceNowAsync());
            menu.Items.Add(_miEnabled);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_miUpdate);
            menu.Items.Add("終了", null, (s, e) => Exit());
            menu.Opening += (s, e) => _miEnabled.Checked = AppSettings.Load().Enabled;

            Icon icon;
            try { icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { icon = SystemIcons.Application; }
            _tray = new NotifyIcon { Icon = icon, Text = "LiveAnnouncer", ContextMenuStrip = menu, Visible = true };
            _tray.DoubleClick += (s, e) => ShowSettings();

            _obs.EventReceived += (type, data) =>
            {
                if (type == "StreamStateChanged" && J.S(data, "outputState") == "OBS_WEBSOCKET_OUTPUT_STARTED")
                    Post(async () => await OnStreamStartedAsync());
            };
            _obs.Disconnected += reason => Post(() => SetStatus("未接続"));

            // 2 つ目に起動されたら、こちらの設定画面を開く
            new Thread(() =>
            {
                while (!_exiting) { try { if (showEvent.WaitOne(1000)) Post(ShowSettings); } catch { return; } }
            }) { IsBackground = true }.Start();

            var s0 = AppSettings.Load();
            if (justUpdated) Balloon($"v{Updater.CurrentVersionText} に更新しました");
            if (!AppSettings.Exists || (!s0.YouTubeConfigured && !s0.TwitchLoggedIn))
            {
                Post(ShowSettings); // 初回は設定画面から
            }
            else if (!fromStartup && !justUpdated)
            {
                Balloon("通知領域で待機しています。OBS で配信を始めると X の投稿画面を開きます");
            }

            _ = RunAsync();
            _ = AutoCheckUpdateAsync();
        }

        private void Post(Action a)
        {
            try { if (!_exiting) _ui.BeginInvoke(a); } catch { }
        }

        private void Balloon(string text, ToolTipIcon icon = ToolTipIcon.Info)
        {
            try { _tray.ShowBalloonTip(5000, "LiveAnnouncer", text, icon); } catch { }
        }

        private void SetStatus(string status)
        {
            ObsStatus = status;
            _miStatus.Text = "OBS: " + status;
            var tip = "LiveAnnouncer - OBS: " + status;
            _tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
            _form?.RefreshStatus();
        }

        // ------------------------------------------------------------ OBS

        private async Task RunAsync()
        {
            while (!_exiting)
            {
                var s = AppSettings.Load();
                if (s.Enabled && !_obs.IsConnected) await TryConnectAsync(s);
                else if (!s.Enabled && _obs.IsConnected) { _obs.Close(); SetStatus("自動告知オフ"); }
                else if (!s.Enabled) SetStatus("自動告知オフ");
                await Task.Delay(_obs.IsConnected ? 5000 : 10000);
            }
        }

        private async Task TryConnectAsync(AppSettings s)
        {
            var cfg = ObsLocalConfig.Read();
            if (s.IsLocal && cfg.Found && !cfg.Enabled) { SetStatus("WebSocket サーバーが無効です"); return; }
            int port = s.ObsPort > 0 ? s.ObsPort : cfg.Port;
            var password = !string.IsNullOrEmpty(s.ObsPassword) ? s.ObsPassword : (s.IsLocal ? cfg.Password : "");
            try
            {
                await _obs.ConnectAsync(string.IsNullOrWhiteSpace(s.ObsHost) ? "localhost" : s.ObsHost.Trim(), port, password,
                    64 /* Outputs */, TimeSpan.FromSeconds(3));
                SetStatus("接続中(配信開始を待っています)");
            }
            catch (Exception ex)
            {
                bool obsRunning = Process.GetProcessesByName("obs64").Length > 0 || Process.GetProcessesByName("obs32").Length > 0;
                SetStatus(!s.IsLocal || obsRunning ? ex.Message : "OBS が起動していません");
            }
        }

        /// <summary>設定を変えたときに繋ぎ直す。</summary>
        public void Reconnect()
        {
            _obs.Close();
            SetStatus("接続し直しています…");
        }

        // ------------------------------------------------------------ 告知

        private async Task OnStreamStartedAsync()
        {
            var s = AppSettings.Load();
            if (!s.Enabled || _announcing) return;
            if (!s.YouTubeConfigured && !s.TwitchLoggedIn)
            {
                Balloon("配信開始を検知しましたが、YouTube のチャンネルも Twitch のログインも設定されていません", ToolTipIcon.Warning);
                return;
            }
            _announcing = true;
            try
            {
                Balloon("配信開始を検知しました。配信ページを確認しています…");
                var a = await Announcer.BuildAsync(s, _obs, wait: true);
                if (a.Url.Length == 0)
                {
                    Balloon("告知できませんでした: " + string.Join(" / ", a.Notes), ToolTipIcon.Warning);
                    return;
                }
                XIntent.Open(XIntent.Fill(s.Template, a));
                var notes = a.Notes.Count > 0 ? "(" + string.Join(" / ", a.Notes) + ")" : "";
                Balloon((a.Found
                    ? "X の投稿画面を開きました。「ポスト」を押すと告知されます"
                    : "配信が見つからなかったので、チャンネルのリンクで投稿画面を開きました") + notes,
                    a.Notes.Count > 0 ? ToolTipIcon.Warning : ToolTipIcon.Info);
            }
            catch (Exception ex) { Balloon("告知できませんでした: " + ex.Message, ToolTipIcon.Error); }
            finally { _announcing = false; }
        }

        private async Task AnnounceNowAsync()
        {
            var s = AppSettings.Load();
            if (!s.YouTubeConfigured && !s.TwitchLoggedIn) { ShowSettings(); return; }
            try
            {
                var a = await Announcer.BuildAsync(s, _obs, wait: false);
                if (a.Url.Length == 0) { Balloon("告知できませんでした: " + string.Join(" / ", a.Notes), ToolTipIcon.Warning); return; }
                XIntent.Open(XIntent.Fill(s.Template, a));
            }
            catch (Exception ex) { Balloon("告知できませんでした: " + ex.Message, ToolTipIcon.Error); }
        }

        public ObsClient Obs => _obs;

        private void ToggleEnabled()
        {
            var s = AppSettings.Load();
            s.Enabled = !s.Enabled;
            try { s.Save(); } catch { }
            Balloon(s.Enabled ? "配信開始時に自動で告知します" : "自動告知をオフにしました");
        }

        // ------------------------------------------------------------ 画面

        private void ShowSettings()
        {
            if (_form == null || _form.IsDisposed)
            {
                _form = new SettingsForm(this);
                _form.FormClosed += (s, e) => _form = null;
            }
            _form.Show();
            if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
            _form.TopMost = true; _form.TopMost = false;
            _form.Activate();
        }

        private void Exit()
        {
            _exiting = true;
            _obs.Close();
            _form?.Close();
            _tray.Visible = false;
            _tray.Dispose();
            ExitThread();
        }

        // ------------------------------------------------------------ 更新

        private async Task AutoCheckUpdateAsync()
        {
            await Task.Delay(5000);
            try
            {
                var info = await Updater.CheckAsync();
                if (info == null) return;
                _pendingUpdate = info;
                _miUpdate.Text = $"v{info.Version} に更新";
                Balloon($"新しいバージョン v{info.Version} があります。右クリックメニューの「v{info.Version} に更新」から更新できます");
            }
            catch { }
        }

        public async Task UpdateAsync(bool manual)
        {
            try
            {
                var info = _pendingUpdate ?? await Updater.CheckAsync();
                if (info == null)
                {
                    if (manual) Balloon($"最新バージョンです(v{Updater.CurrentVersionText})");
                    return;
                }
                if (MessageBox.Show($"v{Updater.CurrentVersionText} → v{info.Version} に更新します。\r\n更新後、自動で再起動します。",
                        "LiveAnnouncer", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
                var exe = Application.ExecutablePath;
                await Updater.InstallAsync(info, exe);
                Process.Start(new ProcessStartInfo(exe, "--updated") { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) })?.Dispose();
                Exit();
            }
            catch (UnauthorizedAccessException)
            {
                OfferManualDownload("このフォルダには書き込めないため、自動で更新できませんでした。\r\n(Program Files などに置いている場合は、デスクトップなどに移すと自動更新できます)");
            }
            catch (Exception ex)
            {
                OfferManualDownload("更新できませんでした。\r\n" + ex.Message);
            }
        }

        private static void OfferManualDownload(string message)
        {
            if (MessageBox.Show(message + "\r\n\r\nダウンロードページを開きますか?", "LiveAnnouncer",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            {
                try { Process.Start(new ProcessStartInfo(Updater.ReleasesPage) { UseShellExecute = true })?.Dispose(); } catch { }
            }
        }
    }
}
