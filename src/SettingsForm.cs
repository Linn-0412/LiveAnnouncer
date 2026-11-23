using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LiveAnnouncer
{
    /// <summary>設定画面(閉じてもアプリはトレイに残る)。</summary>
    internal sealed class SettingsForm : Form
    {
        private static readonly string[] PlatformKeys = { "auto", "youtube", "twitch", "both" };

        private readonly TrayApp _app;
        private readonly AppSettings _s;
        private CheckBox _enabled, _startup;
        private ComboBox _platform;
        private TextBox _channel, _template, _preview, _host, _password;
        private NumericUpDown _wait, _port;
        private Label _found, _status, _twitchStatus;
        private Button _btnCheck, _btnTest, _btnTwitch;
        private Announcement _last;

        public SettingsForm(TrayApp app)
        {
            _app = app;
            _s = AppSettings.Load();
            Build();
            UpdateTwitch();
            UpdatePreview();
            RefreshStatus();
        }

        private static T Add<T>(Control parent, int x, int y, int w, int h, string text = null) where T : Control, new()
        {
            var c = new T { Location = new Point(x, y), Size = new Size(w, h) };
            if (text != null) c.Text = text;
            parent.Controls.Add(c);
            return c;
        }

        private void Build()
        {
            Text = $"LiveAnnouncer v{Updater.CurrentVersionText} - 配信告知ツール";
            Font = new Font("Yu Gothic UI", 9F);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(500, 740);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var intro = Add<Label>(this, 12, 10, 476, 40,
                "OBS で配信が始まったら、配信のタイトルと URL を調べて X の投稿画面を開きます。\r\n内容を確認して「ポスト」を押すだけで告知できます(X の API は使いません)。");
            intro.ForeColor = SystemColors.GrayText;

            _status = Add<Label>(this, 12, 52, 476, 20, "");
            _status.Font = new Font("Yu Gothic UI", 9F, FontStyle.Bold);

            _enabled = Add<CheckBox>(this, 14, 76, 470, 22, "配信が始まったら自動で X の投稿画面を開く");
            _enabled.Checked = _s.Enabled;
            _startup = Add<CheckBox>(this, 14, 100, 470, 22, "Windows の起動時に自動で開始する(通知領域で待機)");
            try { _startup.Checked = Startup.IsEnabled; } catch { }

            // --- 配信先
            Add<Label>(this, 12, 136, 110, 20, "告知する配信先");
            _platform = Add<ComboBox>(this, 126, 133, 362, 23);
            _platform.DropDownStyle = ComboBoxStyle.DropDownList;
            _platform.Items.AddRange(new object[]
            {
                "自動(OBS の配信先で判断)", "YouTube", "Twitch", "YouTube と Twitch の両方",
            });
            _platform.SelectedIndex = Math.Max(0, Array.IndexOf(PlatformKeys, _s.Platform ?? "auto"));

            Add<Label>(this, 12, 170, 110, 20, "YouTube チャンネル");
            _channel = Add<TextBox>(this, 126, 167, 262, 23);
            _channel.Text = _s.Channel;
            _btnCheck = Add<Button>(this, 394, 166, 94, 25, "確認");
            Add<Label>(this, 126, 192, 362, 18, "@ハンドル または チャンネルの URL(使わないなら空欄)").ForeColor = SystemColors.GrayText;

            Add<Label>(this, 12, 220, 110, 20, "Twitch");
            _twitchStatus = Add<Label>(this, 126, 220, 262, 20, "");
            _btnTwitch = Add<Button>(this, 394, 216, 94, 25, "ログイン");

            _found = Add<Label>(this, 12, 248, 476, 36, "");

            // --- 告知文
            Add<Label>(this, 12, 288, 110, 20, "告知文");
            _template = Add<TextBox>(this, 126, 285, 362, 90);
            _template.Multiline = true;
            _template.AcceptsReturn = true;
            _template.ScrollBars = ScrollBars.Vertical;
            _template.Text = (_s.Template ?? AppSettings.DefaultTemplate).Replace("\r\n", "\n").Replace("\n", "\r\n");
            Add<Label>(this, 126, 378, 362, 36,
                "{title} タイトル {url} 配信の URL {channel} チャンネル名 {game} ゲーム\r\n{youtube} {twitch} それぞれの URL  {date} 日付 {time} 時刻").ForeColor = SystemColors.GrayText;

            Add<Label>(this, 12, 420, 110, 20, "プレビュー");
            _preview = Add<TextBox>(this, 126, 417, 362, 90);
            _preview.Multiline = true;
            _preview.ReadOnly = true;
            _preview.BackColor = SystemColors.Window;

            Add<Label>(this, 12, 518, 250, 20, "配信が「配信中」になるまで待つ(秒)");
            _wait = Add<NumericUpDown>(this, 266, 515, 70, 23);
            _wait.Minimum = 0; _wait.Maximum = 900;
            _wait.Value = Math.Min(900, Math.Max(0, _s.WaitForYouTubeSec));
            Add<Label>(this, 12, 542, 476, 20, "見つからないときは予約枠やチャンネルのリンクを使います").ForeColor = SystemColors.GrayText;

            // --- OBS
            var gObs = Add<GroupBox>(this, 10, 568, 480, 112, "OBS への接続(OBS の ツール → WebSocket サーバー設定 で有効にしてください)");
            Add<Label>(gObs, 12, 28, 60, 20, "接続先");
            _host = Add<TextBox>(gObs, 76, 25, 150, 23); _host.Text = _s.ObsHost;
            Add<Label>(gObs, 240, 28, 50, 20, "ポート");
            _port = Add<NumericUpDown>(gObs, 292, 25, 80, 23); _port.Maximum = 65535; _port.Value = Math.Min(65535, Math.Max(0, _s.ObsPort));
            Add<Label>(gObs, 12, 60, 60, 20, "パスワード");
            _password = Add<TextBox>(gObs, 76, 57, 150, 23); _password.UseSystemPasswordChar = true; _password.Text = _s.ObsPassword;
            Add<Label>(gObs, 240, 60, 232, 36, "空欄・ポート 0 なら、この PC の\r\nOBS の設定を自動で使います").ForeColor = SystemColors.GrayText;

            _btnTest = Add<Button>(this, 12, 696, 190, 32, "今すぐ投稿画面を開く(テスト)");
            var save = Add<Button>(this, 304, 696, 90, 32, "保存");
            var close = Add<Button>(this, 398, 696, 90, 32, "閉じる");

            _template.TextChanged += (s, e) => UpdatePreview();
            _channel.TextChanged += (s, e) => { _last = null; _found.Text = ""; UpdatePreview(); };
            _platform.SelectedIndexChanged += (s, e) => { _last = null; UpdatePreview(); };
            _btnCheck.Click += async (s, e) => await CheckAsync();
            _btnTwitch.Click += (s, e) => ToggleTwitch();
            _btnTest.Click += async (s, e) => { if (await CheckAsync()) XIntent.Open(_preview.Text.Replace("\r\n", "\n")); };
            save.Click += (s, e) => Save();
            close.Click += (s, e) => Close();
            CancelButton = close;
        }

        public void RefreshStatus()
        {
            if (IsDisposed) return;
            var st = _app.ObsStatus;
            _status.Text = "OBS: " + st;
            _status.ForeColor = st.StartsWith("接続中") ? Color.SeaGreen : st.Contains("オフ") ? SystemColors.GrayText : Color.DarkOrange;
        }

        // ------------------------------------------------------------ Twitch

        private void UpdateTwitch()
        {
            var s = AppSettings.Load(); // ログインは別画面で保存されるので最新を読む
            if (!TwitchApi.Configured)
            {
                _twitchStatus.Text = "この版では使えません";
                _twitchStatus.ForeColor = SystemColors.GrayText;
                _btnTwitch.Enabled = false;
            }
            else if (s.TwitchLoggedIn)
            {
                _twitchStatus.Text = $"ログイン中: {(s.TwitchDisplayName.Length > 0 ? s.TwitchDisplayName : s.TwitchLogin)}";
                _twitchStatus.ForeColor = Color.SeaGreen;
                _btnTwitch.Text = "ログアウト";
            }
            else
            {
                _twitchStatus.Text = "ログインしていません(Twitch で配信する人だけ)";
                _twitchStatus.ForeColor = SystemColors.GrayText;
                _btnTwitch.Text = "ログイン";
            }
        }

        private void ToggleTwitch()
        {
            var s = AppSettings.Load();
            if (s.TwitchLoggedIn)
            {
                if (MessageBox.Show(this, "Twitch からログアウトしますか?", "LiveAnnouncer", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                s.ClearTwitch();
                try { s.Save(); } catch { }
            }
            else
            {
                using (var f = new TwitchLoginForm())
                    if (f.ShowDialog(this) == DialogResult.OK)
                    {
                        _found.ForeColor = Color.SeaGreen;
                        _found.Text = $"Twitch にログインしました: {f.LoggedInName}";
                    }
            }
            _last = null;
            UpdateTwitch();
            UpdatePreview();
        }

        // ------------------------------------------------------------ 保存・プレビュー

        /// <summary>画面の内容を反映した設定(Twitch のトークンはファイルの最新を使う)。</summary>
        private AppSettings Collect()
        {
            var s = AppSettings.Load();
            s.Enabled = _enabled.Checked;
            s.Platform = PlatformKeys[Math.Max(0, _platform.SelectedIndex)];
            s.Channel = _channel.Text.Trim();
            s.Template = _template.Text.Replace("\r\n", "\n").TrimEnd();
            s.WaitForYouTubeSec = (int)_wait.Value;
            s.ObsHost = _host.Text.Trim().Length > 0 ? _host.Text.Trim() : "localhost";
            s.ObsPort = (int)_port.Value;
            s.ObsPassword = _password.Text;
            return s;
        }

        private void Save()
        {
            var s = Collect();
            if (s.Channel.Length > 0 && !s.YouTubeConfigured)
            {
                MessageBox.Show(this, "YouTube のチャンネルを @ハンドル か URL で入力してください", "LiveAnnouncer");
                return;
            }
            if (!s.YouTubeConfigured && !s.TwitchLoggedIn)
            {
                MessageBox.Show(this, "YouTube のチャンネルを入力するか、Twitch にログインしてください", "LiveAnnouncer");
                return;
            }
            bool connectionChanged = s.ObsHost != (_s.ObsHost ?? "") || s.ObsPort != _s.ObsPort || _password.Text != _s.ObsPassword;
            try
            {
                s.Save();
                Startup.Set(_startup.Checked, Application.ExecutablePath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "保存できませんでした: " + ex.Message, "LiveAnnouncer");
                return;
            }
            if (connectionChanged) _app.Reconnect();
            Close();
        }

        private void UpdatePreview()
        {
            _preview.Text = XIntent.Fill(_template.Text, _last ?? Announcement.Sample(Collect())).Replace("\n", "\r\n");
        }

        /// <summary>今の配信・予約を調べてプレビューに反映。調べられたら true。</summary>
        private async Task<bool> CheckAsync()
        {
            var s = Collect();
            if (s.Channel.Length > 0 && !s.YouTubeConfigured)
            {
                _found.ForeColor = Color.Firebrick;
                _found.Text = "YouTube のチャンネルを @ハンドル か URL で入力してください";
                return false;
            }
            if (!s.YouTubeConfigured && !s.TwitchLoggedIn)
            {
                _found.ForeColor = Color.Firebrick;
                _found.Text = "YouTube のチャンネルを入力するか、Twitch にログインしてください";
                return false;
            }
            _btnCheck.Enabled = _btnTest.Enabled = false;
            _found.ForeColor = SystemColors.GrayText;
            _found.Text = "確認しています…";
            try
            {
                _last = await Announcer.BuildAsync(s, _app.Obs, wait: false);
                var where = _last.Platform == "twitch" ? "Twitch" : "YouTube";
                if (_last.Found)
                {
                    _found.ForeColor = Color.SeaGreen;
                    _found.Text = $"{where}: {_last.Title}";
                }
                else
                {
                    _found.ForeColor = Color.DarkOrange;
                    _found.Text = $"{where}: 今は配信中・予約中の枠がありません(チャンネルのリンクを使います)";
                }
                if (_last.Notes.Count > 0) _found.Text += "\r\n" + string.Join(" / ", _last.Notes);
                UpdatePreview();
                return _last.Url.Length > 0;
            }
            catch (Exception ex)
            {
                _found.ForeColor = Color.Firebrick;
                _found.Text = "確認できませんでした: " + ex.Message;
                return false;
            }
            finally
            {
                if (!IsDisposed) _btnCheck.Enabled = _btnTest.Enabled = true;
            }
        }
    }
}
