using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DesktopNotes
{
    internal sealed class Widget : IDisposable
    {
        private readonly NoteSession session;
        private readonly Preferences pref;
        private readonly Border paper;
        private readonly StackPanel rows;
        private readonly TextBlock count;
        private readonly TextBlock title;
        private readonly TextBox titleEdit;
        private readonly DesktopSurface desktop;
        private readonly CultureInfo chinese = CultureInfo.GetCultureInfo("zh-CN");
        private DateTime day;
        public Note Note { get; private set; }
        public Preferences Preferences { get { return pref; } }

        public Widget(NoteSession session, Note note, DateTime day, Preferences pref)
        {
            this.session = session;
            this.pref = pref;
            pref.FontSize = Math.Max(12, Math.Min(24, pref.FontSize));
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Page.xaml"))
                paper = (Border)XamlReader.Load(stream);
            paper.SetValue(TextElementFont, new FontFamily(new Uri(AppDomain.CurrentDomain.BaseDirectory),
                "./assets/#Ubuntu, Ubuntu Sans, Ubuntu, Noto Sans CJK SC, Noto Sans SC, Microsoft YaHei UI"));
            rows = (StackPanel)paper.FindName("Rows");
            count = (TextBlock)paper.FindName("Count");
            title = (TextBlock)paper.FindName("NoteTitle");
            titleEdit = (TextBox)paper.FindName("NoteTitleEdit");
            titleEdit.PreviewKeyDown += RenameKeyDown;
            ((Button)paper.FindName("Add")).Click += delegate { Add(Note.Entries.Count); };
            paper.ContextMenu = new ContextMenu();
            Menu();
            paper.ContextMenuOpening += delegate { Menu(); };
            ShowPage(note, day);
            desktop = new DesktopSurface(paper, pref, delegate { session.SaveSettings(this); });
        }

        private static readonly DependencyProperty TextElementFont = System.Windows.Documents.TextElement.FontFamilyProperty;
        public void ShowPage(Note note, DateTime date)
        {
            EndRename();
            Note = note;
            day = date;
            Render();
        }

        private void UpdateTitle() { title.Text = Note.Name; title.ToolTip = Note.Name; }

        private void Render()
        {
            paper.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Max(100, Math.Min(255, pref.Alpha)),
                pref.Cool ? (byte)232 : (byte)250, pref.Cool ? (byte)241 : (byte)248, pref.Cool ? (byte)240 : (byte)241));
            UpdateTitle();
            ((TextBlock)paper.FindName("DateText")).Text = day.ToString("yyyy / MM / dd", CultureInfo.InvariantCulture);
            ((TextBlock)paper.FindName("Weekday")).Text = day.ToString("dddd", chinese);
            rows.Children.Clear();
            foreach (var entry in Note.Entries) rows.Children.Add(Row(entry));
            UpdateCount();
        }
        private void UpdateCount()
        {
            var filled = Note.Entries.Where(t => !String.IsNullOrWhiteSpace(t.Text)).ToList();
            count.Text = "已完成  " + filled.Count(t => t.Done) + " / " + filled.Count;
        }
        private void Changed()
        {
            session.Changed(this);
            UpdateCount();
        }

        private void BeginRename()
        {
            paper.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate {
                if (pref.Hidden || PresentationSource.FromVisual(paper) == null) return;
                titleEdit.Text = Note.Name;
                titleEdit.Visibility = Visibility.Visible;
                title.Visibility = Visibility.Hidden;
                desktop.Focus();
                titleEdit.Focus();
                titleEdit.SelectAll();
            }));
        }

        private void RenameKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                EndRename();
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (session.Rename(this, titleEdit.Text))
                {
                    UpdateTitle();
                    UpdateCount();
                    EndRename();
                }
            }
        }

        private void EndRename()
        {
            titleEdit.Visibility = Visibility.Collapsed;
            title.Visibility = Visibility.Visible;
        }
        private Grid Row(Entry entry)
        {
            var grid = new Grid { Margin = new Thickness(0, 1, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var check = new CheckBox { IsChecked = entry.Done, VerticalAlignment = VerticalAlignment.Top };
            AutomationProperties.SetName(check, "标记完成");
            grid.Children.Add(check);
            var stack = new StackPanel(); Grid.SetColumn(stack, 1); grid.Children.Add(stack);
            var edit = new TextBox
            {
                Text = entry.Text, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
                FontSize = pref.FontSize, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Padding = new Thickness(0, 3, 1, 2), MinHeight = 30, VerticalContentAlignment = VerticalAlignment.Center,
                ContextMenu = new ContextMenu()
            };
            AutomationProperties.SetName(edit, "待办内容");
            stack.Children.Add(edit);
            if (entry.Created < day) stack.Children.Add(new TextBlock { Text = entry.Created.ToString("M 月 d 日", chinese) + " 创建",
                FontSize = 11, Foreground = Brushes.DimGray });
            Action style = delegate {
                edit.TextDecorations = entry.Done ? TextDecorations.Strikethrough : null;
                edit.Foreground = entry.Done ? Brushes.DimGray : new SolidColorBrush(Color.FromRgb(37, 47, 41));
            };
            style();
            check.Click += delegate { entry.Done = check.IsChecked == true; style(); Changed(); };
            edit.TextChanged += delegate { entry.Text = edit.Text; Changed(); };
            edit.PreviewKeyDown += delegate(object s, KeyEventArgs e) {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
                { e.Handled = true; Add(Note.Entries.IndexOf(entry) + 1); }
                else if (e.Key == Key.Back && edit.Text.Length == 0 && Note.Entries.Count > 0)
                { e.Handled = true; Remove(entry); }
            };
            foreach (var cmd in new[] { ApplicationCommands.Cut, ApplicationCommands.Copy, ApplicationCommands.Paste })
                edit.ContextMenu.Items.Add(new MenuItem { Header = cmd == ApplicationCommands.Cut ? "剪切" : cmd == ApplicationCommands.Copy ? "复制" : "粘贴", Command = cmd, CommandTarget = edit });
            Item(edit.ContextMenu, "删除此条", delegate { Remove(entry); });
            edit.ContextMenu.Items.Add(new Separator());
            NoteMenuItems(edit.ContextMenu);
            return grid;
        }
        private void Remove(Entry entry)
        {
            int i = Note.Entries.IndexOf(entry);
            if (i < 0) return;
            Note.Entries.RemoveAt(i); rows.Children.RemoveAt(i); Changed();
            if (rows.Children.Count > 0) FocusRow(Math.Min(i, rows.Children.Count - 1));
            else ((Button)paper.FindName("Add")).Focus();
        }
        private void Add(int i)
        {
            var entry = new Entry { Created = day };
            Note.Entries.Insert(i, entry); rows.Children.Insert(i, Row(entry)); FocusRow(i);
        }
        private void FocusRow(int i)
        {
            var grid = (Grid)rows.Children[i];
            var edit = (TextBox)((StackPanel)grid.Children[1]).Children[0];
            edit.Focus(); edit.BringIntoView();
        }
        private static void Item(ItemsControl menu, string title, Action run)
        {
            var item = new MenuItem { Header = title };
            item.Click += delegate { run(); };
            menu.Items.Add(item);
        }
        private void Option(ItemsControl menu, string title, bool selected, Action change)
        {
            var item = new MenuItem { Header = title, IsChecked = selected };
            item.Click += delegate { change(); Render(); session.SaveSettings(this); };
            menu.Items.Add(item);
        }
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private static bool? ReadStartupSetting()
        {
            try { return Registry.GetValue(@"HKEY_CURRENT_USER\" + RunKey, "DesktopDailyNotes", null) != null; }
            catch (SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private void NoteMenuItems(ItemsControl menu)
        {
            Item(menu, "新开便笺", delegate { session.NewNote(this); });
            Item(menu, "重命名便笺", BeginRename);
        }

        private void Menu()
        {
            var menu = paper.ContextMenu;
            menu.Items.Clear();
            Item(menu, "添加待办", delegate { Add(Note.Entries.Count); });
            NoteMenuItems(menu);
            Item(menu, "查看历史文件", delegate { session.History(this); });
            menu.Items.Add(new Separator());
            var size = new MenuItem { Header = "字号" }; menu.Items.Add(size);
            foreach (int n in new[] { 14, 16, 18, 20 }) Option(size, n.ToString(), n == pref.FontSize, delegate { pref.FontSize = n; });
            var shade = new MenuItem { Header = "背景不透明度" }; menu.Items.Add(shade);
            foreach (int n in new[] { 60, 75, 88, 96 }) { int alpha = (int)Math.Round(255 * n / 100.0);
                Option(shade, n + "%", alpha == pref.Alpha || (n == 88 && pref.Alpha == 225), delegate { pref.Alpha = alpha; }); }
            Option(menu, "冷色纸张", pref.Cool, delegate { pref.Cool = !pref.Cool; });
            Option(menu, "锁定位置和大小", pref.Locked, delegate { pref.Locked = !pref.Locked; });
            bool? startup = ReadStartupSetting();
            if (startup.HasValue)
                Item(menu, startup.Value ? "关闭开机启动" : "开启开机启动", delegate {
                    try { using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                        { if (startup.Value) key.DeleteValue("DesktopDailyNotes", false); else key.SetValue("DesktopDailyNotes", "\"" + Assembly.GetExecutingAssembly().Location + "\""); } }
                    catch (Exception ex) { session.Warn(ex.Message, this); }
                });
            else menu.Items.Add(new MenuItem { Header = "开机启动", IsEnabled = false });
            menu.Items.Add(new Separator());
            Item(menu, "收起到托盘", delegate { session.Hide(this); });
            Item(menu, "退出", session.Quit);
        }

        public Preferences AdjacentPreferences(IEnumerable<Preferences> otherWindows)
        {
            return desktop.AdjacentPreferences(otherWindows);
        }

        public void SetStatus(string message) { count.Text = message; }
        public bool Attach() { return desktop.Attach(); }
        public void Show(bool visible) { if (!visible) EndRename(); desktop.Show(visible); }
        public void Dispose() { desktop.Dispose(); }
    }
}
