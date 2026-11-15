using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace DesktopNotes
{
    internal sealed class Widget : IDisposable
    {
        private readonly Notebook book;
        private readonly Preferences pref;
        private readonly string config;
        private readonly Border paper;
        private readonly StackPanel rows;
        private readonly TextBlock count;
        private readonly DesktopSurface desktop;
        private readonly Forms.NotifyIcon tray;
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private readonly DispatcherTimer debounce = new DispatcherTimer();
        private readonly CultureInfo chinese = CultureInfo.GetCultureInfo("zh-CN");
        private bool dirty;
        private string lastError;

        public Widget(string folder)
        {
            book = new Notebook(folder);
            book.Open(DateTime.Today);
            config = Path.Combine(folder, "settings.json");
            pref = Preferences.Load(config);
            pref.FontSize = Math.Max(12, Math.Min(24, pref.FontSize));
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Page.xaml"))
                paper = (Border)XamlReader.Load(stream);
            paper.SetValue(TextElementFont, new FontFamily(new Uri(AppDomain.CurrentDomain.BaseDirectory),
                "./assets/#Ubuntu, Ubuntu Sans, Ubuntu, Noto Sans CJK SC, Noto Sans SC, Microsoft YaHei UI"));
            rows = (StackPanel)paper.FindName("Rows");
            count = (TextBlock)paper.FindName("Count");
            ((Button)paper.FindName("Add")).Click += delegate { Add(book.Entries.Count); };
            paper.ContextMenu = new ContextMenu();
            Menu();
            paper.ContextMenuOpening += delegate { Menu(); };
            Render();
            debounce.Interval = TimeSpan.FromMilliseconds(320);
            debounce.Tick += delegate { debounce.Stop(); Flush(); };
            desktop = new DesktopSurface(paper, pref, SaveSettings);
            tray = new Forms.NotifyIcon { Text = "每日待办", Icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location) };
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("显示待办", null, delegate { desktop.Show(true); });
            menu.Items.Add("收起到托盘", null, delegate { Hide(); });
            menu.Items.Add("查看历史文件", null, delegate { History(); });
            menu.Items.Add("退出", null, delegate { Quit(); });
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object s, Forms.MouseEventArgs e) { if (e.Button == Forms.MouseButtons.Left) desktop.Show(true); };
            tray.Visible = true;
            if (!desktop.Attach()) Warn("正在等待 Windows 桌面就绪。");
            SaveSettings();
            timer.Interval = TimeSpan.FromSeconds(1);
            timer.Tick += delegate {
                try
                {
                    desktop.Attach();
                    if (book.Day != DateTime.Today && Flush())
                    {
                        book.Open(DateTime.Today); Render();
                    }
                }
                catch (Exception ex) { Warn(ex.Message); }
            };
            timer.Start();
        }
        private static readonly DependencyProperty TextElementFont = System.Windows.Documents.TextElement.FontFamilyProperty;
        private void Render()
        {
            paper.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Max(100, Math.Min(255, pref.Alpha)),
                pref.Cool ? (byte)232 : (byte)250, pref.Cool ? (byte)241 : (byte)248, pref.Cool ? (byte)240 : (byte)241));
            ((TextBlock)paper.FindName("DateText")).Text = book.Day.ToString("yyyy / MM / dd", CultureInfo.InvariantCulture);
            ((TextBlock)paper.FindName("Weekday")).Text = book.Day.ToString("dddd", chinese);
            rows.Children.Clear();
            foreach (var entry in book.Entries) rows.Children.Add(Row(entry));
            UpdateCount();
        }
        private void UpdateCount()
        {
            var filled = book.Entries.Where(t => !String.IsNullOrWhiteSpace(t.Text)).ToList();
            count.Text = "已完成  " + filled.Count(t => t.Done) + " / " + filled.Count;
        }
        private void Changed()
        {
            dirty = true; debounce.Stop(); debounce.Start(); UpdateCount();
        }
        private bool Flush()
        {
            if (!dirty) return true;
            try { book.Save(); dirty = false; lastError = null; return true; }
            catch (Exception ex) { Warn(ex.Message); return false; }
        }
        private void Warn(string text)
        {
            count.Text = text;
            if (text == lastError) return;
            lastError = text;
            tray.ShowBalloonTip(7000, "每日待办", text, Forms.ToolTipIcon.Warning);
        }
        private void SaveSettings()
        {
            try { pref.Save(config); } catch (Exception ex) { Warn(ex.Message); }
        }
        private void History()
        {
            try { Process.Start(new ProcessStartInfo(book.Folder) { UseShellExecute = true }); }
            catch (Exception ex) { Warn(ex.Message); }
        }
        private void Hide() { if (Flush()) desktop.Show(false); }
        private void Quit()
        {
            if (!Flush() && MessageBox.Show("保存未完成。仍要退出吗？\n" + lastError, "每日待办",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            Application.Current.Shutdown();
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
            if (entry.Created < book.Day) stack.Children.Add(new TextBlock { Text = entry.Created.ToString("M 月 d 日", chinese) + " 创建",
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
                { e.Handled = true; Add(book.Entries.IndexOf(entry) + 1); }
                else if (e.Key == Key.Back && edit.Text.Length == 0 && book.Entries.Count > 0)
                { e.Handled = true; Remove(entry); }
            };
            foreach (var cmd in new[] { ApplicationCommands.Cut, ApplicationCommands.Copy, ApplicationCommands.Paste })
                edit.ContextMenu.Items.Add(new MenuItem { Header = cmd == ApplicationCommands.Cut ? "剪切" : cmd == ApplicationCommands.Copy ? "复制" : "粘贴", Command = cmd, CommandTarget = edit });
            Item(edit.ContextMenu, "删除此条", delegate { Remove(entry); });
            return grid;
        }
        private void Remove(Entry entry)
        {
            int i = book.Entries.IndexOf(entry);
            if (i < 0) return;
            book.Entries.RemoveAt(i); rows.Children.RemoveAt(i); Changed();
            if (rows.Children.Count > 0) FocusRow(Math.Min(i, rows.Children.Count - 1));
            else ((Button)paper.FindName("Add")).Focus();
        }
        private void Add(int i)
        {
            var entry = new Entry { Created = book.Day };
            book.Entries.Insert(i, entry); rows.Children.Insert(i, Row(entry)); FocusRow(i);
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
            item.Click += delegate { change(); Render(); SaveSettings(); };
            menu.Items.Add(item);
        }
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private void Menu()
        {
            var menu = paper.ContextMenu;
            menu.Items.Clear();
            Item(menu, "添加待办", delegate { Add(book.Entries.Count); });
            Item(menu, "查看历史文件", History);
            menu.Items.Add(new Separator());
            var size = new MenuItem { Header = "字号" }; menu.Items.Add(size);
            foreach (int n in new[] { 14, 16, 18, 20 }) Option(size, n.ToString(), n == pref.FontSize, delegate { pref.FontSize = n; });
            var shade = new MenuItem { Header = "背景不透明度" }; menu.Items.Add(shade);
            foreach (int n in new[] { 60, 75, 88, 96 }) { int alpha = (int)Math.Round(255 * n / 100.0);
                Option(shade, n + "%", alpha == pref.Alpha || (n == 88 && pref.Alpha == 225), delegate { pref.Alpha = alpha; }); }
            Option(menu, "冷色纸张", pref.Cool, delegate { pref.Cool = !pref.Cool; });
            Option(menu, "锁定位置和大小", pref.Locked, delegate { pref.Locked = !pref.Locked; });
            bool startup = Registry.GetValue(@"HKEY_CURRENT_USER\" + RunKey, "DesktopDailyNotes", null) != null;
            Item(menu, startup ? "关闭开机启动" : "开启开机启动", delegate {
                try { using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                    { if (startup) key.DeleteValue("DesktopDailyNotes", false); else key.SetValue("DesktopDailyNotes", "\"" + Assembly.GetExecutingAssembly().Location + "\""); } }
                catch (Exception ex) { Warn(ex.Message); }
            });
            menu.Items.Add(new Separator());
            Item(menu, "收起到托盘", Hide); Item(menu, "退出", Quit);
        }
        public void Restore() { desktop.Show(true); }
        public void Dispose()
        {
            debounce.Stop(); timer.Stop(); Flush(); SaveSettings(); desktop.Dispose();
            tray.Visible = false; tray.ContextMenuStrip.Dispose(); tray.Dispose();
        }
    }
}
