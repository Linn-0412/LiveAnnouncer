using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LiveAnnouncer
{
    /// <summary>Twitch へのログインが必要(未ログイン・期限切れ)。</summary>
    internal sealed class TwitchLoginRequiredException : Exception
    {
        public TwitchLoginRequiredException(string message) : base(message) { }
    }

    internal sealed class TwitchToken
    {
        public string AccessToken, RefreshToken;
        public int ExpiresIn;
    }

    internal sealed class TwitchDeviceCode
    {
        public string DeviceCode, UserCode, VerificationUri;
        public int ExpiresIn, Interval;
    }

    internal sealed class TwitchStream
    {
        public string Title = "", Game = "", Login = "", UserName = "";
    }

    /// <summary>
    /// Twitch 公式 API(Helix)。ログインはデバイスコード方式(Public クライアントなのでシークレット不要)。
    /// </summary>
    internal static class TwitchApi
    {
        /// <summary>dev.twitch.tv に「Public」で登録したアプリの Client ID(公開してよい値)。</summary>
        public const string ClientId = "php0gxuuy6yg5bk71xqet5w1v7yjqu";

        public static bool Configured => ClientId.Length > 0;

        private static readonly HttpClient Http = CreateClient();
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        private static HttpClient CreateClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("LiveAnnouncer");
            return c;
        }

        private static async Task<(int status, Dictionary<string, object> body)> PostFormAsync(string url, Dictionary<string, string> form)
        {
            using (var res = await Http.PostAsync(url, new FormUrlEncodedContent(form)).ConfigureAwait(false))
            {
                var text = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                Dictionary<string, object> body;
                try { body = J.D(Json.DeserializeObject(text)); } catch { body = new Dictionary<string, object>(); }
                return ((int)res.StatusCode, body);
            }
        }

        private static TwitchToken ToToken(Dictionary<string, object> b) => new TwitchToken
        {
            AccessToken = J.S(b, "access_token"),
            RefreshToken = J.S(b, "refresh_token"),
            ExpiresIn = (int)J.N(b, "expires_in", 3600),
        };

        /// <summary>ログインを始める(ユーザーはブラウザでコードを確認して許可する)。</summary>
        public static async Task<TwitchDeviceCode> StartDeviceLoginAsync()
        {
            var (status, b) = await PostFormAsync("https://id.twitch.tv/oauth2/device",
                new Dictionary<string, string> { ["client_id"] = ClientId, ["scopes"] = "" });
            if (status != 200) throw new InvalidOperationException("Twitch のログインを開始できませんでした: " + J.S(b, "message"));
            return new TwitchDeviceCode
            {
                DeviceCode = J.S(b, "device_code"),
                UserCode = J.S(b, "user_code"),
                VerificationUri = J.S(b, "verification_uri"),
                ExpiresIn = (int)J.N(b, "expires_in", 1800),
                Interval = Math.Max(1, (int)J.N(b, "interval", 5)),
            };
        }

        /// <summary>ユーザーが許可したかを確認する。まだなら null。</summary>
        public static async Task<TwitchToken> PollDeviceLoginAsync(string deviceCode)
        {
            var (status, b) = await PostFormAsync("https://id.twitch.tv/oauth2/token", new Dictionary<string, string>
            {
                ["client_id"] = ClientId,
                ["scopes"] = "",
                ["device_code"] = deviceCode,
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
            });
            if (status == 200) return ToToken(b);
            var msg = J.S(b, "message");
            if (msg == "authorization_pending" || msg == "slow_down") return null;
            throw new InvalidOperationException(msg == "invalid device code" ? "ログインの有効期限が切れました。もう一度やり直してください" : "Twitch にログインできませんでした: " + msg);
        }

        public static async Task<TwitchToken> RefreshAsync(string refreshToken)
        {
            var (status, b) = await PostFormAsync("https://id.twitch.tv/oauth2/token", new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refreshToken,
                ["client_id"] = ClientId,
            });
            if (status == 200) return ToToken(b);
            // Public クライアントのリフレッシュトークンは 30 日で切れる・1 回しか使えない
            throw new TwitchLoginRequiredException("Twitch のログインの有効期限が切れました。もう一度ログインしてください");
        }

        private static async Task<Dictionary<string, object>> GetAsync(string url, string accessToken)
        {
            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                req.Headers.Add("Client-Id", ClientId);
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
                using (var res = await Http.SendAsync(req).ConfigureAwait(false))
                {
                    if (res.StatusCode == HttpStatusCode.Unauthorized) throw new UnauthorizedAccessException("Twitch のトークンが無効です");
                    res.EnsureSuccessStatusCode();
                    return J.D(Json.DeserializeObject(await res.Content.ReadAsStringAsync().ConfigureAwait(false)));
                }
            }
        }

        /// <summary>ログインしている本人(login, 表示名)。</summary>
        public static async Task<(string Login, string DisplayName)> GetMeAsync(string accessToken)
        {
            var d = await GetAsync("https://api.twitch.tv/helix/users", accessToken);
            var arr = J.A(d, "data");
            if (arr.Length == 0) throw new InvalidOperationException("Twitch のユーザー情報を取得できませんでした");
            var u = J.D(arr[0]);
            return (J.S(u, "login"), J.S(u, "display_name"));
        }

        /// <summary>配信中ならその情報、配信していなければ null。</summary>
        public static async Task<TwitchStream> GetStreamAsync(string accessToken, string login)
        {
            var d = await GetAsync("https://api.twitch.tv/helix/streams?user_login=" + Uri.EscapeDataString(login), accessToken);
            var arr = J.A(d, "data");
            if (arr.Length == 0) return null;
            var s = J.D(arr[0]);
            if (J.S(s, "type") != "live") return null;
            return new TwitchStream { Title = J.S(s, "title"), Game = J.S(s, "game_name"), Login = J.S(s, "user_login"), UserName = J.S(s, "user_name") };
        }
    }

    /// <summary>保存しているトークンの管理(期限が近ければ更新して保存し直す)。</summary>
    internal static class TwitchAuth
    {
        public static async Task<string> GetAccessTokenAsync()
        {
            var s = AppSettings.Load();
            if (!s.TwitchLoggedIn) throw new TwitchLoginRequiredException("Twitch にログインしていません");
            if (s.TwitchExpiresUtc > DateTime.UtcNow.AddMinutes(2)) return s.TwitchAccessToken;
            TwitchToken t;
            try { t = await TwitchApi.RefreshAsync(s.TwitchRefreshToken); }
            catch (TwitchLoginRequiredException)
            {
                s.ClearTwitch();
                try { s.Save(); } catch { }
                throw;
            }
            Store(s, t);
            s.Save();
            return t.AccessToken;
        }

        public static void Store(AppSettings s, TwitchToken t)
        {
            s.TwitchAccessToken = t.AccessToken;
            s.TwitchRefreshToken = t.RefreshToken;
            s.TwitchExpiresUtc = DateTime.UtcNow.AddSeconds(Math.Max(60, t.ExpiresIn));
        }

        /// <summary>Twitch 側が「配信中」になるまで待つ。</summary>
        public static async Task<TwitchStream> WaitForLiveAsync(string login, int waitSec)
        {
            var end = DateTime.UtcNow.AddSeconds(Math.Max(0, waitSec));
            while (true)
            {
                try
                {
                    var st = await TwitchApi.GetStreamAsync(await GetAccessTokenAsync(), login);
                    if (st != null) return st;
                }
                catch (TwitchLoginRequiredException) { throw; }
                catch { }
                if (DateTime.UtcNow >= end) return null;
                await Task.Delay(10000);
            }
        }
    }
}
