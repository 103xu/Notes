using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using DesktopNotes;

internal static class Smoke
{
    private static void Expect(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
        timer.Start(); Dispatcher.PushFrame(frame);
    }
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern bool PostMessage(IntPtr window, uint msg, IntPtr key, IntPtr flags);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int size);

    [STAThread]
    public static int Main(string[] args)
    {
        string directory = Path.Combine(Path.GetTempPath(), "DailyNotes-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var day = DateTime.Today;
            string documents = Path.Combine(directory, "Redirected Documents");
            string legacy = Path.Combine(directory, "文件", "每日代办");
            Expect(Program.ResolveFolder(documents, directory) == Path.Combine(documents, "每日代办"),
                "New installations should follow the user's Documents location.");
            Directory.CreateDirectory(legacy);
            try
            {
                File.WriteAllText(Path.Combine(legacy, "settings.json"), "{}");
                Expect(Program.ResolveFolder(documents, directory) == legacy, "An upgrade must reopen the old notebook.");
            }
            finally
            {
                File.Delete(Path.Combine(legacy, "settings.json"));
                Directory.Delete(legacy);
                Directory.Delete(Path.GetDirectoryName(legacy));
            }
            var book = new Notebook(directory);
            book.Open(day.AddDays(-8));
            foreach (string title in new[] { "甲\n  下一行", "已完成", "甲\n  下一行" })
                book.Entries.Add(new Entry { Created = book.Day, Text = title, Done = title == "已完成" });
            book.Save();
            book.Open(day.AddDays(-4));
            Expect(book.Entries.Count == 2, "Distinct tasks with the same title should survive rollover.");
            book.Entries[1].Text = "乙"; book.Save();
            book.Open(day); book.Open(day);
            Expect(book.Entries.Count == 2 && book.Entries[0].Text == "甲\n  下一行" && book.Entries[1].Text == "乙"
                && book.Entries[0].Created == day.AddDays(-8), "Rollover order, newline or origin lost.");
            string path = Path.Combine(directory, Notebook.DateLabel(day) + ".md");
            string snapshot = File.ReadAllText(path);
            File.AppendAllText(path, "- [ ] 外部编辑\n");
            book.Entries[0].Text = "窗口内编辑";
            try { book.Save(); throw new Exception("Expected edit conflict."); } catch (IOException) { }
            Expect(File.ReadAllText(path).Contains("外部编辑") && Directory.GetFiles(directory, "未保存*.md").Length == 1, "Conflict recovery failed.");
            File.WriteAllText(path, snapshot);
            Console.WriteLine("PASS Markdown round trip, skipped days, repeat open, completion filtering, creation dates, conflict recovery");
            if (args.Contains("--storage-only")) return 0;
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            using (var widget = new Widget(directory))
            {
                Pump(350);
                var source = PresentationSource.CurrentSources.OfType<HwndSource>().Single(s => s.RootVisual is Border);
                var shellClass = new System.Text.StringBuilder(80);
                GetClassName(GetParent(source.Handle), shellClass, 80);
                Expect(shellClass.ToString() == "SHELLDLL_DefView" && IsWindowVisible(source.Handle), "Desktop attachment failed.");
                var paper = (Border)source.RootVisual;
                Expect(paper.ActualWidth >= 260 && paper.ActualHeight >= 210, "Layout has no usable size.");
                var add = (Button)paper.FindName("Add");
                add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var rows = (StackPanel)paper.FindName("Rows");
                var row = (Grid)rows.Children[2];
                var edit = (TextBox)((StackPanel)row.Children[1]).Children[0];
                edit.Text = "桌面编辑 smoke test";
                var check = (CheckBox)row.Children[0]; check.IsChecked = true;
                check.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                Pump(600);
                Expect(File.ReadAllText(path).Contains("- [x] 桌面编辑 smoke test"), "Autosave failed.");
                var hide = paper.ContextMenu.Items.OfType<MenuItem>().Single(m => (string)m.Header == "收起到托盘");
                hide.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Expect(!IsWindowVisible(source.Handle), "Hide failed.");
                widget.Restore();
                Expect(IsWindowVisible(source.Handle), "Restore failed.");
                Console.WriteLine("PASS desktop parent, layout, edit, check, autosave, hide and restore");
                if (args.Contains("--show-desktop"))
                {
                    var shellType = Type.GetTypeFromProgID("Shell.Application");
                    object shell = Activator.CreateInstance(shellType);
                    var cover = new Window { Title = "每日待办 · 遮挡测试", Width = 360, Height = 460, WindowStartupLocation = WindowStartupLocation.Manual };
                    var before = paper.PointToScreen(new Point(0, 0));
                    var pos = source.CompositionTarget.TransformFromDevice.Transform(before);
                    cover.Left = pos.X; cover.Top = pos.Y;
                    cover.Show(); cover.Activate(); Pump(220);
                    Action toggleDesktop = delegate { shellType.InvokeMember("ToggleDesktop", System.Reflection.BindingFlags.InvokeMethod, null, shell, null); Pump(850); };
                    try
                    {
                        toggleDesktop();
                        var p = add.PointToScreen(new Point(8, 8));
                        var hit = WindowFromPoint(new System.Drawing.Point((int)p.X, (int)p.Y));
                        Expect(hit == source.Handle, "Show Desktop did not expose interactive widget at " + p + ", hit " + hit + ", expected " + source.Handle);
                        edit.Focus();
                        PostMessage(source.Handle, 0x102, (IntPtr)'!', IntPtr.Zero);
                        Pump(500);
                        Expect(edit.Text.Contains("!"), "Native character input failed.");
                        Console.WriteLine("PASS Show Desktop hit test and native text input");
                    }
                    finally { toggleDesktop(); cover.Close(); Marshal.FinalReleaseComObject(shell); }
                }
            }
            app.Shutdown();
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally
        {
            foreach (string file in Directory.GetFiles(directory)) File.Delete(file);
            Directory.Delete(directory);
        }
    }
}
