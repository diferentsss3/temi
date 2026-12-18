using System;
using System.Drawing;
using System.Runtime.InteropServices;
using WF = System.Windows.Forms;

namespace LiveTheme;

internal static class Native
{
    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindow(string cls, string? title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
    static extern IntPtr SendMessageTimeoutStr(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

    [DllImport("user32.dll")]
    static extern IntPtr SetParent(IntPtr child, IntPtr parent);

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern IntPtr GetWindowLongPtr(IntPtr h, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    static extern IntPtr SetWindowLongPtr(IntPtr h, int index, IntPtr value);

    [DllImport("shell32.dll")]
    static extern int SHQueryUserNotificationState(out int state);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SystemParametersInfoW")]
    static extern bool SystemParametersInfo(uint action, uint param, string value, uint winIni);

    const int GWL_STYLE = -16;
    const long WS_POPUP = 0x80000000L;
    const long WS_CHILD = 0x40000000L;
    const long WS_VISIBLE = 0x10000000L;
    const uint SWP_NOACTIVATE = 0x0010;
    const uint SWP_SHOWWINDOW = 0x0040;
    static readonly IntPtr HWND_BOTTOM = new(1);

    /// <summary>Прикрепляет окно к рабочему столу (под иконками). Работает на Windows 10 и 11 (включая 24H2).</summary>
    public static bool AttachToDesktop(IntPtr hwnd, Rectangle monitor)
    {
        var progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero) return false;

        // Просим Progman создать WorkerW за иконками
        SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, 0, 1000, out _);

        IntPtr workerW = IntPtr.Zero;
        EnumWindows((top, _) =>
        {
            if (FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                workerW = FindWindowEx(IntPtr.Zero, top, "WorkerW", null);
            return true;
        }, IntPtr.Zero);

        IntPtr parent;
        IntPtr insertAfter = HWND_BOTTOM;

        if (workerW != IntPtr.Zero)
        {
            parent = workerW; // Windows 10 / Windows 11 до 24H2
        }
        else
        {
            // Windows 11 24H2: WorkerW — дочернее окно Progman
            parent = progman;
            var child = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            if (child != IntPtr.Zero) insertAfter = child;
        }

        long style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
        style = (style & ~WS_POPUP) | WS_CHILD | WS_VISIBLE;
        SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(style));

        SetParent(hwnd, parent);

        var virt = WF.SystemInformation.VirtualScreen;
        int x = monitor.X - virt.X;
        int y = monitor.Y - virt.Y;
        return SetWindowPos(hwnd, insertAfter, x, y, monitor.Width, monitor.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    /// <summary>true, если открыта полноэкранная игра/приложение/презентация.</summary>
    public static bool IsFullscreenAppRunning()
    {
        if (SHQueryUserNotificationState(out int state) != 0) return false;
        return state == 2 || state == 3 || state == 4; // BUSY, D3D_FULL_SCREEN, PRESENTATION_MODE
    }

    public static void BroadcastThemeChange()
    {
        var hwndBroadcast = new IntPtr(0xFFFF);
        SendMessageTimeoutStr(hwndBroadcast, 0x001A, IntPtr.Zero, "ImmersiveColorSet", 2, 2000, out _);
        SendMessageTimeoutStr(hwndBroadcast, 0x001A, IntPtr.Zero, "WindowsThemeElement", 2, 2000, out _);
    }

    public static void SetStaticWallpaper(string imagePath)
    {
        SystemParametersInfo(0x0014, 0, imagePath, 0x01 | 0x02); // SPI_SETDESKWALLPAPER, UPDATEINIFILE|SENDCHANGE
    }
}
