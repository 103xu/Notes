using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace DesktopNotes
{
    internal sealed class DesktopSurface : IDisposable
    {
        private delegate bool EnumProc(IntPtr window, IntPtr param);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr param);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string name, string title);
        [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr window, ref Drawing.Point point);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr window);
        private readonly FrameworkElement root;
        private readonly Preferences pref;
        private readonly Action moved;
        private HwndSource source;
        private IntPtr parent;
        private bool dragging;
        private Drawing.Point start;
        private Drawing.Rectangle original;
        private int edges;
        private readonly int minWidth, minHeight;
        private readonly double scale;

        public DesktopSurface(FrameworkElement root, Preferences pref, Action moved)
        {
            this.root = root; this.pref = pref; this.moved = moved;
            using (var g = Drawing.Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96.0;
            minWidth = (int)(260 * scale); minHeight = (int)(210 * scale);
            var screen = Forms.Screen.PrimaryScreen.WorkingArea;
            if (pref.X == Int32.MinValue)
            {
                pref.Width = (int)(360 * scale); pref.Height = (int)(460 * scale);
                pref.X = screen.Right - pref.Width - (int)(32 * scale); pref.Y = screen.Top + (int)(48 * scale);
            }
            ClampToScreen();
            root.PreviewMouseLeftButtonDown += Down;
            root.PreviewMouseMove += Move;
            root.PreviewMouseLeftButtonUp += delegate { if (dragging) { root.ReleaseMouseCapture(); } };
            root.LostMouseCapture += delegate { if (dragging) { dragging = false; moved(); } };
        }

        private void ClampToScreen()
        {
            var area = Forms.Screen.FromPoint(new Drawing.Point(pref.X, pref.Y)).WorkingArea;
            pref.Width = Math.Min(area.Width, Math.Max(minWidth, pref.Width));
            pref.Height = Math.Min(area.Height, Math.Max(minHeight, pref.Height));
            pref.X = Math.Max(area.Left, Math.Min(area.Right - pref.Width, pref.X));
            pref.Y = Math.Max(area.Top, Math.Min(area.Bottom - pref.Height, pref.Y));
        }

        public Preferences AdjacentPreferences(IEnumerable<Preferences> otherWindows)
        {
            var origin = new Drawing.Rectangle(pref.X, pref.Y, pref.Width, pref.Height);
            var area = Forms.Screen.FromRectangle(origin).WorkingArea;
            int width = Math.Min(area.Width, origin.Width), height = Math.Min(area.Height, origin.Height);
            int x = Math.Max(area.Left, Math.Min(area.Right - width, origin.X));
            int y = Math.Max(area.Top, Math.Min(area.Bottom - height, origin.Y));
            int gap = (int)(16 * scale);
            var occupied = otherWindows.Where(p => !p.Hidden)
                .Select(p => new Drawing.Rectangle(p.X, p.Y, p.Width, p.Height)).ToArray();
            var candidates = new[] {
                new Drawing.Rectangle(origin.Left - width - gap, y, width, height),
                new Drawing.Rectangle(origin.Right + gap, y, width, height),
                new Drawing.Rectangle(x, origin.Bottom + gap, width, height),
                new Drawing.Rectangle(x, origin.Top - height - gap, width, height)
            };
            var target = candidates.FirstOrDefault(box => area.Contains(box) && !occupied.Any(box.IntersectsWith));
            if (target.IsEmpty)
            {
                int dx = x + width / 2 > area.Left + area.Width / 2 ? -2 * gap : 2 * gap;
                int dy = y + height / 2 > area.Top + area.Height / 2 ? -2 * gap : 2 * gap;
                target = new Drawing.Rectangle(x, y, width, height);
                for (int step = 1; step <= occupied.Length + 1; ++step)
                {
                    int offsetX = Math.Max(area.Left, Math.Min(area.Right - width, x + step * dx));
                    int offsetY = Math.Max(area.Top, Math.Min(area.Bottom - height, y + step * dy));
                    var next = new Drawing.Rectangle(offsetX, offsetY, width, height);
                    if (target.Location == next.Location) break;
                    target = next;
                    if (!occupied.Any(box => box.Location == target.Location)) break;
                }
            }
            return new Preferences {
                X = target.X, Y = target.Y, Width = target.Width, Height = target.Height,
                Alpha = pref.Alpha, FontSize = pref.FontSize, Cool = pref.Cool
            };
        }

        public bool Attach()
        {
            if (source != null && !source.IsDisposed && IsWindow(source.Handle) && IsWindow(parent)) return true;
            Dispose();
            parent = IntPtr.Zero;
            EnumWindows(delegate(IntPtr window, IntPtr unused) {
                var view = FindWindowEx(window, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (view == IntPtr.Zero || FindWindowEx(view, IntPtr.Zero, "SysListView32", null) == IntPtr.Zero) return true;
                parent = view;
                return false;
            }, IntPtr.Zero);
            if (parent == IntPtr.Zero) return false;
            var point = new Drawing.Point(pref.X, pref.Y);
            ScreenToClient(parent, ref point);
            var options = new HwndSourceParameters("每日待办")
            {
                ParentWindow = parent, WindowStyle = 0x40000000 | 0x04000000 | 0x02000000,
                PositionX = point.X, PositionY = point.Y, Width = pref.Width, Height = pref.Height,
                UsesPerPixelTransparency = true, TreatAsInputRoot = true
            };
            try { source = new HwndSource(options); }
            catch (Win32Exception) { return false; }
            source.SizeToContent = SizeToContent.Manual;
            source.RootVisual = root;
            Position();
            ShowWindow(source.Handle, pref.Hidden ? 0 : 4);
            return true;
        }

        private void Position()
        {
            var pt = new Drawing.Point(pref.X, pref.Y);
            ScreenToClient(parent, ref pt);
            SetWindowPos(source.Handle, IntPtr.Zero, pt.X, pt.Y, pref.Width, pref.Height, 0x0010);
        }

        public void Show(bool visible)
        {
            pref.Hidden = !visible;
            if (Attach()) { Position(); ShowWindow(source.Handle, visible ? 4 : 0); }
        }

        public void Focus()
        {
            if (source != null && !source.IsDisposed) SetFocus(source.Handle);
        }

        private int Hit(Point p)
        {
            int sides = p.X <= 6 ? 1 : p.X >= root.ActualWidth - 6 ? 2 : 0;
            return sides | (p.Y <= 6 ? 4 : p.Y >= root.ActualHeight - 6 ? 8 : 0);
        }
        private void Down(object sender, MouseButtonEventArgs e)
        {
            Focus();
            if (pref.Locked) return;
            edges = Hit(e.GetPosition(root));
            var target = e.OriginalSource as FrameworkElement;
            // Only blank paper and the date area start a move. Editors keep normal text selection.
            if (edges == 0 && (target == null || !Equals(target.Tag, "drag"))) return;
            start = Forms.Cursor.Position;
            original = new Drawing.Rectangle(pref.X, pref.Y, pref.Width, pref.Height);
            dragging = root.CaptureMouse();
            e.Handled = dragging;
        }
        private void Move(object sender, MouseEventArgs e)
        {
            if (!dragging)
            {
                int hit = pref.Locked ? 0 : Hit(e.GetPosition(root));
                root.Cursor = hit == 0 ? null : hit == 1 || hit == 2 ? Cursors.SizeWE :
                    hit == 4 || hit == 8 ? Cursors.SizeNS : hit == 5 || hit == 10 ? Cursors.SizeNWSE : Cursors.SizeNESW;
                return;
            }
            int dx = Forms.Cursor.Position.X - start.X, dy = Forms.Cursor.Position.Y - start.Y;
            int x = original.X, y = original.Y, right = original.Right, bottom = original.Bottom;
            if (edges == 0) { x += dx; right += dx; y += dy; bottom += dy; }
            if ((edges & 1) != 0) x = Math.Min(right - minWidth, x + dx);
            if ((edges & 2) != 0) right = Math.Max(x + minWidth, right + dx);
            if ((edges & 4) != 0) y = Math.Min(bottom - minHeight, y + dy);
            if ((edges & 8) != 0) bottom = Math.Max(y + minHeight, bottom + dy);
            pref.X = x; pref.Y = y; pref.Width = right - x; pref.Height = bottom - y;
            Position();
        }
        public void Dispose()
        {
            if (source != null && !source.IsDisposed) { source.RootVisual = null; source.Dispose(); }
            source = null;
        }
    }
}
