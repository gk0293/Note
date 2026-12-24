using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace ShiGuangNotes.Services;

public sealed class HotkeyService : IDisposable
{
    public const int HotkeyNewNote = 0x5101;
    public const int HotkeyManager = 0x5102;

    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModNoRepeat = 0x4000;

    private readonly HwndSource _source;
    private bool _disposed;

    public event Action<int>? HotkeyPressed;

    public HotkeyService()
    {
        var parameters = new HwndSourceParameters("ShiGuangHotkeySink")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ExtendedWindowStyle = 0,
            ParentWindow = new IntPtr(-3), // HWND_MESSAGE：仅接收消息的窗口
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    public bool RegisterNewNote()
    {
        return RegisterHotKey(_source.Handle, HotkeyNewNote, ModControl | ModAlt | ModNoRepeat, 0x4E); // N
    }

    public bool RegisterManager()
    {
        return RegisterHotKey(_source.Handle, HotkeyManager, ModControl | ModAlt | ModNoRepeat, 0x4D); // M
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey)
        {
            HotkeyPressed?.Invoke(wParam.ToInt32());
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            UnregisterHotKey(_source.Handle, HotkeyNewNote);
            UnregisterHotKey(_source.Handle, HotkeyManager);
        }
        catch
        {
            // 退出时忽略清理失败。
        }
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}