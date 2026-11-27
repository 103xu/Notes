using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace DesktopNotes
{
    internal sealed class NoteSession : IDisposable
    {
        private readonly Notebook book;
        private readonly string config;
        private readonly WindowSettings settings;
        private readonly Dictionary<int, Widget> views = new Dictionary<int, Widget>();
        private readonly Forms.NotifyIcon tray;
        private readonly Forms.ToolStripMenuItem showNote = new Forms.ToolStripMenuItem("显示便笺");
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private readonly DispatcherTimer debounce = new DispatcherTimer();
        private Widget editOrigin;
        private bool dirty;
        private string lastError;

        public NoteSession(string folder)
        {
            book = new Notebook(folder);
            book.Open(DateTime.Today);
            config = Path.Combine(folder, "settings.json");
            settings = WindowSettings.Load(config);
            tray = new Forms.NotifyIcon { Text = "每日待办", Icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location) };
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("显示全部便笺", null, delegate { Restore(); });
            menu.Items.Add(showNote);
            menu.Items.Add("全部收起到托盘", null, delegate { SetVisibility(views.Values, false); });
            menu.Items.Add("查看历史文件", null, delegate { History(null); });
            menu.Items.Add("退出", null, delegate { Quit(); });
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object s, Forms.MouseEventArgs e) { if (e.Button == Forms.MouseButtons.Left) Restore(); };
            tray.Visible = true;
            debounce.Interval = TimeSpan.FromMilliseconds(320);
            debounce.Tick += delegate { Flush(); };
            ShowPage();
            timer.Interval = TimeSpan.FromSeconds(1);
            timer.Tick += delegate { Tick(); };
            timer.Start();
        }

        private static string Key(int id) { return id.ToString(CultureInfo.InvariantCulture); }

        private void ShowPage()
        {
            foreach (int id in views.Keys.Except(book.Notes.Select(n => n.Id)).ToArray())
            {
                views[id].Dispose();
                views.Remove(id);
            }
            foreach (Note note in book.Notes)
            {
                Widget view;
                if (views.TryGetValue(note.Id, out view)) view.ShowPage(note, book.Day);
                else
                {
                    Preferences pref = settings;
                    if (note.Id != 1 && (!settings.AdditionalNotes.TryGetValue(Key(note.Id), out pref) || pref == null))
                    {
                        pref = AdjacentTo(views[1]);
                        settings.AdditionalNotes[Key(note.Id)] = pref;
                    }
                    AddView(note, pref);
                }
            }
            UpdateTrayNotes();
            SaveSettings(null);
        }

        private void AddView(Note note, Preferences pref)
        {
            var view = new Widget(this, note, book.Day, pref);
            views.Add(note.Id, view);
            if (!view.Attach()) Warn("正在等待 Windows 桌面就绪。", view);
        }

        private void Tick()
        {
            try
            {
                foreach (var view in views.Values) view.Attach();
                if (book.Day != DateTime.Today && Flush())
                {
                    book.Open(DateTime.Today);
                    ShowPage();
                }
            }
            catch (Exception ex) { Warn(ex.Message, null); }
        }

        private Preferences AdjacentTo(Widget source)
        {
            return source.AdjacentPreferences(views.Values.Select(view => view.Preferences));
        }

        public void NewNote(Widget source)
        {
            int lastId = book.Notes.Max(n => n.Id);
            foreach (string key in settings.AdditionalNotes.Keys)
            {
                int id;
                if (Int32.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out id)) lastId = Math.Max(lastId, id);
            }
            if (lastId == Int32.MaxValue)
            {
                Warn("便笺编号已用完。", source);
                return;
            }
            var note = new Note(lastId + 1, Note.NewName);
            var pref = AdjacentTo(source);
            book.Notes.Add(note);
            if (!SaveBook(source))
            {
                book.Notes.Remove(note);
                return;
            }
            settings.AdditionalNotes[Key(note.Id)] = pref;
            AddView(note, pref);
            UpdateTrayNotes();
            SaveSettings(views[note.Id]);
        }

        public bool Rename(Widget view, string name)
        {
            name = name.Trim();
            if (name.Length == 0 || name.IndexOfAny(new[] { '\r', '\n' }) >= 0)
            {
                Warn("请输入单行便笺名称。", view);
                return false;
            }
            Note note = view.Note;
            if (name == note.Name) return true;
            string previous = note.Name;
            note.Name = name;
            if (!SaveBook(view))
            {
                note.Name = previous;
                return false;
            }
            UpdateTrayNotes();
            return true;
        }

        private void UpdateTrayNotes()
        {
            var items = showNote.DropDownItems.Cast<Forms.ToolStripItem>().ToArray();
            showNote.DropDownItems.Clear();
            foreach (var item in items) item.Dispose();
            var names = book.Notes.ToLookup(note => note.Name, StringComparer.Ordinal);
            foreach (Note note in book.Notes)
            {
                Widget view = views[note.Id];
                string label = note.Name.Replace("&", "&&");
                if (names[note.Name].Count() > 1) label += "（" + Key(note.Id) + "）";
                showNote.DropDownItems.Add(label, null, delegate { SetVisibility(new[] { view }, true); });
            }
        }

        public void Changed(Widget view)
        {
            dirty = true;
            editOrigin = view;
            debounce.Stop();
            debounce.Start();
        }

        private bool SaveBook(Widget source)
        {
            try
            {
                book.Save();
                dirty = false;
                editOrigin = null;
                lastError = null;
                debounce.Stop();
                return true;
            }
            catch (Exception ex) { Warn(ex.Message, source); return false; }
        }

        private bool Flush()
        {
            debounce.Stop();
            return !dirty || SaveBook(editOrigin);
        }

        public void Warn(string message, Widget view)
        {
            view = view ?? views.Values.FirstOrDefault(item => !item.Preferences.Hidden);
            if (view != null) view.SetStatus(message);
            if (message == lastError) return;
            lastError = message;
            tray.ShowBalloonTip(7000, "每日待办", message, Forms.ToolTipIcon.Warning);
        }

        public void SaveSettings(Widget view)
        {
            try { settings.Save(config); } catch (Exception ex) { Warn(ex.Message, view); }
        }

        public void History(Widget view)
        {
            try { Process.Start(new ProcessStartInfo(book.Folder) { UseShellExecute = true }); }
            catch (Exception ex) { Warn(ex.Message, view); }
        }

        private void SetVisibility(IEnumerable<Widget> target, bool visible)
        {
            if (!visible && !Flush()) return;
            foreach (var view in target) view.Show(visible);
            SaveSettings(null);
        }

        public void Hide(Widget view) { SetVisibility(new[] { view }, false); }
        public void Restore() { SetVisibility(views.Values, true); }

        public void Quit()
        {
            if (!Flush() && MessageBox.Show("保存未完成。仍要退出吗？\n" + lastError, "每日待办",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            Application.Current.Shutdown();
        }

        public void Dispose()
        {
            timer.Stop();
            Flush();
            SaveSettings(null);
            foreach (var view in views.Values) view.Dispose();
            tray.Visible = false;
            tray.ContextMenuStrip.Dispose();
            tray.Dispose();
        }
    }
}
