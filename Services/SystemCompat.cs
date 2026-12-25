using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ShiGuangNotes.Services;

/// <summary>
/// Windows 版本兼容层：统一探测系统版本、DPI 与 WPF 渲染模式，
/// 并为旧系统可能缺失或受限的原生 API 提供安全回退。
/// </summary>
public static class SystemCompat
{
    private const int SmRemoteSession = 0x1000;
    private const int TokenIntegrityLevel = 25;
    private const uint TokenQuery = 0x0008;
    private const int LogPixelsX = 88;
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint GetDpiForWindowDelegate(IntPtr hWnd);

    private static readonly Version OsVersionValue = DetectOsVersion();
    private static readonly object DpiApiLock = new();
    private static bool _dpiApiChecked;
    private static GetDpiForWindowDelegate? _getDpiForWindow;
    private static bool _softwareRendering;

    /// <summary>通过 RtlGetVersion 读取的真实系统版本，不受兼容性清单影响。</summary>
    public static Version OsVersion => OsVersionValue;

    public static string OsDisplayName
    {
        get
        {
            if (OsVersionValue.Major == 10 && OsVersionValue.Build >= 22000) return "Windows 11";
            if (OsVersionValue.Major == 10) return "Windows 10";
            if (OsVersionValue.Major == 6 && OsVersionValue.Minor == 3) return "Windows 8.1";
            if (OsVersionValue.Major == 6 && OsVersionValue.Minor == 2) return "Windows 8";
            if (OsVersionValue.Major == 6 && OsVersionValue.Minor == 1) return "Windows 7";
            return $"Windows {OsVersionValue}";
        }
    }

    /// <summary>.NET 9 桌面运行时官方最低要求为 Windows 10 1607（10.0.14393）。</summary>
    public static bool IsBelowRuntimeMinimum =>
        OsVersionValue.Major < 10 || (OsVersionValue.Major == 10 && OsVersionValue.Build < 14393);

    /// <summary>Windows 10 及更早系统（Win11 为 10.0.22000+）。</summary>
    public static bool IsWindows10OrOlder =>
        OsVersionValue.Major < 10 || (OsVersionValue.Major == 10 && OsVersionValue.Build < 22000);

    public static bool IsRemoteSession
    {
        get
        {
            try { return GetSystemMetrics(SmRemoteSession) != 0; }
            catch { return false; }
        }
    }

