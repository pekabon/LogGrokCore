using System;
using System.Runtime.InteropServices;

namespace LogGrokCore
{
    internal static class WindowWorkArea
    {
        internal const int WmGetMinMaxInfo = 0x0024;
        internal const int WmNcCalcSize = 0x0083;

        private const uint MonitorDefaultToNearest = 0x00000002;
        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoActivate = 0x0010;
        private const uint SwpFrameChanged = 0x0020;
        private const uint SwpNoOwnerZOrder = 0x0200;
        private const double DefaultDpi = 96.0;

        internal static bool HandleGetMinMaxInfo(IntPtr hwnd, IntPtr lParam, double minWidth, double minHeight)
        {
            if (hwnd == IntPtr.Zero || lParam == IntPtr.Zero)
            {
                return false;
            }

            if (!TryGetMonitorInfo(hwnd, out var monitorInfo))
            {
                return false;
            }

            var workArea = monitorInfo.rcWork;
            var monitorArea = monitorInfo.rcMonitor;
            var workWidth = workArea.Right - workArea.Left;
            var workHeight = workArea.Bottom - workArea.Top;
            if (workWidth <= 0 || workHeight <= 0)
            {
                return false;
            }

            var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);

            mmi.ptMaxPosition.X = workArea.Left - monitorArea.Left;
            mmi.ptMaxPosition.Y = workArea.Top - monitorArea.Top;
            mmi.ptMaxSize.X = workWidth;
            mmi.ptMaxSize.Y = workHeight;

            var dpi = GetDpiForWindow(hwnd);
            var dpiScale = dpi > 0 ? dpi / DefaultDpi : 1.0;

            mmi.ptMinTrackSize.X = ClampMinTrackSize(mmi.ptMinTrackSize.X, minWidth, dpiScale, workWidth);
            mmi.ptMinTrackSize.Y = ClampMinTrackSize(mmi.ptMinTrackSize.Y, minHeight, dpiScale, workHeight);

            Marshal.StructureToPtr(mmi, lParam, false);
            return true;
        }

        internal static void ApplyMaximizedBounds(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !IsZoomed(hwnd))
            {
                return;
            }

            if (!TryGetMonitorInfo(hwnd, out var monitorInfo))
            {
                return;
            }

            var workArea = monitorInfo.rcWork;
            var workWidth = workArea.Right - workArea.Left;
            var workHeight = workArea.Bottom - workArea.Top;
            if (workWidth <= 0 || workHeight <= 0)
            {
                return;
            }

            if (GetWindowRect(hwnd, out var windowRect) &&
                windowRect.Left == workArea.Left &&
                windowRect.Top == workArea.Top &&
                windowRect.Right == workArea.Right &&
                windowRect.Bottom == workArea.Bottom)
            {
                return;
            }

            SetWindowPos(
                hwnd,
                IntPtr.Zero,
                workArea.Left,
                workArea.Top,
                workWidth,
                workHeight,
                SwpNoZOrder | SwpNoActivate | SwpFrameChanged | SwpNoOwnerZOrder);
        }

        internal static bool ClampMaximizedClientArea(IntPtr hwnd, IntPtr lParam)
        {
            if (hwnd == IntPtr.Zero || lParam == IntPtr.Zero)
            {
                return false;
            }

            if (!IsZoomed(hwnd) || !TryGetMonitorInfo(hwnd, out var monitorInfo))
            {
                return false;
            }

            var workArea = monitorInfo.rcWork;
            if (workArea.Right - workArea.Left <= 0 || workArea.Bottom - workArea.Top <= 0)
            {
                return false;
            }

            var clientRect = Marshal.PtrToStructure<RECT>(lParam);
            if (clientRect.Left == workArea.Left &&
                clientRect.Top == workArea.Top &&
                clientRect.Right == workArea.Right &&
                clientRect.Bottom == workArea.Bottom)
            {
                return false;
            }

            Marshal.StructureToPtr(workArea, lParam, false);
            return true;
        }

        private static int ClampMinTrackSize(int systemMinTrackPx, double wpfMinDip, double dpiScale, int workAreaPx)
        {
            var minTrackPx = Math.Min(systemMinTrackPx, workAreaPx);
            if (wpfMinDip > 0 && double.IsFinite(wpfMinDip))
            {
                var wpfMinPx = (int)Math.Min(Math.Ceiling(wpfMinDip * dpiScale), workAreaPx);
                minTrackPx = Math.Max(minTrackPx, wpfMinPx);
            }

            return minTrackPx;
        }

        private static bool TryGetMonitorInfo(IntPtr hwnd, out MONITORINFO monitorInfo)
        {
            monitorInfo = new MONITORINFO
            {
                cbSize = Marshal.SizeOf<MONITORINFO>()
            };

            var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            if (monitor == IntPtr.Zero)
            {
                return false;
            }

            return GetMonitorInfoW(monitor, ref monitorInfo);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MINMAXINFO
        {
            public POINT ptReserved;
            public POINT ptMaxSize;
            public POINT ptMaxPosition;
            public POINT ptMinTrackSize;
            public POINT ptMaxTrackSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsZoomed(IntPtr hwnd);

        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr hwnd, out RECT lpRect);

        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(
            IntPtr hWnd,
            IntPtr hWndInsertAfter,
            int x,
            int y,
            int cx,
            int cy,
            uint uFlags);
    }
}
