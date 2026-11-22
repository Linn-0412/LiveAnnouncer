using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LiveAnnouncer
{
    /// <summary>チャンネルの「/live」ページで見つかった配信。</summary>
    internal sealed class LiveInfo
    {
        public string VideoId;
        public string Title = "";
        public string Author = "";
        public bool IsLive;
        public bool IsUpcoming;
        public string Url => "https://www.youtube.com/watch?v=" + VideoId;
    }

    /// <summary>YouTube の API キーなしで、チャンネルの配信中・予約中の動画を調べる。</summary>
    internal static class YouTubeLive
    {
        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            // 通常のブラウザと同じページを返してもらうため
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36");
            c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("ja,en;q=0.8");
            return c;
        }

        /// <summary>入力(@ハンドル / URL / チャンネル ID)をチャンネルの URL にする。不正なら null。</summary>
        public static string ChannelUrl(string input)
        {
            var s = (input ?? "").Trim();
            if (s.Length == 0) return null;
            if (s.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                if (!Uri.TryCreate(s, UriKind.Absolute, out var u) || !u.Host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase)) return null;
                var parts = u.AbsolutePath.Trim('/').Split('/');
                if (parts.Length >= 1 && parts[0].StartsWith("@")) return "https://www.youtube.com/" + parts[0];
                if (parts.Length >= 2 && (parts[0] == "channel" || parts[0] == "c" || parts[0] == "user")) return $"https://www.youtube.com/{parts[0]}/{parts[1]}";
                return null;
            }
            if (s.StartsWith("@")) return "https://www.youtube.com/" + s;
            if (Regex.IsMatch(s, @"^UC[\w-]{22}$")) return "https://www.youtube.com/channel/" + s;
            return "https://www.youtube.com/@" + s;
        }

        public static string LiveUrl(string channelInput) => (ChannelUrl(channelInput) ?? "https://www.youtube.com") + "/live";

        /// <summary>配信中・予約中の動画。どちらもなければ null。</summary>
        public static async Task<LiveInfo> LookupAsync(string channelInput)
        {
            var ch = ChannelUrl(channelInput) ?? throw new ArgumentException("YouTube のチャンネルを @ハンドル か URL で入力してください");
            var html = await Http.GetStringAsync(ch + "/live").ConfigureAwait(false);
            var canonical = Regex.Match(html, "<link rel=\"canonical\" href=\"([^\"]+)\"").Groups[1].Value;
            var id = Regex.Match(canonical, @"watch\?v=([\w-]{11})").Groups[1].Value;
            if (id.Length == 0) return null; // 配信も予約もない(チャンネルページが返る)

            var info = new LiveInfo
            {
                VideoId = id,
                IsLive = html.Contains("\"isLiveNow\":true"),
                IsUpcoming = html.Contains("\"isUpcoming\":true"),
            };
            try
            {
                // タイトルは公式の oEmbed から取る(ページの書式が変わっても壊れにくい)
                var json = await Http.GetStringAsync("https://www.youtube.com/oembed?format=json&url=" + Uri.EscapeDataString(info.Url)).ConfigureAwait(false);
                var d = J.D(new JavaScriptSerializer().DeserializeObject(json));
                info.Title = J.S(d, "title");
                info.Author = J.S(d, "author_name");
            }
            catch { }
            return info;
        }

        /// <summary>YouTube 側が「配信中」になるまで待つ。予約枠しか見つからなければそれを使う。</summary>
        public static async Task<LiveInfo> WaitForLiveAsync(string channel, int waitSec)
        {
            LiveInfo found = null;
            var end = DateTime.UtcNow.AddSeconds(Math.Max(0, waitSec));
            while (true)
            {
                try
                {
                    var info = await LookupAsync(channel);
                    if (info != null) { found = info; if (info.IsLive) return info; }
                }
                catch (ArgumentException) { throw; }
                catch { }
                if (DateTime.UtcNow >= end) return found;
                await Task.Delay(15000);
            }
        }
    }

    /// <summary>告知文を作って X の投稿画面を開く(ポストはユーザーが押す)。</summary>
    internal static class XIntent
    {
        public static string Fill(string template, LiveInfo info, string fallbackUrl)
        {
            var now = DateTime.Now;
            var values = new Dictionary<string, string>
            {
                ["{title}"] = info?.Title ?? "",
                ["{url}"] = info != null ? info.Url : fallbackUrl,
                ["{channel}"] = info?.Author ?? "",
                ["{date}"] = now.ToString("M/d"),
                ["{time}"] = now.ToString("H:mm"),
            };
            var lines = new List<string>();
            foreach (var line in (template ?? AppSettings.DefaultTemplate).Replace("\r\n", "\n").Split('\n'))
            {
                var filled = line;
                foreach (var kv in values) filled = filled.Replace(kv.Key, kv.Value);
                // タイトルなどが取れず空になった行は消す(元から空の行は残す)
                if (filled.Trim().Length == 0 && line.Trim().Length > 0) continue;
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