    /// <summary>通过环境变量 SHIGUANG_SAFE_MODE=1 或启动参数 --safe-mode 强制启用兼容模式。</summary>
    public static bool IsSafeMode
    {
        get
        {
            try
            {
                if (string.Equals(Environment.GetEnvironmentVariable("SHIGUANG_SAFE_MODE"), "1", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                foreach (var arg in Environment.GetCommandLineArgs())
                {
                    if (string.Equals(arg, "--safe-mode", StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch
            {
                // 读取启动参数失败时按普通模式处理。
            }
            return false;
        }
    }

    /// <summary>当前进程完整性级别；位于低完整性目录（如带 Low Mandatory Level 标签的项目文件夹）时会降为 Low，托盘图标与开机自启可能受限。</summary>
    public static string IntegrityLevel
    {
        get
        {
            try
            {
                if (!OpenProcessToken(GetCurrentProcess(), TokenQuery, out var token)) return "Unknown";
                try
                {
                    GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out var length);
                    if (length <= 0) return "Unknown";
                    var buffer = Marshal.AllocHGlobal(length);
                    try
                    {
                        if (!GetTokenInformation(token, TokenIntegrityLevel, buffer, length, out _)) return "Unknown";
                        var sid = Marshal.ReadIntPtr(buffer);
                        if (sid == IntPtr.Zero) return "Unknown";
                        var subAuthorityCount = Marshal.ReadByte(sid, 1);
                        if (subAuthorityCount == 0) return "Unknown";
                        var rid = Marshal.ReadInt32(sid, 8 + 4 * (subAuthorityCount - 1));
                        return rid switch
                        {
                            >= 0x4000 => "System",
                            >= 0x3000 => "High",
                            >= 0x2100 => "MediumPlus",
                            >= 0x2000 => "Medium",
                            >= 0x1000 => "Low",
                            _ => $"Untrusted(0x{rid:X})",
                        };
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(buffer);
                    }
                }
                finally
                {
                    CloseHandle(token);
                }
            }
            catch
            {
                return "Unknown";
            }
        }
    }

    public static bool IsSoftwareRendering => _softwareRendering;

    /// <summary>必须在创建任何 WPF 窗口之前调用。</summary>
    public static void Initialize()
    {
        // 旧版 Windows 10 的显卡驱动/远程桌面环境更容易在 WPF 硬件渲染管线中失败；
        // 便签界面很轻量，改为软件渲染可避开驱动兼容性问题，且不影响交互与透明效果。
        if (IsSafeMode || IsWindows10OrOlder || IsRemoteSession)
        {
            EnableSoftwareRendering();
        }
    }

    public static void EnableSoftwareRendering()
    {
        try
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            _softwareRendering = true;
        }
        catch
        {
            // 渲染模式设置失败时保持默认模式，不阻断启动。
        }
    }

    public static string Describe()
    {
        var architecture = Environment.Is64BitProcess ? "x64" : "x86";
        var render = _softwareRendering ? "SoftwareOnly" : "Hardware/Default";
        return $"OS={OsDisplayName} {OsVersionValue} (build {OsVersionValue.Build}), Process={architecture}, " +
               $"Integrity={IntegrityLevel}, Remote={IsRemoteSession}, RenderMode={render}, SafeMode={IsSafeMode}";
    }

    /// <summary>
    /// 读取窗口 DPI 缩放。优先动态调用 Win10 1607+ 的 GetDpiForWindow；
    /// 若当前系统没有该导出或调用失败，则依次回退到 WPF 渲染 DPI 和系统 DPI。
    /// </summary>
    public static double GetDpiScaleForWindow(IntPtr hwnd, Visual? visual = null)
    {
        if (TryGetDpiForWindow(hwnd, out var dpi) && dpi > 0)
        {
            return dpi / 96.0;
        }

        if (visual != null)
        {
            try
            {
                var dpiInfo = VisualTreeHelper.GetDpi(visual);
                if (dpiInfo.DpiScaleX > 0) return dpiInfo.DpiScaleX;
            }
            catch
            {
                // 继续使用 GDI 回退。
            }
        }

        try
        {
            var dc = GetDC(IntPtr.Zero);
            if (dc != IntPtr.Zero)
            {
                try
                {
                    var systemDpi = GetDeviceCaps(dc, LogPixelsX);
                    if (systemDpi > 0) return systemDpi / 96.0;
                }
                finally
                {
                    ReleaseDC(IntPtr.Zero, dc);
                }
            }
        }
        catch
        {
            // 忽略 GDI 查询失败。
        }

        return 1.0;
    }

    /// <summary>安全设置窗口裁剪区域；失败时返回 false，由调用方保留原状。</summary>
    public static bool TrySetWindowRegion(IntPtr hwnd, int left, int top, int right, int bottom)
    {
        if (hwnd == IntPtr.Zero) return false;
        try
        {
            var rgn = CreateRectRgn(left, top, right, bottom);
            if (rgn == IntPtr.Zero) return false;

            if (SetWindowRgn(hwnd, rgn, true) == 0)
            {
                // SetWindowRgn 失败时不会接管区域句柄，需要自行释放。
                DeleteObject(rgn);
                return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void TryClearWindowRegion(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            SetWindowRgn(hwnd, IntPtr.Zero, true);
        }
        catch
        {
            // 忽略旧系统裁剪区域清理失败。
        }
    }

    /// <summary>安全切换鼠标穿透样式；不支持的旧系统上静默保持普通窗口行为。</summary>
    public static bool TrySetClickThrough(IntPtr hwnd, bool enabled)
    {
        if (hwnd == IntPtr.Zero) return false;
        try
        {
            var exStyle = GetWindowLong(hwnd, GwlExStyle);
            var newStyle = enabled
                ? exStyle | WsExTransparent
                : exStyle & ~WsExTransparent;
            if (newStyle == exStyle) return true;

            SetWindowLong(hwnd, GwlExStyle, newStyle);
            // 让扩展样式立即生效，同时不改变窗口位置、尺寸和 Z 序。
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryGetDpiForWindow(IntPtr hwnd, out uint dpi)
    {
        dpi = 0;
        if (hwnd == IntPtr.Zero) return false;

        var fn = GetGetDpiForWindowDelegate();
        if (fn == null) return false;

        try
        {
            dpi = fn(hwnd);
            return dpi > 0;
        }
        catch
        {
            dpi = 0;
            return false;
        }
    }

    private static GetDpiForWindowDelegate? GetGetDpiForWindowDelegate()
    {
        lock (DpiApiLock)
        {
            if (_dpiApiChecked) return _getDpiForWindow;
            _dpiApiChecked = true;
            try
            {
                // 动态解析而不是静态 P/Invoke：旧系统没有该导出时不会在启动/调用时抛 EntryPointNotFoundException。
                if (NativeLibrary.TryLoad("user32.dll", out var module) &&
                    NativeLibrary.TryGetExport(module, "GetDpiForWindow", out var address))
                {
                    _getDpiForWindow = Marshal.GetDelegateForFunctionPointer<GetDpiForWindowDelegate>(address);
                }
            }
            catch
            {
                _getDpiForWindow = null;
            }
            return _getDpiForWindow;
        }
    }

    private static Version DetectOsVersion()
    {
        try
        {
            // OSVERSIONINFOEX 固定为 284 字节；直接按偏移读取前四个 DWORD，避免字符串封送差异。
            const int size = 284;
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                for (var i = 0; i < size; i++) Marshal.WriteByte(buffer, i, 0);
                Marshal.WriteInt32(buffer, 0, size);
                if (RtlGetVersion(buffer) == 0)
                {
                    var major = Marshal.ReadInt32(buffer, 4);
                    var minor = Marshal.ReadInt32(buffer, 8);
                    var build = Marshal.ReadInt32(buffer, 12);
                    if (major > 0) return new Version(major, minor, build);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            // 继续回退到 Environment.OSVersion。
        }

        try
        {
            var version = Environment.OSVersion.Version;
            if (version.Major > 0) return version;
        }
        catch
        {
            // 最终回退到保守的 Windows 10 版本号。
        }

        return new Version(10, 0, 19045);
    }

    [DllImport("ntdll.dll")]
    private static extern int RtlGetVersion(IntPtr lpVersionInformation);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern int GetDeviceCaps(IntPtr hdc, int nIndex);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, [MarshalAs(UnmanagedType.Bool)] bool bRedraw);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr tokenHandle, int tokenInformationClass, IntPtr tokenInformation, int tokenInformationLength, out int returnLength);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr hObject);
}