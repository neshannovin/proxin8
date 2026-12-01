using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace FlowProxy.App.Services;

/// <summary>
/// Manages the Windows system tray icon, context menu, and balloon notifications via Win32 Shell_NotifyIconW.
/// </summary>
public sealed class TrayService : IDisposable
{
    private const int WmTrayCallback = 0x8001;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int NimAdd = 0x00000000;
    private const int NimModify = 0x00000001;
    private const int NimDelete = 0x00000002;
    private const int NifMessage = 0x00000001;
    private const int NifIcon = 0x00000002;
    private const int NifTip = 0x00000004;
    private const int NifInfo = 0x00000010;
    private const int NiifInfo = 0x00000001;

    private IntPtr _hwnd;
    private HwndSource? _hwndSource;
    private ContextMenu? _menu;
    private Action? _onShow;
    private Action? _onExit;
    private bool _added;

    /// <summary>Registers the tray icon for the specified window.</summary>
    public void Initialize(Window window, Action onShow, Action onExit)
    {
        try
        {
            _onShow = onShow;
            _onExit = onExit;

            _menu = new ContextMenu();
            var showItem = new MenuItem { Header = "نمایش پنجره" };
            showItem.Click += (_, _) => _onShow?.Invoke();
            var exitItem = new MenuItem { Header = "خروج کامل" };
            exitItem.Click += (_, _) => _onExit?.Invoke();
            _menu.Items.Add(showItem);
            _menu.Items.Add(new Separator());
            _menu.Items.Add(exitItem);

            _hwnd = new WindowInteropHelper(window).Handle;
            _hwndSource = HwndSource.FromHwnd(_hwnd);
            _hwndSource?.AddHook(WndProc);

            var nid = CreateData();
            nid.uFlags = NifMessage | NifIcon | NifTip;
            nid.uCallbackMessage = WmTrayCallback;
            nid.szTip = "FlowProxy Studio";
            nid.hIcon = ExtractAppIcon();
            _added = Shell_NotifyIconW(NimAdd, ref nid);
        }
        catch
        {
            // Non-fatal if shell tray is unavailable
        }
    }

    /// <summary>Shows a Windows tray balloon/toast notification.</summary>
    public void ShowBalloon(string title, string message)
    {
        if (!_added || _hwnd == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var nid = CreateData();
            nid.uFlags = NifInfo;
            nid.szInfoTitle = title.Length > 63 ? title[..63] : title;
            nid.szInfo = message.Length > 255 ? message[..255] : message;
            nid.dwInfoFlags = NiifInfo;
            Shell_NotifyIconW(NimModify, ref nid);
        }
        catch
        {
            // Ignore balloon display errors
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmTrayCallback)
        {
            long mouseMsg = lParam.ToInt64() & 0xffff;
            if (mouseMsg == WmLButtonDblClk)
            {
                _onShow?.Invoke();
                handled = true;
            }
            else if (mouseMsg == WmRButtonUp && _menu is not null)
            {
                _menu.IsOpen = true;
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    private NotifyIconData CreateData() => new()
    {
        cbSize = Marshal.SizeOf<NotifyIconData>(),
        hWnd = _hwnd,
        uID = 1001,
        szTip = string.Empty,
        szInfo = string.Empty,
        szInfoTitle = string.Empty
    };

    private static IntPtr ExtractAppIcon()
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath))
            {
                return ExtractIconW(IntPtr.Zero, exePath, 0);
            }
        }
        catch
        {
            // Fallback to default icon
        }
        return IntPtr.Zero;
    }

    /// <summary>Removes the tray icon.</summary>
    public void Dispose()
    {
        try
        {
            if (_added)
            {
                var nid = CreateData();
                Shell_NotifyIconW(NimDelete, ref nid);
                _added = false;
            }
            _hwndSource?.RemoveHook(WndProc);
        }
        catch
        {
            // Ignore cleanup errors
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public int uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public int dwInfoFlags;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(int dwMessage, ref NotifyIconData lpData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr ExtractIconW(IntPtr hInst, string lpszExeFileName, int nIconIndex);
}
