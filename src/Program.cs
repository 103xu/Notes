using System;
using System.IO;
using System.Threading;
using System.Windows;

namespace DesktopNotes
{
    internal static class Program
    {
        internal static string ResolveFolder(string documents, string profile)
        {
            const string folderName = "每日代办";
            // The first desktop build used a literal 文件 folder under the user's profile.
            if (!String.IsNullOrEmpty(profile))
            {
                string legacy = Path.Combine(profile, "文件", folderName);
                if (File.Exists(Path.Combine(legacy, "settings.json"))) return legacy;
            }
            if (String.IsNullOrEmpty(documents))
                throw new DirectoryNotFoundException("Windows 未能定位当前用户的文档文件夹。");
            return Path.Combine(documents, folderName);
        }
        [STAThread]
        private static void Main()
        {
            bool created;
            using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DesktopDailyNotes.Restore", out created))
            {
                if (!created) { signal.Set(); return; }
                try
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments,
                        Environment.SpecialFolderOption.DoNotVerify);
                    string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    using (var session = new NoteSession(ResolveFolder(documents, profile)))
                    {
                        var listener = ThreadPool.RegisterWaitForSingleObject(signal, delegate {
                            app.Dispatcher.BeginInvoke(new Action(session.Restore));
                        }, null, Timeout.Infinite, false);
                        try { app.Run(); }
                        finally { listener.Unregister(null); }
                    }
                }
                catch (Exception ex) { MessageBox.Show(ex.GetBaseException().Message, "每日待办", MessageBoxButton.OK, MessageBoxImage.Error); }
            }
        }
    }
}
