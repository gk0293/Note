using System.IO;
using Microsoft.Win32;

namespace ShiGuangNotes.Services;

public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    // 正式实例写 ShiGuangNotes；带调试/测试后缀的实例使用独立值名，避免误改正式开机自启项。
    private static string ValueName => "ShiGuangNotes" + App.InstanceSuffix;

    public static string? ExecutablePath
    {
        get
        {
            var processPath = Environment.ProcessPath;
            // 通过 dotnet ShiGuangNotes.dll 启动（开发调试）时，自启项仍应指向应用自身的 exe。
            if (!string.IsNullOrWhiteSpace(processPath) &&
                Path.GetFileName(processPath).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                var appHost = Path.Combine(AppContext.BaseDirectory, "ShiGuangNotes.exe");
                if (File.Exists(appHost)) return appHost;
            }
            return processPath;
        }
    }

    public static void SetEnabled(bool enabled)
    {
        var exePath = ExecutablePath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            throw new InvalidOperationException("无法确定程序路径。");
        }

        var desired = $"\"{exePath}\"";
        // 启动时若自启项已经指向当前程序，就不再申请写权限，避免在受限目录运行时误报失败。
        try
        {
            using var readKey = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var current = readKey?.GetValue(ValueName) as string;
            if (enabled && string.Equals(current, desired, StringComparison.OrdinalIgnoreCase)) return;
            if (!enabled && string.IsNullOrEmpty(current)) return;
        }
        catch
        {
            // 读取失败时继续尝试正常写入流程。
        }

        using var key = OpenRunKeyWritable();

        if (enabled)
        {
            key.SetValue(ValueName, desired, RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    private static RegistryKey OpenRunKeyWritable()
    {
        // 优先以“可写”方式打开已存在的 Run 键；部分受控环境下对已存在键调用 CreateSubKey 会返回拒绝访问。
        try
        {
            var existing = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (existing != null) return existing;
        }
        catch
        {
            // 打开失败时再退回 CreateSubKey 流程。
        }

        return Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
            ?? throw new InvalidOperationException("无法打开系统启动项。");
    }

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }
}