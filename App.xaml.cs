using System.IO;
using System.Windows;
using System.Windows.Threading;
using ShiGuangNotes.Models;
using ShiGuangNotes.Services;
using ShiGuangNotes.Windows;
using WinForms = System.Windows.Forms;

namespace ShiGuangNotes;

public partial class App : Application
{
    // 可选实例后缀仅用于自动化测试/便携多开验证；正常启动时保持默认单实例。
    public static string InstanceSuffix { get; } = CreateInstanceSuffix();
    private static readonly string MutexName = "ShiGuangNotes.SingleInstance.v1" + InstanceSuffix;
    private static readonly string WakeEventName = "ShiGuangNotes.ShowManager.v1" + InstanceSuffix;

    private static string CreateInstanceSuffix()
    {
        var suffix = Environment.GetEnvironmentVariable("SHIGUANG_INSTANCE_SUFFIX")?.Trim();
        return string.IsNullOrEmpty(suffix) ? string.Empty : "." + suffix;
    }

    private Mutex? _instanceMutex;
    private EventWaitHandle? _wakeEvent;
    private RegisteredWaitHandle? _wakeRegistration;
    private DataService _dataService = null!;
    private DispatcherTimer _saveTimer = null!;
    private TrayService? _tray;
    private HotkeyService? _hotkeys;
    private readonly Dictionary<string, NoteWindow> _noteWindows = new();
    private ManagerWindow? _manager;
    private bool _isExiting;
    private bool _saveTimerReady;
    private bool _trayHintShown;

    public static App Instance => (App)Current;

    public List<NoteModel> Notes { get; private set; } = new();
    public AppSettings Settings { get; private set; } = new();
    public bool IsExitingApp => _isExiting;
    public string? LastNotifiedNoteId { get; private set; }

    public event Action? DataSaved;
    public event Action<string>? DataSaveFailed;
    public event Action? EdgeDockSettingChanged;

