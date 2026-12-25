using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ShiGuangNotes.Services;

public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _autoStartItem;
    private readonly Icon _icon;
    private readonly TrayBridgeWindow _bridge;
    private readonly System.Windows.Forms.Timer _iconWatchTimer;
    private bool _wantsVisible;
    private bool _disposed;
    private bool _loggedRetry;
    private int _retryCount;

    private static readonly FieldInfo? NotifyWindowField =
        typeof(NotifyIcon).GetField("_window", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? NotifyIdField =
        typeof(NotifyIcon).GetField("_id", BindingFlags.Instance | BindingFlags.NonPublic);

    public TrayService()
    {
        _icon = LoadAppIcon();
        _notifyIcon = new NotifyIcon
        {
            Icon = _icon,
            Text = "拾光便签 — 把重要的事留在眼前",
            Visible = false,
        };

        // 监听 Explorer 重建任务栏的广播（例如重启资源管理器），收到后重新注册托盘图标。
        _bridge = new TrayBridgeWindow();
        _bridge.TaskbarCreated += OnTaskbarCreated;

        _iconWatchTimer = new System.Windows.Forms.Timer { Interval = 800 };
        _iconWatchTimer.Tick += (_, _) => EnsureIconRegistered();

        var menu = new ContextMenuStrip
        {
            Font = new Font("Microsoft YaHei UI", 9F),
            ShowImageMargin = false,
            Padding = new Padding(4),
        };

        var newItem = new ToolStripMenuItem("新建便签\tCtrl+Alt+N");
        newItem.Click += (_, _) => App.Instance.CreateNewNote();

        var managerItem = new ToolStripMenuItem("便签中心\tCtrl+Alt+M");
        managerItem.Click += (_, _) => App.Instance.ShowManager();

        var showAllItem = new ToolStripMenuItem("显示全部便签");
        showAllItem.Click += (_, _) => App.Instance.ShowAllNotes();

        _autoStartItem = new ToolStripMenuItem("开机自启")
        {
            CheckOnClick = false,
        };
        _autoStartItem.Click += (_, _) => App.Instance.ToggleAutoStartFromTray();

        var exitItem = new ToolStripMenuItem("退出拾光便签");
        exitItem.Click += (_, _) => App.Instance.ExitApp();

        menu.Items.Add(newItem);
        menu.Items.Add(managerItem);
        menu.Items.Add(showAllItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_autoStartItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);
        _notifyIcon.ContextMenuStrip = menu;

        _notifyIcon.DoubleClick += (_, _) => App.Instance.ShowManager();
        _notifyIcon.BalloonTipClicked += (_, _) => App.Instance.OpenLastNotifiedNote();
    }

    public void Show(bool autoStartChecked)
    {
        _wantsVisible = true;
        _retryCount = 0;
        _loggedRetry = false;
        UpdateAutoStartChecked(autoStartChecked);
        try
        {
            _notifyIcon.Visible = true;
        }
        catch (Exception ex)
        {
            if (!_loggedRetry)
            {
                _loggedRetry = true;
                DataService.LogError("显示托盘图标失败，将自动重试", ex);
            }
        }

        // 开机自启时 Explorer 任务栏可能尚未就绪，首次 NIM_ADD 会静默失败；
        // 用定时器确认图标确实注册成功，失败则重新发送 NIM_ADD，而不是只把 Visible 置为 true。
        if (!IsIconInTray())
        {
            _iconWatchTimer.Interval = 800;
            _iconWatchTimer.Start();
        }
    }

    private void OnTaskbarCreated()
    {
        if (_disposed || !_wantsVisible) return;
        _retryCount = 0;
        try
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Visible = true;
        }
        catch (Exception ex)
        {
            DataService.LogError("任务栏重建后恢复托盘图标失败", ex);
        }

        if (!IsIconInTray())
        {
            _iconWatchTimer.Interval = 800;
            _iconWatchTimer.Start();
        }
    }

    private void EnsureIconRegistered()
    {
        if (_disposed || !_wantsVisible)
        {
            _iconWatchTimer.Stop();
            return;
        }

        if (IsIconInTray())
        {
            _iconWatchTimer.Stop();
            _loggedRetry = false;
            return;
        }

        try
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Visible = true;
        }
        catch (Exception ex)
        {
            if (!_loggedRetry)
            {
                _loggedRetry = true;
                DataService.LogError("重试显示托盘图标失败", ex);
            }
        }

        _retryCount++;
        if (IsIconInTray())
        {
            _iconWatchTimer.Stop();
            _loggedRetry = false;
            return;
        }

        // 前 20 次约每 0.8 秒重试一次；之后放慢到每 5 秒一次，避免长期占用 CPU。
        if (_retryCount > 20 && _iconWatchTimer.Interval != 5000)
        {
            _iconWatchTimer.Interval = 5000;
        }
    }

    private bool IsIconInTray()
    {
        try
        {
            if (NotifyWindowField?.GetValue(_notifyIcon) is not NativeWindow window) return true;
            var hwnd = window.Handle;
            if (hwnd == IntPtr.Zero) return false;
            var idValue = NotifyIdField?.GetValue(_notifyIcon);
            if (idValue == null) return true;

            var identifier = new NotifyIconIdentifier
            {
                cbSize = (uint)Marshal.SizeOf<NotifyIconIdentifier>(),
                hWnd = hwnd,
                uID = Convert.ToUInt32(idValue),
                guidItem = Guid.Empty,
            };
            return Shell_NotifyIconGetRect(ref identifier, out _) == 0;
        }
        catch
        {
            // 无法探测时按已注册处理，避免图标反复闪烁。
            return true;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyIconIdentifier
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("shell32.dll")]
    private static extern int Shell_NotifyIconGetRect(ref NotifyIconIdentifier identifier, out NativeRect rect);

    /// <summary>隐藏的顶层窗口，用于接收 Explorer 广播的 TaskbarCreated 消息。</summary>
    private sealed class TrayBridgeWindow : NativeWindow, IDisposable
    {
        private static readonly uint TaskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
        public event Action? TaskbarCreated;

        public TrayBridgeWindow()
        {
            var cp = new CreateParams
            {
                Caption = "ShiGuangNotes.TrayBridge",
                Style = 0,
                ExStyle = 0,
                X = 0,
                Y = 0,
                Width = 0,
                Height = 0,
                Parent = IntPtr.Zero,
            };
            CreateHandle(cp);
        }

        protected override void WndProc(ref Message m)
        {
            if ((uint)m.Msg == TaskbarCreatedMessage)
            {
                try { TaskbarCreated?.Invoke(); }
                catch { /* 托盘恢复失败不能影响消息循环。 */ }
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            DestroyHandle();
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessage(string lpString);
    }

    public void UpdateAutoStartChecked(bool value)
    {
        _autoStartItem.Checked = value;
    }

    public void ShowBalloon(string title, string text, ToolTipIcon icon = ToolTipIcon.Info)
    {
        try
        {
            _notifyIcon.ShowBalloonTip(5000, title, text, icon);
        }
        catch
        {
            // 系统可能禁用气泡提示，不能因此影响主流程。
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _wantsVisible = false;
        _iconWatchTimer.Stop();
        _iconWatchTimer.Dispose();
        _bridge.TaskbarCreated -= OnTaskbarCreated;
        _bridge.Dispose();
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _icon.Dispose();
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(path))
            {
                var extracted = Icon.ExtractAssociatedIcon(path);
                if (extracted != null) return extracted;
            }
        }
        catch
        {
            // 取不到时退回系统默认图标。
        }
        return (Icon)SystemIcons.Application.Clone();
    }
}