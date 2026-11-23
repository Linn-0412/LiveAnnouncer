using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace LiveAnnouncer
{
    /// <summary>告知文に差し込む値(配信先に関係なく共通)。</summary>
    internal sealed class Announcement
    {
        public string Platform = "";   // "youtube" / "twitch"(メインの配信先)
        public string Title = "";
        public string Url = "";
        public string Channel = "";
        public string Game = "";
        public string YouTubeUrl = "";
        public string TwitchUrl = "";
        public bool Found;             // 配信(または予約枠)が見つかったか
        public List<string> Notes = new List<string>();

        public static Announcement Sample(AppSettings s) => new Announcement
        {
            Platform = "youtube",
            Title = "(配信タイトル)",
            Url = "https://www.youtube.com/watch?v=XXXXXXXXXXX",
            Channel = "(チャンネル名)",
            Game = "(ゲーム名)",
            YouTubeUrl = "https://www.youtube.com/watch?v=XXXXXXXXXXX",
            TwitchUrl = s.TwitchLoggedIn ? s.TwitchUrl : "https://www.twitch.tv/(チャンネル名)",
            Found = true,
        };
    }

    internal static class Announcer
    {
        /// <summary>今回告知する配信先(先頭がメイン)。OBS の配信先で自動判断することもできる。</summary>
        public static async Task<List<string>> DecidePlatformsAsync(AppSettings s, ObsClient obs)
        {
            var configured = new List<string>();
            if (s.YouTubeConfigured) configured.Add("youtube");
            if (s.TwitchLoggedIn) configured.Add("twitch");

            switch (s.Platform)
            {
                case "youtube": return new List<string> { "youtube" };
                case "twitch": return new List<string> { "twitch" };
                case "both": return configured.Count > 0 ? configured : new List<string> { "youtube" };
            }
            // 自動: OBS の配信先(サービス名)を見る
            if (obs != null && obs.IsConnected)
            {
                try
                {
                    var svc = await obs.RequestAsync("GetStreamServiceSettings");
                    var ss = J.D(J.Get(svc, "streamServiceSettings"));
                    var name = (J.S(ss, "service") + " " + J.S(ss, "server")).ToLowerInvariant();
                    if (name.Contains("twitch")) return new List<string> { "twitch" };
                    if (name.Contains("youtube")) return new List<string> { "youtube" };
                }
                catch { }
            }
            return configured.Count > 0 ? configured : new List<string> { "youtube" };
        }

        /// <summary>配信情報を集める。wait なら各サービスが「配信中」になるまで待つ。</summary>
        public static async Task<Announcement> BuildAsync(AppSettings s, ObsClient obs, bool wait)
        {
            var platforms = await DecidePlatformsAsync(s, obs);
            var a = new Announcement
            {
                Platform = platforms[0],
                YouTubeUrl = s.YouTubeConfigured ? YouTubeLive.LiveUrl(s.Channel) : "",
                TwitchUrl = s.TwitchUrl,
            };

            Task<LiveInfo> yt = null;
            Task<TwitchStream> tw = null;
            if (platforms.Contains("youtube"))
            {
                if (!s.YouTubeConfigured) a.Notes.Add("YouTube チャンネルが設定されていません");
                else yt = wait ? YouTubeLive.WaitForLiveAsync(s.Channel, s.WaitForYouTubeSec) : YouTubeLive.LookupAsync(s.Channel);
            }
            if (platforms.Contains("twitch"))
            {
                if (!TwitchApi.Configured) a.Notes.Add("この版は Twitch に対応していません");
                else if (!s.TwitchLoggedIn) a.Notes.Add("Twitch にログインしていません");
                else tw = wait ? TwitchAuth.WaitForLiveAsync(s.TwitchLogin, s.WaitForYouTubeSec)
                               : TwitchApi.GetStreamAsync(await TwitchAuth.GetAccessTokenAsync(), s.TwitchLogin);
            }

            LiveInfo ytInfo = null;
            TwitchStream twInfo = null;
            try { if (yt != null) ytInfo = await yt; } catch (Exception ex) { a.Notes.Add("YouTube: " + ex.Message); }
            try { if (tw != null) twInfo = await tw; } catch (Exception ex) { a.Notes.Add("Twitch: " + ex.Message); }

            if (ytInfo != null) a.YouTubeUrl = ytInfo.Url;

            // メインの配信先の情報を {title} {url} などに使う(取れなければもう一方)
            void FromYouTube() { a.Title = ytInfo.Title; a.Channel = ytInfo.Author; a.Url = ytInfo.Url; a.Found = true; }
            void FromTwitch() { a.Title = twInfo.Title; a.Channel = twInfo.UserName; a.Game = twInfo.Game; a.Url = s.TwitchUrl; a.Found = true; }
            if (a.Platform == "twitch") { if (twInfo != null) FromTwitch(); else if (ytInfo != null) FromYouTube(); }
            else { if (ytInfo != null) FromYouTube(); else if (twInfo != null) FromTwitch(); }
            if (twInfo != null && a.Game.Length == 0) a.Game = twInfo.Game;

            if (a.Url.Length == 0) a.Url = a.Platform == "twitch" && a.TwitchUrl.Length > 0 ? a.TwitchUrl : a.YouTubeUrl.Length > 0 ? a.YouTubeUrl : a.TwitchUrl;
            return a;
        }
    }

    /// <summary>告知文を作って X の投稿画面を開く(ポストはユーザーが押す)。</summary>
    internal static class XIntent
    {
        public static string Fill(string template, Announcement a)
        {
            var now = DateTime.Now;
            var values = new Dictionary<string, string>
            {
                ["{title}"] = a?.Title ?? "",
                ["{url}"] = a?.Url ?? "",
                ["{channel}"] = a?.Channel ?? "",
                ["{game}"] = a?.Game ?? "",
                ["{youtube}"] = a?.YouTubeUrl ?? "",
                ["{twitch}"] = a?.TwitchUrl ?? "",
                ["{date}"] = now.ToString("M/d"),
                ["{time}"] = now.ToString("H:mm"),
            };
            var lines = new List<string>();
            foreach (var line in (template ?? AppSettings.DefaultTemplate).Replace("\r\n", "\n").Split('\n'))
            {
                // 行の中の差し込みが全部空なら行ごと消す(例: 「Twitch: {twitch}」を Twitch を使わない人が残していても出ない)
                bool hasPlaceholder = false, anyValue = false;
                var filled = line;
                foreach (var kv in values)
                {
                    if (!line.Contains(kv.Key)) continue;
                    hasPlaceholder = true;
                    if (kv.Value.Length > 0) anyValue = true;
                    filled = filled.Replace(kv.Key, kv.Value);
                }
                if (hasPlaceholder && !anyValue) continue;
                lines.Add(filled);
            }
            return string.Join("\n", lines).Trim();
        }

        public static void Open(string text)
        {
            var url = "https://x.com/intent/post?text=" + Uri.EscapeDataString(text);
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
    }
}
