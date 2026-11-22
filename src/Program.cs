using System;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace LiveAnnouncer
{
    internal static class Program
    {
        // 引数: --startup(Windows 起動時。通知を出さずに待機) / --updated(更新直後の再起動)
        [STAThread]
        private static void Main(string[] args)
        {
            bool Has(string flag) => args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));
            bool updated = Has("--updated");
            var id = "LiveAnnouncer_" + (WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName);

            using (var mutex = new Mutex(false, @"Local\" + id))
            {
                bool owned;
                try { owned = mutex.WaitOne(updated ? 15000 : 0); } // 更新直後は旧版の終了を待つ
                catch (AbandonedMutexException) { owned = true; }

                if (!owned)
                {
                    // すでに常駐している → そちらの設定画面を開いてもらう
                    try { using (var ev = EventWaitHandle.OpenExisting(@"Local\" + id + "_show")) ev.Set(); } catch { }
                    return;
                }

                using (var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + id + "_show"))
                {
                    _ = Updater.CleanupOldAsync(Application.ExecutablePath);
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.Run(new TrayApp(showEvent, updated, Has("--startup")));
                }
            }
        }
    }
}
