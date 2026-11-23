using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LiveAnnouncer
{
    /// <summary>
    /// Twitch のログイン(デバイスコード方式)。ブラウザでコードを確認して「許可」を押してもらう。
    /// </summary>
    internal sealed class TwitchLoginForm : Form
    {
        private readonly Label _code, _status;
        private readonly Button _open;
        private TwitchDeviceCode _device;
        private bool _closed;

        public string LoggedInName { get; private set; }

        public TwitchLoginForm()
        {
            Text = "Twitch にログイン";
            Font = new Font("Yu Gothic UI", 9F);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(420, 250);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;

            Controls.Add(new Label
            {
                Location = new Point(14, 12), Size = new Size(392, 54),
                Text = "ブラウザで Twitch の画面が開きます。下のコードが表示されていることを確認して「許可」を押してください。\r\n(配信タイトルを読み取るためだけに使います)",
            });
            _code = new Label
            {
                Location = new Point(14, 72), Size = new Size(392, 56), TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Consolas", 26F, FontStyle.Bold), ForeColor = Color.FromArgb(145, 70, 255), Text = "…",
            };
            Controls.Add(_code);
            _status = new Label { Location = new Point(14, 134), Size = new Size(392, 40), ForeColor = SystemColors.GrayText, Text = "準備しています…" };
            Controls.Add(_status);
            _open = new Button { Location = new Point(14, 204), Size = new Size(200, 32), Text = "ブラウザでもう一度開く", Enabled = false };
            _open.Click += (s, e) => OpenBrowser();
            Controls.Add(_open);
            var cancel = new Button { Location = new Point(316, 204), Size = new Size(90, 32), Text = "キャンセル", DialogResult = DialogResult.Cancel };
            Controls.Add(cancel);
            CancelButton = cancel;

            Shown += async (s, e) => await RunAsync();
            FormClosed += (s, e) => _closed = true;
        }

        private void OpenBrowser()
        {
            try { Process.Start(new ProcessStartInfo(_device.VerificationUri) { UseShellExecute = true })?.Dispose(); } catch { }
        }

        private async Task RunAsync()
        {
            try
            {
                _device = await TwitchApi.StartDeviceLoginAsync();
                _code.Text = _device.UserCode;
                _open.Enabled = true;
                _status.Text = "ブラウザで許可されるのを待っています…";
                OpenBrowser();

                var end = DateTime.UtcNow.AddSeconds(_device.ExpiresIn);
                while (!_closed && DateTime.UtcNow < end)
                {
                    await Task.Delay(_device.Interval * 1000);
                    if (_closed) return;
                    var token = await TwitchApi.PollDeviceLoginAsync(_device.DeviceCode);
                    if (token == null) continue;

                    var (login, display) = await TwitchApi.GetMeAsync(token.AccessToken);
                    var s = AppSettings.Load();
                    TwitchAuth.Store(s, token);
                    s.TwitchLogin = login;
                    s.TwitchDisplayName = display;
                    s.Save();
                    LoggedInName = display.Length > 0 ? display : login;
                    DialogResult = DialogResult.OK;
                    return;
                }
                if (!_closed) _status.Text = "時間切れになりました。もう一度ログインしてください";
            }
            catch (Exception ex)
            {
                if (_closed) return;
                _status.ForeColor = Color.Firebrick;
                _status.Text = ex.Message;
            }
        }
    }
}
