using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PinPulse
{
    internal static class TaskbarPlacement
    {
        internal static Point Constrain(Rectangle area, Size size, Point proposed)
        {
            return area.Width >= area.Height
                ? new Point(Math.Max(area.Left, Math.Min(proposed.X, area.Right - size.Width)), area.Top + (area.Height - size.Height) / 2)
                : new Point(area.Left + (area.Width - size.Width) / 2, Math.Max(area.Top, Math.Min(proposed.Y, area.Bottom - size.Height)));
        }

        internal static Rectangle AvailableArea()
        {
            IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
            NativeRect bounds;
            if (taskbar == IntPtr.Zero || !IsWindowVisible(taskbar) || !GetWindowRect(taskbar, out bounds)) return Rectangle.Empty;
            Rectangle full = bounds.Rectangle;
            Rectangle area = Rectangle.Intersect(full, Screen.FromHandle(taskbar).Bounds);
            if (area.Width < 8 || area.Height < 8) return Rectangle.Empty;
            NativeRect tray;
            IntPtr notification = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            if (notification != IntPtr.Zero && GetWindowRect(notification, out tray))
            {
                if (full.Width >= full.Height)
                {
                    if (tray.Left > area.Left) area.Width = Math.Min(area.Right, tray.Left) - area.Left;
                }
                else if (tray.Top > area.Top) area.Height = Math.Min(area.Bottom, tray.Top) - area.Top;
            }
            area.Inflate(-2, -2);
            return area.Width > 0 && area.Height > 0 ? area : Rectangle.Empty;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left, Top, Right, Bottom;
            public Rectangle Rectangle { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);
    }
}
