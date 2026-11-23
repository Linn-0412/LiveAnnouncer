using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace LiveAnnouncer
{
    /// <summary>設定(%APPDATA%\LiveAnnouncer\settings.json)。配布物には含まれない。</summary>
    [DataContract]
    public class AppSettings
    {
        [DataMember] public bool Enabled;
        /// <summary>YouTube チャンネル(@ハンドル / URL / チャンネル ID)。</summary>
        [DataMember] public string Channel;
        [DataMember] public string Template;
        /// <summary>配信開始後、YouTube 側が「配信中」になるのを待つ最大秒数。</summary>
        [DataMember] public int WaitForYouTubeSec;
        [DataMember] public string ObsHost;
        /// <summary>0 なら OBS の設定ファイルのポート。</summary>
        [DataMember] public int ObsPort;
        /// <summary>DPAPI で暗号化したパスワード。空なら OBS の設定ファイルから読む。</summary>
        [DataMember] public string ObsProtectedPassword;

        /// <summary>告知する配信先: auto(OBS の配信先で判断) / youtube / twitch / both。</summary>
        [DataMember] public string Platform;
        [DataMember] public string TwitchLogin;
        [DataMember] public string TwitchDisplayName;
        [DataMember] public string TwitchAccessProtected;
        [DataMember] public string TwitchRefreshProtected;
        [DataMember] public long TwitchExpiresTicks;

        public const string DefaultTemplate = "🔴 配信はじめました！\n{title}\n{url}";

        public AppSettings() { SetDefaults(); }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext _) { SetDefaults(); }

        private void SetDefaults()
        {
            Enabled = true;
            Channel = "";
            Template = DefaultTemplate;
            WaitForYouTubeSec = 180;
            ObsHost = "localhost";
            ObsPort = 0;
            ObsProtectedPassword = "";
            Platform = "auto";
            ClearTwitch();
        }

        // ------------------------------------------------------------ Twitch

        public bool YouTubeConfigured => YouTubeLive.ChannelUrl(Channel) != null;
        public bool TwitchLoggedIn => !string.IsNullOrEmpty(TwitchLogin) && !string.IsNullOrEmpty(TwitchRefreshProtected);
        public string TwitchUrl => TwitchLoggedIn ? "https://www.twitch.tv/" + TwitchLogin : "";

        public string TwitchAccessToken { get => Unprotect(TwitchAccessProtected); set => TwitchAccessProtected = Protect(value); }
        public string TwitchRefreshToken { get => Unprotect(TwitchRefreshProtected); set => TwitchRefreshProtected = Protect(value); }
        public DateTime TwitchExpiresUtc
        {
            get => new DateTime(Math.Max(0, TwitchExpiresTicks), DateTimeKind.Utc);
            set => TwitchExpiresTicks = value.ToUniversalTime().Ticks;
        }

        public void ClearTwitch()
        {
            TwitchLogin = "";
            TwitchDisplayName = "";
            TwitchAccessProtected = "";
            TwitchRefreshProtected = "";
            TwitchExpiresTicks = 0;
        }

        // トークンやパスワードは Windows のユーザーに紐づけて暗号化して保存する
        private static string Protect(string plain) => string.IsNullOrEmpty(plain) ? ""
            : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser));

        private static string Unprotect(string data)
        {
            if (string.IsNullOrEmpty(data)) return "";
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(data), null, DataProtectionScope.CurrentUser)); }
            catch { return ""; }
        }

        public bool IsLocal =>
            string.IsNullOrWhiteSpace(ObsHost) || ObsHost.Trim() == "localhost" || ObsHost.Trim() == "127.0.0.1";

        public string ObsPassword
        {
            get
            {
                if (string.IsNullOrEmpty(ObsProtectedPassword)) return "";
                try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(ObsProtectedPassword), null, DataProtectionScope.CurrentUser)); }
                catch { return ""; }
            }
            set
            {
                ObsProtectedPassword = string.IsNullOrEmpty(value) ? ""
                    : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
            }
        }

        public static string FolderPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiveAnnouncer");

        private static string FilePath => Path.Combine(FolderPath, "settings.json");

        public static bool Exists => File.Exists(FilePath);

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var bytes = Encoding.UTF8.GetBytes(File.ReadAllText(FilePath, Encoding.UTF8));
                    using (var ms = new MemoryStream(bytes))
                        return (AppSettings)new DataContractJsonSerializer(typeof(AppSettings)).ReadObject(ms);
                }
            }
            catch { }
            return new AppSettings();
        }

        public void Save()
        {
            Directory.CreateDirectory(FolderPath);
            using (var fs = File.Create(FilePath))
            using (var w = JsonReaderWriterFactory.CreateJsonWriter(fs, new UTF8Encoding(false), false, true))
                new DataContractJsonSerializer(typeof(AppSettings)).WriteObject(w, this);
        }
    }

    /// <summary>Windows 起動時に自動で開始する設定(HKCU\...\Run)。</summary>
    internal static class Startup
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Name = "LiveAnnouncer";

        private static string Command(string exe) => $"\"{exe}\" --startup";

        public static bool IsEnabled
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k?.GetValue(Name) is string v && v.Length > 0;
            }
        }

        public static void Set(bool enabled, string exe)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enabled) k.SetValue(Name, Command(exe));
                else if (k.GetValue(Name) != null) k.DeleteValue(Name);
            }
        }

        /// <summary>登録済みで exe の場所が変わっていたら直す。</summary>
        public static void RefreshIfMoved(string exe)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                    if (k?.GetValue(Name) is string v && v != Command(exe)) k.SetValue(Name, Command(exe));
            }
            catch { }
        }
    }
}
