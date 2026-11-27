using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using DesktopNotes;
using Forms = System.Windows.Forms;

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

    private static void Click(ContextMenu menu, string title)
    {
        menu.Items.OfType<MenuItem>().Single(m => (string)m.Header == title)
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    private static void TestGroupedStorage(string directory, DateTime day)
    {
        var book = new Notebook(directory);
        var date = day.AddDays(1);
        string file = Path.Combine(directory, Notebook.DateLabel(date) + ".md");
        book.Open(date);
        Expect(book.Notes.Single().Name == Note.MainName && !File.ReadAllText(file).Contains("## "),
            "Legacy tasks should stay in the main note without a heading.");
        book.Notes[0].Name = "个人安排";
        book.Save();
        book.Open(date);
        Expect(book.Notes.Single().Name == "个人安排", "Renaming the only note must persist.");

        const string name = "项目 [A] \\ *计划* & 复盘";
        const string multiline = "跟进\n## 仍在同一条待办 <!-- note:4 -->";
        var extra = new Note(2, name);
        extra.Entries.Add(new Entry { Text = multiline, Created = date });
        extra.Entries.Add(new Entry { Text = "已处理", Created = date, Done = true });
        book.Notes.Add(extra);
        book.Notes.Add(new Note(3, Note.NewName));
        book.Notes.Add(new Note(4, Note.NewName));
        book.Save();
        string saved = File.ReadAllText(file);
        book.Open(date);
        Expect(book.Notes.Select(n => n.Id).SequenceEqual(new[] { 1, 2, 3, 4 }) && book.Notes[1].Name == name &&
            book.Notes[1].Entries[0].Text == multiline && book.Notes[1].Entries[1].Done &&
            book.Notes.Skip(2).All(n => n.Name == Note.NewName && n.Entries.Count == 0),
            "Note identity, punctuation, multiline task, or empty section lost.");

        book.Open(day.AddDays(4));
        Expect(book.Notes[0].Name == "个人安排" && book.Notes[1].Name == name &&
            book.Notes[1].Entries.Single().Text == multiline && book.Notes[1].Entries[0].Created == date &&
            book.Notes.Count == 4 && File.ReadAllText(file) == saved,
            "Rollover should preserve grouping and leave the historical document intact.");

        string settingsFile = Path.Combine(directory, "settings.json");
        File.WriteAllText(settingsFile, "{\"X\":41,\"Y\":58,\"FontSize\":18,\"Cool\":true}");
        var settings = WindowSettings.Load(settingsFile);
        Expect(settings.X == 41 && settings.Y == 58 && settings.FontSize == 18 && settings.Cool &&
            !settings.Hidden && settings.AdditionalNotes.Count == 0, "Old flat window settings failed to load.");
        settings.AdditionalNotes.Add("2", new Preferences { X = 415, Y = 76, Width = 360, Height = 460, Hidden = true });
        settings.Save(settingsFile);
        settings = WindowSettings.Load(settingsFile);
        Expect(settings.X == 41 && settings.AdditionalNotes["2"].X == 415 && settings.AdditionalNotes["2"].Hidden,
            "Separate note layout or hidden state failed to round trip.");
        File.Delete(settingsFile);
        Console.WriteLine("PASS note IDs, names, separate sections, empty notes, grouped rollover and window settings");
    }

    private static void TestNotes(NoteSession session, Border main, HwndSource mainSource, TextBox originalEdit,
        string directory, string path)
    {
        int markdownCount = Directory.GetFiles(directory, "*.md").Length;
        Click(main.ContextMenu, "新开便笺");
        Pump(250);
        var source = PresentationSource.CurrentSources.OfType<HwndSource>().Single(s => s.RootVisual is Border && s != mainSource);
        var paper = (Border)source.RootVisual;
        var title = (TextBlock)paper.FindName("NoteTitle");
        var rows = (StackPanel)paper.FindName("Rows");
        Expect(IsWindowVisible(source.Handle) && IsWindowVisible(mainSource.Handle) &&
            GetParent(source.Handle) == GetParent(mainSource.Handle) && title.Text == Note.NewName && rows.Children.Count == 0 &&
            File.ReadAllText(path).Contains("## 新便笺 <!-- note:2 -->"), "Creating an empty desktop note failed.");

        Click(originalEdit.ContextMenu, "新开便笺");
        Pump(250);
        var other = PresentationSource.CurrentSources.OfType<HwndSource>()
            .Single(s => s.RootVisual is Border && s != mainSource && s != source);
        var trayNotes = (Forms.ToolStripMenuItem)typeof(NoteSession).GetField("showNote", BindingFlags.Instance | BindingFlags.NonPublic)
            .GetValue(session);
        Expect(trayNotes.DropDownItems.Cast<Forms.ToolStripItem>().Count(item => item.Text.StartsWith(Note.NewName)) == 2 &&
            trayNotes.DropDownItems.Cast<Forms.ToolStripItem>().Select(item => item.Text).Distinct().Count() == 3,
            "The tray must distinguish notes with the same default name.");

        Click(paper.ContextMenu, "重命名便笺");
        Pump(150);
        var name = (TextBox)paper.FindName("NoteTitleEdit");
        Expect(name.Visibility == Visibility.Visible && name.Text == Note.NewName, "Rename editor failed to open.");
        name.Text = "工作安排";
        name.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Enter) {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        });
        Expect(title.Text == "工作安排" && name.Visibility == Visibility.Collapsed &&
            trayNotes.DropDownItems.Cast<Forms.ToolStripItem>().Any(item => item.Text == "工作安排"), "Rename did not update the view and tray.");

        ((Button)paper.FindName("Add")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var row = (Grid)rows.Children[0];
        ((TextBox)((StackPanel)row.Children[1]).Children[0]).Text = "第二张便笺专属";
        originalEdit.Text = "第一张便笺专属";
        Pump(600);
        var book = new Notebook(directory);
        book.Open(DateTime.Today);
        Expect(book.Notes.Count == 3 && book.Notes[1].Name == "工作安排" &&
            book.Notes[0].Entries.Any(e => e.Text == "第一张便笺专属") &&
            book.Notes[1].Entries.Single().Text == "第二张便笺专属" && book.Notes[2].Entries.Count == 0 &&
            Directory.GetFiles(directory, "*.md").Length == markdownCount, "Independent edits should share one Markdown file.");

        Click(paper.ContextMenu, "收起到托盘");
        Click(((Border)other.RootVisual).ContextMenu, "收起到托盘");
        Expect(!IsWindowVisible(source.Handle) && !IsWindowVisible(other.Handle) && IsWindowVisible(mainSource.Handle),
            "Hiding a note must leave the main note visible.");
        trayNotes.DropDownItems.Cast<Forms.ToolStripItem>().Single(item => item.Text == "工作安排").PerformClick();
        Expect(IsWindowVisible(source.Handle) && !IsWindowVisible(other.Handle), "The tray did not restore just the selected note.");
        Console.WriteLine("PASS new notes from both menus, rename, separate autosave, individual tray restore");
    }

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
                book.Notes.Single().Entries.Add(new Entry { Created = book.Day, Text = title, Done = title == "已完成" });
            book.Save();
            book.Open(day.AddDays(-4));
            Expect(book.Notes.Single().Entries.Count == 2, "Distinct tasks with the same title should survive rollover.");
            book.Notes.Single().Entries[1].Text = "乙"; book.Save();
            book.Open(day); book.Open(day);
            var entries = book.Notes.Single().Entries;
            Expect(entries.Count == 2 && entries[0].Text == "甲\n  下一行" && entries[1].Text == "乙"
                && entries[0].Created == day.AddDays(-8), "Rollover order, newline or origin lost.");
            string path = Path.Combine(directory, Notebook.DateLabel(day) + ".md");
            string snapshot = File.ReadAllText(path);
            File.AppendAllText(path, "- [ ] 外部编辑\n");
            entries[0].Text = "窗口内编辑";
            try { book.Save(); throw new Exception("Expected edit conflict."); } catch (IOException) { }
            Expect(File.ReadAllText(path).Contains("外部编辑") && Directory.GetFiles(directory, "未保存*.md").Length == 1, "Conflict recovery failed.");
            File.WriteAllText(path, snapshot);
            Console.WriteLine("PASS Markdown round trip, skipped days, repeat open, completion filtering, creation dates, conflict recovery");
            TestGroupedStorage(directory, day);
            if (args.Contains("--storage-only")) return 0;
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            using (var session = new NoteSession(directory))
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
                session.Restore();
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
                TestNotes(session, paper, source, edit, directory, path);
            }
            using (var session = new NoteSession(directory))
            {
                Pump(400);
                var sources = PresentationSource.CurrentSources.OfType<HwndSource>().Where(s => s.RootVisual is Border).ToArray();
                Expect(sources.Length == 3 && sources.Count(s => IsWindowVisible(s.Handle)) == 2 &&
                    sources.Any(s => ((TextBlock)((Border)s.RootVisual).FindName("NoteTitle")).Text == "工作安排"),
                    "Restart did not preserve notes, names and hidden state.");
                session.Restore();
                Expect(sources.All(s => IsWindowVisible(s.Handle)), "Restoring all notes failed.");
                Console.WriteLine("PASS restarting with multiple notes and restoring all");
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
