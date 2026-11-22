using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LiveAnnouncer
{
    /// <summary>設定画面(閉じてもアプリはトレイに残る)。</summary>
    internal sealed class SettingsForm : Form
    {
        private readonly TrayApp _app;
        private readonly AppSettings _s;
        private CheckBox _enabled, _startup;
        private TextBox _channel, _template, _preview, _host, _password;
        private NumericUpDown _wait, _port;
        private Label _found, _status;
        private Button _btnCheck, _btnTest;
        private LiveInfo _last;

        public SettingsForm(TrayApp app)
        {
            _app = app;
            _s = AppSettings.Load();
            Build();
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
            ClientSize = new Size(500, 660);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var intro = Add<Label>(this, 12, 10, 476, 40,
                "OBS で配信が始まったら、YouTube の配信ページを調べて X の投稿画面を開きます。\r\n内容を確認して「ポスト」を押すだけで告知できます(X の API は使いません)。");
            intro.ForeColor = SystemColors.GrayText;

            _status = Add<Label>(this, 12, 52, 476, 20, "");
            _status.Font = new Font("Yu Gothic UI", 9F, FontStyle.Bold);

            _enabled = Add<CheckBox>(this, 14, 76, 470, 22, "配信が始まったら自動で X の投稿画面を開く");
            _enabled.Checked = _s.Enabled;
            _startup = Add<CheckBox>(this, 14, 100, 470, 22, "Windows の起動時に自動で開始する(通知領域で待機)");
            try { _startup.Checked = Startup.IsEnabled; } catch { }

            Add<Label>(this, 12, 134, 110, 20, "YouTube チャンネル");
            _channel = Add<TextBox>(this, 126, 131, 262, 23);
            _channel.Text = _s.Channel;
            _btnCheck = Add<Button>(this, 394, 130, 94, 25, "確認");
            Add<Label>(this, 126, 156, 362, 18, "@ハンドル または チャンネルの URL").ForeColor = SystemColors.GrayText;
            _found = Add<Label>(this, 12, 176, 476, 36, "");

            Add<Label>(this, 12, 216, 110, 20, "告知文");
            _template = Add<TextBox>(this, 126, 213, 362, 90);
            _template.Multiline = true;
            _template.AcceptsReturn = true;
            _template.ScrollBars = ScrollBars.Vertical;
            _template.Text = (_s.Template ?? AppSettings.DefaultTemplate).Replace("\r\n", "\n").Replace("\n", "\r\n");
            Add<Label>(this, 126, 306, 362, 36, "{title} 配信タイトル  {url} 配信の URL  {channel} チャンネル名\r\n{date} 日付  {time} 時刻").ForeColor = SystemColors.GrayText;

            Add<Label>(this, 12, 348, 110, 20, "プレビュー");
            _preview = Add<TextBox>(this, 126, 345, 362, 90);
            _preview.Multiline = true;
            _preview.ReadOnly = true;
            _preview.BackColor = SystemColors.Window;

            Add<Label>(this, 12, 446, 250, 20, "YouTube が「配信中」になるまで待つ(秒)");
            _wait = Add<NumericUpDown>(this, 266, 443, 70, 23);
            _wait.Minimum = 0; _wait.Maximum = 900;
            _wait.Value = Math.Min(900, Math.Max(0, _s.WaitForYouTubeSec));
            Add<Label>(this, 12, 470, 476, 20, "見つからないときは予約枠、それもなければチャンネルの /live のリンクを使います").ForeColor = SystemColors.GrayText;

            var gObs = Add<GroupBox>(this, 10, 496, 480, 104, "OBS への接続(OBS の ツール → WebSocket サーバー設定 で有効にしてください)");
            Add<Label>(gObs, 12, 28, 60, 20, "接続先");
            _host = Add<TextBox>(gObs, 76, 25, 150, 23); _host.Text = _s.ObsHost;
            Add<Label>(gObs, 240, 28, 50, 20, "ポート");
            _port = Add<NumericUpDown>(gObs, 292, 25, 80, 23); _port.Maximum = 65535; _port.Value = Math.Min(65535, Math.Max(0, _s.ObsPort));
            Add<Label>(gObs, 12, 60, 60, 20, "パスワード");
            _password = Add<TextBox>(gObs, 76, 57, 150, 23); _password.UseSystemPasswordChar = true; _password.Text = _s.ObsPassword;
            Add<Label>(gObs, 240, 60, 232, 36, "空欄・ポート 0 なら、この PC の\r\nOBS の設定を自動で使います").ForeColor = SystemColors.GrayText;

            _btnTest = Add<Button>(this, 12, 616, 190, 32, "今すぐ投稿画面を開く(テスト)");
            var save = Add<Button>(this, 304, 616, 90, 32, "保存");
            var close = Add<Button>(this, 398, 616, 90, 32, "閉じる");

            _template.TextChanged += (s, e) => UpdatePreview();
            _channel.TextChanged += (s, e) => { _last = null; _found.Text = ""; UpdatePreview(); };
            _btnCheck.Click += async (s, e) => await CheckAsync();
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

        private void Save()
        {
            if (YouTubeLive.ChannelUrl(_channel.Text) == null)
            {
                MessageBox.Show(this, "YouTube のチャンネルを @ハンドル か URL で入力してください", "LiveAnnouncer");
                return;
            }
            bool connectionChanged = _host.Text.Trim() != (_s.ObsHost ?? "") || (int)_port.Value != _s.ObsPort || _password.Text != _s.ObsPassword;
            _s.Enabled = _enabled.Checked;
            _s.Channel = _channel.Text.Trim();
            _s.Template = _template.Text.Replace("\r\n", "\n").TrimEnd();
            _s.WaitForYouTubeSec = (int)_wait.Value;
            _s.ObsHost = _host.Text.Trim().Length > 0 ? _host.Text.Trim() : "localhost";
            _s.ObsPort = (int)_port.Value;
            _s.ObsPassword = _password.Text;
            try
            {
                _s.Save();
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
            var sample = _last ?? new LiveInfo { VideoId = "XXXXXXXXXXX", Title = "(配信タイトル)", Author = "(チャンネル名)" };
            _preview.Text = XIntent.Fill(_template.Text, sample, YouTubeLive.LiveUrl(_channel.Text)).Replace("\n", "\r\n");
        }

        /// <summary>チャンネルの配信・予約を調べてプレビューに反映。調べられたら true。</summary>
        private async Task<bool> CheckAsync()
        {
            if (YouTubeLive.ChannelUrl(_channel.Text) == null)
            {
                _found.ForeColor = Color.Firebrick;
                _found.Text = "YouTube のチャンネルを @ハンドル か URL で入力してください";
                return false;
            }
            _btnCheck.Enabled = _btnTest.Enabled = false;
            _found.ForeColor = SystemColors.GrayText;
            _found.Text = "確認しています…";
            try
            {
                _last = await YouTubeLive.LookupAsync(_channel.Text);
                if (_last == null)
                {
                    _found.ForeColor = Color.DarkOrange;
                    _found.Text = "今は配信中・予約中の枠がありません(チャンネルの /live のリンクを使います)";
                }
                else
                {
                    _found.ForeColor = Color.SeaGreen;
                    _found.Text = $"{(_last.IsLive ? "配信中" : _last.IsUpcoming ? "予約枠" : "見つかりました")}: {_last.Title}";
                }
                UpdatePreview();
                return true;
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