    protected override void OnStartup(StartupEventArgs e)
    {
        // 必须在创建任何窗口之前决定渲染模式：Win10 及更早系统统一改用软件渲染，避开旧显卡驱动导致的 WPF 渲染崩溃。
        SystemCompat.Initialize();
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) DataService.LogError("未处理的后台异常", ex);
        };

        if (SystemCompat.IsBelowRuntimeMinimum)
        {
            DataService.LogCompatInfo();
            try
            {
                MessageBox.Show(
                    $"当前系统为 {SystemCompat.OsDisplayName}（{SystemCompat.OsVersion}）。\n\n" +
                    "拾光便签需要 Windows 10 1607（内部版本 14393）或更高版本。\n" +
                    "Windows 7 / 8 / 8.1 以及更早的 Windows 10 无法运行当前版本，请先升级系统。",
                    "拾光便签 · 系统版本不兼容",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            catch
            {
                // 极端精简系统可能没有消息框组件，直接退出。
            }
            Shutdown();
            return;
        }

        DataService.LogCompatInfo();

        try
        {
            _instanceMutex = new Mutex(true, MutexName, out var createdNew);
            if (!createdNew)
            {
                try
                {
                    using var wake = EventWaitHandle.OpenExisting(WakeEventName);
                    wake.Set();
                }
                catch
                {
                    // 第一个实例可能仍在启动中。
                }
                Shutdown();
                return;
            }
        }
        catch (Exception ex)
        {
            DataService.LogError("创建单实例锁失败", ex);
        }

        try
        {
            _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
            _wakeRegistration = ThreadPool.RegisterWaitForSingleObject(
                _wakeEvent,
                (_, _) => Dispatcher.BeginInvoke(new Action(ShowManager)),
                null,
                Timeout.Infinite,
                executeOnlyOnce: false);
        }
        catch (Exception ex)
        {
            DataService.LogError("注册单实例唤醒事件失败", ex);
        }

        _dataService = new DataService();
        LoadResult load;
        try
        {
            load = _dataService.Load();
        }
        catch (Exception ex)
        {
            // 程序放在只读目录、受控目录或旧系统权限异常时，退化为临时数据继续启动，避免直接崩溃。
            DataService.LogError("加载便签数据失败，已使用临时数据启动", ex);
            load = new LoadResult
            {
                Settings = new AppSettings { AutoStart = true, IsFirstRun = true },
                IsFresh = true,
                HadCorruptFile = false,
            };
        }
        Notes = load.Notes;
        Settings = load.Settings;

        var firstRun = Settings.IsFirstRun || load.HadCorruptFile;
        if (load.IsFresh)
        {
            Notes.Add(DataService.CreateWelcomeNote());
            firstRun = true;
        }

        _saveTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(650),
        };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveNow();
        };
        _saveTimerReady = true;

        try
        {
            StartupManager.SetEnabled(Settings.AutoStart);
        }
        catch (Exception ex)
        {
            DataService.LogError("更新开机自启项失败", ex);
        }

        Settings.IsFirstRun = false;
        try
        {
            _dataService.SaveSettings(Settings);
            if (load.IsFresh) _dataService.SaveNotes(Notes);
        }
        catch (Exception ex)
        {
            DataService.LogError("初始化数据保存失败", ex);
        }

        try
        {
            _hotkeys = new HotkeyService();
            _hotkeys.HotkeyPressed += OnGlobalHotkey;
            _hotkeys.RegisterNewNote();
            _hotkeys.RegisterManager();
        }
        catch (Exception ex)
        {
            DataService.LogError("注册全局快捷键失败", ex);
        }

        try
        {
            _tray = new TrayService();
        }
        catch (Exception ex)
        {
            DataService.LogError("创建托盘图标失败", ex);
        }

        ProcessStartupCountdowns();
        try
        {
            _tray?.Show(Settings.AutoStart);
        }
        catch (Exception ex)
        {
            DataService.LogError("显示托盘图标失败", ex);
        }

        var failedStartupWindows = 0;
        foreach (var note in Notes.Where(n => !n.IsDeleted && n.IsOpen).OrderBy(n => n.CreatedAt).ToList())
        {
            if (ShowNote(note, activate: false, focusEditor: false, persist: false) == null)
            {
                failedStartupWindows++;
            }
        }

        if (failedStartupWindows > 0 && _noteWindows.Count == 0)
        {
            try
            {
                MessageBox.Show(
                    "便签窗口未能正常显示，程序已启用兼容模式继续运行。\n" +
                    "请查看程序目录下 Data\\error.log 与 Data\\compat.log 了解详情。",
                    "拾光便签 · 兼容模式",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            catch
            {
                // 提示框失败不影响托盘与后续操作。
            }
        }

        ScheduleSave();

        if (firstRun)
        {
            var balloonTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            balloonTimer.Tick += (_, _) =>
            {
                balloonTimer.Stop();
                _tray?.ShowBalloon("拾光便签已启动", "右键托盘图标可以新建便签、打开便签中心或退出程序。");
            };
            balloonTimer.Start();
        }
    }

    private void OnGlobalHotkey(int id)
    {
        if (id == HotkeyService.HotkeyNewNote)
        {
            CreateNewNote();
        }
        else if (id == HotkeyService.HotkeyManager)
        {
            var manager = _manager;
            if (manager is { IsVisible: true } && manager.IsActive)
            {
                manager.HideManager();
            }
            else
            {
                ShowManager();
            }
        }
    }

    private void ProcessStartupCountdowns()
    {
        var now = DateTimeOffset.Now;
        var changed = false;
        foreach (var note in Notes.Where(n => !n.IsDeleted && n.CountdownTarget.HasValue && !n.CountdownNotified))
        {
            var target = note.CountdownTarget!.Value;
            if (target > now) continue;

            note.CountdownNotified = true;
            changed = true;
            if (now - target <= TimeSpan.FromMinutes(15))
            {
                NotifyCountdown(note);
            }
        }

        if (changed) ScheduleSave();
    }

    public void ScheduleSave()
    {
        if (!_saveTimerReady || _isExiting) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void SaveNow()
    {
        if (!_saveTimerReady) return;
        _saveTimer.Stop();
        try
        {
            _dataService.SaveNotes(Notes);
            DataSaved?.Invoke();
            _manager?.RefreshView();
        }
        catch (Exception ex)
        {
            DataService.LogError("保存便签数据失败", ex);
            DataSaveFailed?.Invoke(ex.Message);
        }
    }

    private void SaveSettingsSafe()
    {
        try
        {
            _dataService.SaveSettings(Settings);
        }
        catch (Exception ex)
        {
            DataService.LogError("保存设置失败", ex);
        }
    }

    public (double Left, double Top) GetNewNotePosition(double width, double height, NoteModel? relativeTo = null)
    {
        var area = SystemParameters.WorkArea;
        width = Math.Max(260, width);
        height = Math.Max(180, height);

        double left;
        double top;
        if (relativeTo?.WindowLeft is double relLeft && relativeTo.WindowTop is double relTop)
        {
            left = relLeft + 28;
            top = relTop + 26;
        }
        else
        {
            // 当前便签已计入 Notes，因此第一张便签从 0 号位置开始。
            var openCount = Math.Max(1, Notes.Count(n => !n.IsDeleted && n.IsOpen));
            var offset = ((openCount - 1) % 5) * 26;
            left = area.Right - width - 32 - offset;
            top = area.Top + 30 + offset;
        }

        var minLeft = area.Left + 8;
        var maxLeft = Math.Max(minLeft, area.Right - width - 8);
        var minTop = area.Top + 8;
        var maxTop = Math.Max(minTop, area.Bottom - height - 8);
        return (Math.Clamp(left, minLeft, maxLeft), Math.Clamp(top, minTop, maxTop));
    }

    public NoteWindow? ShowNote(NoteModel note, bool activate = true, bool focusEditor = false, bool persist = true)
    {
        if (note.IsDeleted) return null;

        if (_noteWindows.TryGetValue(note.Id, out var existing))
        {
            note.IsOpen = true;
            if (!existing.IsVisible) existing.Show();
            existing.Topmost = note.IsAlwaysOnTop;
            if (activate)
            {
                if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
                existing.Activate();
                existing.RevealFromDockForActivation();
            }
            if (focusEditor) existing.FocusBody();
            if (persist)
            {
                ScheduleSave();
                _manager?.RefreshView();
            }
            return existing;
        }

        note.IsOpen = true;
        NoteWindow? window = null;
        try
        {
            window = new NoteWindow(note);
            _noteWindows[note.Id] = window;
            var createdWindow = window;
            window.Closed += (_, _) =>
            {
                if (_noteWindows.TryGetValue(note.Id, out var current) && ReferenceEquals(current, createdWindow))
                {
                    _noteWindows.Remove(note.Id);
                }
            };
            window.Show();
            if (activate)
            {
                window.Activate();
                window.RevealFromDockForActivation();
            }
            if (focusEditor) window.FocusBody();
        }
        catch (Exception ex)
        {
            DataService.LogError("创建便签窗口失败", ex);
            _noteWindows.Remove(note.Id);
            note.IsOpen = false;
            try { window?.CloseForGood(); } catch { /* 忽略清理失败。 */ }
            return null;
        }

        if (persist)
        {
            ScheduleSave();
            _manager?.RefreshView();
        }
        return window;
    }

    private void CloseNoteWindow(NoteModel note)
    {
        if (_noteWindows.TryGetValue(note.Id, out var window))
        {
            _noteWindows.Remove(note.Id);
            window.CloseForGood();
        }
    }

    public NoteModel CreateNewNote(NoteModel? template = null)
    {
        var now = DateTimeOffset.Now;
        NoteModel note;
        if (template != null)
        {
            var baseTitle = string.IsNullOrWhiteSpace(template.Title) ? "无标题便签" : template.Title.Trim();
            note = template.CloneAsNew(baseTitle + " 副本");
        }
        else
        {
            note = new NoteModel
            {
                CreatedAt = now,
                UpdatedAt = now,
                ThemeId = "warm",
                IsOpen = true,
            };
        }

        note.IsOpen = true;
        Notes.Add(note);

        var (left, top) = GetNewNotePosition(note.WindowWidth, note.WindowHeight, template);
        note.WindowLeft = left;
        note.WindowTop = top;

        ShowNote(note, activate: true, focusEditor: template == null, persist: false);
        ScheduleSave();
        _manager?.RefreshView();
        return note;
    }

    public void OnNoteVisibilityChanged()
    {
        ScheduleSave();
        _manager?.RefreshView();
        NotifyHiddenToTrayIfNeeded();
    }

    private void NotifyHiddenToTrayIfNeeded()
    {
        if (_isExiting || _trayHintShown) return;
        var hasVisibleNote = _noteWindows.Values.Any(w => w.IsVisible);
        if (hasVisibleNote || _manager?.IsVisible == true) return;

        _trayHintShown = true;
        _tray?.ShowBalloon("拾光便签已隐藏在托盘", "双击右下角托盘图标（可能在 ^ 中）即可重新打开便签中心。");
    }

    public void MoveToTrash(NoteModel note)
    {
        note.IsDeleted = true;
        note.DeletedAt = DateTimeOffset.Now;
        note.IsOpen = false;
        note.UpdatedAt = DateTimeOffset.Now;
        CloseNoteWindow(note);
        ScheduleSave();
        _manager?.RefreshView();
        _manager?.ShowToast("已移入回收站，可在便签中心恢复");
    }

    public void RestoreNote(NoteModel note)
    {
        note.IsDeleted = false;
        note.DeletedAt = null;
        note.IsOpen = true;
        note.UpdatedAt = DateTimeOffset.Now;
        ShowNote(note, activate: true, persist: false);
        ScheduleSave();
        _manager?.RefreshView();
        _manager?.ShowToast("便签已恢复");
    }

    public void DeletePermanently(NoteModel note)
    {
        CloseNoteWindow(note);
        Notes.Remove(note);
        ScheduleSave();
        _manager?.RefreshView();
    }

    public void EmptyTrash()
    {
        foreach (var note in Notes.Where(n => n.IsDeleted).ToList())
        {
            CloseNoteWindow(note);
        }
        Notes.RemoveAll(n => n.IsDeleted);
        ScheduleSave();
        _manager?.RefreshView();
    }

    public int ShowAllNotes()
    {
        var notes = Notes.Where(n => !n.IsDeleted)
            .OrderBy(n => n.CreatedAt)
            .ToList();
        NoteWindow? last = null;
        foreach (var note in notes)
        {
            last = ShowNote(note, activate: false, persist: false);
        }
        if (last != null)
        {
            last.RevealFromDockForActivation();
            last.Activate();
        }
        ScheduleSave();
        _manager?.RefreshView();
        return notes.Count;
    }

    public void HandleCountdownExpired(NoteModel note)
    {
        if (note.CountdownNotified) return;
        note.CountdownNotified = true;
        NotifyCountdown(note);
        ScheduleSave();
        _manager?.RefreshView();
    }

    private void NotifyCountdown(NoteModel note)
    {
        LastNotifiedNoteId = note.Id;
        var title = note.DisplayTitle;
        var name = note.DisplayCountdownName;
        _tray?.ShowBalloon("倒计时到点", $"「{name}」的时间到了 — {title}", WinForms.ToolTipIcon.Info);
        try
        {
            System.Media.SystemSounds.Asterisk.Play();
        }
        catch
        {
            // 提示音可选，失败时忽略。
        }
    }

    public void OpenLastNotifiedNote()
    {
        if (string.IsNullOrWhiteSpace(LastNotifiedNoteId)) return;
        var note = Notes.FirstOrDefault(n => n.Id == LastNotifiedNoteId);
        if (note == null || note.IsDeleted) return;
        ShowNote(note, activate: true);
    }

    public void ShowManager()
    {
        try
        {
            if (_manager == null)
            {
                _manager = new ManagerWindow();
            }
            _manager.Show();
            if (_manager.WindowState == WindowState.Minimized) _manager.WindowState = WindowState.Normal;
            _manager.Activate();
            _manager.RefreshView();
        }
        catch (Exception ex)
        {
            DataService.LogError("打开便签中心失败", ex);
            _manager = null;
            _tray?.ShowBalloon("便签中心打开失败", "请查看程序目录下 Data\\error.log 了解详情。", WinForms.ToolTipIcon.Warning);
        }
    }

    public void OnManagerHidden()
    {
        if (_manager != null && _manager.IsVisible) _manager.RefreshView();
        NotifyHiddenToTrayIfNeeded();
    }

    public bool SetAutoStart(bool enabled)
    {
        try
        {
            StartupManager.SetEnabled(enabled);
            Settings.AutoStart = enabled;
            SaveSettingsSafe();
            _tray?.UpdateAutoStartChecked(enabled);
            _manager?.RefreshView();
            return true;
        }
        catch (Exception ex)
        {
            DataService.LogError("设置开机自启失败", ex);
            return false;
        }
    }

    public void ToggleAutoStartFromTray()
    {
        var target = !Settings.AutoStart;
        if (!SetAutoStart(target))
        {
            _tray?.ShowBalloon("开机自启设置失败", "无法写入系统启动项，请检查安全软件设置。", WinForms.ToolTipIcon.Warning);
        }
    }

    public bool SetEdgeDockEnabled(bool enabled)
    {
        if (Settings.EdgeDockEnabled == enabled) return true;
        Settings.EdgeDockEnabled = enabled;
        SaveSettingsSafe();
        EdgeDockSettingChanged?.Invoke();
        return true;
    }

    public void ExportBackup(string path)
    {
        SaveNow();
        DataService.ExportBackup(path, Notes);
    }

    public int ImportBackup(string path)
    {
        var imported = DataService.ImportBackup(path);
        Notes.AddRange(imported);
        SaveNow();
        _manager?.RefreshView();
        return imported.Count;
    }

    public void ExitApp()
    {
        if (_isExiting) return;
        _isExiting = true;
        SaveNow();
        SaveSettingsSafe();

        _hotkeys?.Dispose();
        _hotkeys = null;

        _tray?.Dispose();
        _tray = null;

        foreach (var window in _noteWindows.Values.ToList())
        {
            window.CloseForGood();
        }
        _noteWindows.Clear();
        _manager?.CloseForGood();
        _manager = null;

        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _isExiting = true;
        try
        {
            _saveTimer?.Stop();
            _dataService.SaveNotes(Notes);
            _dataService.SaveSettings(Settings);
        }
        catch (Exception ex)
        {
            DataService.LogError("系统注销前保存失败", ex);
        }
        _tray?.Dispose();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _wakeRegistration?.Unregister(null);
            _wakeEvent?.Dispose();
            if (_instanceMutex != null)
            {
                try { _instanceMutex.ReleaseMutex(); } catch { /* 互斥锁不属于当前线程时忽略。 */ }
                _instanceMutex.Dispose();
            }
        }
        catch
        {
            // 忽略退出清理时的异常。
        }
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        DataService.LogError("未处理的界面异常", e.Exception);
        e.Handled = true;
        _tray?.ShowBalloon("拾光便签遇到了一点问题", "已记录错误日志，其他操作可以继续使用。", WinForms.ToolTipIcon.Warning);
    }
}