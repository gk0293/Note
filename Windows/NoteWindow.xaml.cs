using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using ShiGuangNotes.Models;
using ShiGuangNotes.Services;
using Drawing = System.Drawing;
using Path = System.IO.Path;
using WinForms = System.Windows.Forms;

namespace ShiGuangNotes.Windows;

public partial class NoteWindow : Window
{
    private readonly NoteModel _note;
    private readonly DispatcherTimer _countdownTimer;
    private readonly DispatcherTimer _dockTimer;
    private readonly DispatcherTimer _dockAnimTimer;
    private readonly DispatcherTimer _clickThroughTimer;
    private readonly Dictionary<string, TextBox> _taskBoxes = new();
    private readonly Dictionary<string, CheckBox> _taskChecks = new();
    private readonly Dictionary<string, TextBlock> _sectionCountTexts = new();
    private readonly Dictionary<string, Border> _themeSwatches = new();
    private Button? _showBodyButton;

    private const double DockPeekSize = 10;
    private const double DockHandleLength = 72;
    private const double DockSnapDistance = 12;
    private const double DockAutoHideDelayMs = 550;
    private const int DockAnimationMs = 180;
    private const double DockKeyboardHoldMs = 1800;

    private NoteTheme _theme = NoteThemes.All[0];
    private bool _isInitializing = true;
    private bool _isLoaded;
    private bool _allowClose;
    private bool _drawerOpen;
    private bool _suppressDrawerEvents;
    private bool _clickThroughActive;
    private bool _windowClickThroughApplied;
    private bool _forceBodyVisible;
    private bool _lastBodyEmpty = true;
    private string? _pendingFocusTaskId;

    private string _dockEdge = NoteModel.DockNone;
    private bool _dockExpanded;
    private bool _isDockAnimating;
    private bool _isHeaderDragging;
    private Drawing.Rectangle _dockWorkAreaPx;
    private double _dockWorkLeft;
    private double _dockWorkTop;
    private double _dockWorkWidth;
    private double _dockWorkHeight;
    private double _dockExpandedLeft;
    private double _dockExpandedTop;
    private double _preDockLeft;
    private double _preDockTop;
    private bool _preDockCaptured;
    private double _dragStartLeft;
    private double _dragStartTop;
    private bool _dragStartWasDocked;
    private DateTime? _dockLeaveSince;
    private DateTime _lastKeyboardActivityAt = DateTime.MinValue;
    private DateTime _dockAnimStart;
    private double _dockAnimFrom;
    private double _dockAnimTo;
    private bool _dockAnimExpand;

    public NoteWindow(NoteModel note)
    {
        _note = note;
        InitializeComponent();

        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = Math.Clamp(_note.WindowWidth, 260, 1100);
        Height = Math.Clamp(_note.WindowHeight, 180, 1300);
        PositionWindow();
        Topmost = _note.IsAlwaysOnTop;
        Title = _note.DisplayTitle;

        TitleBox.Text = _note.Title;
        BodyBox.Text = _note.Content;
        _isInitializing = false;

        BuildThemeSwatches();
        ApplyTheme();
        ApplyFontSize();

        CreatedText.ToolTip = "创建时间：" + _note.CreatedAt.ToLocalTime().ToString("yyyy年M月d日 HH:mm:ss");
        SaveStatusText.ToolTip = BuildUpdatedTooltip();
        UpdatePinVisual();
        UpdatePlaceholders();
        UpdateCountdownCardMode();
        RebuildChecklist();
        UpdateResponsiveChrome(Width);

        _countdownTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(250),
        };
        _countdownTimer.Tick += (_, _) => OnCountdownTick();
        _countdownTimer.Start();

        _dockTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(45),
        };
        _dockTimer.Tick += (_, _) => OnDockTimerTick();

        _dockAnimTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(15),
        };
        _dockAnimTimer.Tick += (_, _) => OnDockAnimTick();

        _clickThroughTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(25),
        };
        _clickThroughTimer.Tick += (_, _) => OnClickThroughTimerTick(null, EventArgs.Empty);

        Loaded += OnWindowLoaded;
        IsVisibleChanged += OnWindowIsVisibleChanged;
        LocationChanged += OnWindowLocationChanged;
        SizeChanged += OnWindowSizeChanged;
        Closing += OnWindowClosing;
        Closed += OnWindowClosed;

        App.Instance.DataSaved += OnAppDataSaved;
        App.Instance.DataSaveFailed += OnAppDataSaveFailed;
        App.Instance.EdgeDockSettingChanged += OnEdgeDockSettingChanged;
    }

    private void PositionWindow()
    {
        if (_note.WindowLeft is double left && _note.WindowTop is double top &&
            IsWindowVisibleOnScreen(left, top, Width, Height))
        {
            Left = left;
            Top = top;
            return;
        }

        var (newLeft, newTop) = App.Instance.GetNewNotePosition(Width, Height);
        _note.WindowLeft = newLeft;
        _note.WindowTop = newTop;
        Left = newLeft;
        Top = newTop;
    }

    private static bool IsWindowVisibleOnScreen(double left, double top, double width, double height)
    {
        var vsLeft = SystemParameters.VirtualScreenLeft;
        var vsTop = SystemParameters.VirtualScreenTop;
        var vsRight = vsLeft + SystemParameters.VirtualScreenWidth;
        var vsBottom = vsTop + SystemParameters.VirtualScreenHeight;

        var overlapX = Math.Min(left + width, vsRight) - Math.Max(left, vsLeft);
        var overlapY = Math.Min(top + height, vsBottom) - Math.Max(top, vsTop);
        return overlapX >= 120 && overlapY >= 100;
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = true;
        CheckRecurringResets(DateTimeOffset.Now);
        UpdateResponsiveChrome(ActualWidth);
        UpdateEditorLayout();
        UpdatePlaceholders();
        UpdateCountdownVisual();
        InitializeDockOnLoad();
        RefreshClickThroughState();
    }

    private void OnWindowLocationChanged(object? sender, EventArgs e)
    {
        if (!_isLoaded || _allowClose) return;
        if (_dockEdge != NoteModel.DockNone) return;
        _note.WindowLeft = Left;
        _note.WindowTop = Top;
        App.Instance.ScheduleSave();
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_isLoaded || _allowClose) return;
        if (ActualWidth < 100 || ActualHeight < 100) return;
        _note.WindowWidth = ActualWidth;
        _note.WindowHeight = ActualHeight;
        UpdateResponsiveChrome(ActualWidth);
        if (_dockEdge != NoteModel.DockNone)
        {
            RecalculateDockExpandedPosition();
            if (_dockExpanded && !_isDockAnimating)
            {
                Left = _dockExpandedLeft;
                Top = _dockExpandedTop;
            }
        }
        App.Instance.ScheduleSave();
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose) return;
        e.Cancel = true;
        if (!IsVisible) return;
        PrepareDockForHide();
        _note.IsOpen = false;
        Hide();
        App.Instance.OnNoteVisibilityChanged();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _countdownTimer.Stop();
        _dockTimer.Stop();
        _dockAnimTimer.Stop();
        _clickThroughTimer.Stop();
        App.Instance.DataSaved -= OnAppDataSaved;
        App.Instance.DataSaveFailed -= OnAppDataSaveFailed;
        App.Instance.EdgeDockSettingChanged -= OnEdgeDockSettingChanged;
        _taskBoxes.Clear();
    }

    public void CloseForGood()
    {
        if (_allowClose) return;
        _allowClose = true;
        _countdownTimer.Stop();
        Close();
    }

    public void HideNote()
    {
        if (!IsVisible) return;
        PrepareDockForHide();
        _note.IsOpen = false;
        Hide();
        App.Instance.OnNoteVisibilityChanged();
    }

    public void RevealFromDockForActivation()
    {
        if (_dockEdge == NoteModel.DockNone || !IsDockActive()) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (!IsVisible || !_isLoaded || _dockEdge == NoteModel.DockNone || !IsDockActive()) return;
            if (_isDockAnimating) StopDockAnimation();
            if (!_dockExpanded) RevealDock(animate: true);
            StartDockTimer();
        }));
    }

    public void FocusBody()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!IsVisible) return;
            if (_dockEdge != NoteModel.DockNone && IsDockActive() && !_dockExpanded)
            {
                StopDockAnimation();
                RevealDock(animate: false);
            }
            RefreshClickThroughState();
            if (_clickThroughActive) return;
            BodyBox.Focus();
            BodyBox.CaretIndex = BodyBox.Text.Length;
        }));
    }

    // ---------------------------------------------------------------- 主题与画刷

    private void SetBrush(string key, Color color)
    {
        Resources[key] = new SolidColorBrush(color);
    }

    private static Color WithAlpha(Color color, double alpha)
    {
        return Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), color.R, color.G, color.B);
    }

    private static Color Blend(Color a, Color b, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return Color.FromArgb(
            255,
            (byte)Math.Round(a.R + (b.R - a.R) * amount),
            (byte)Math.Round(a.G + (b.G - a.G) * amount),
            (byte)Math.Round(a.B + (b.B - a.B) * amount));
    }

    private static DrawingBrush CreatePreviewBackdrop(NoteTheme theme)
    {
        var baseColor = Blend(theme.Surface, theme.Text, 0.04);
        var tileColor = Blend(theme.Surface, theme.Text, 0.10);
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(baseColor), null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        var tileBrush = new SolidColorBrush(tileColor);
        group.Children.Add(new GeometryDrawing(tileBrush, null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
        group.Children.Add(new GeometryDrawing(tileBrush, null, new RectangleGeometry(new Rect(8, 8, 8, 8))));
        return new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 16, 16),
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.None,
        };
    }

    private void ApplyTheme()
    {
        _theme = NoteThemes.Get(_note.ThemeId);
        double bgA = Math.Clamp(_note.BackgroundOpacity / 100.0, 0, 1);
        double txA = Math.Clamp(_note.TextOpacity / 100.0, 0, 1);

        SetBrush("CardBgBrush", WithAlpha(_theme.Bg, bgA));
        SetBrush("SurfaceBrush", WithAlpha(_theme.Surface, bgA));
        SetBrush("CardBorderBrush", WithAlpha(_theme.Border, Math.Max(bgA * 0.95, 0.16)));
        SetBrush("InkBrush", WithAlpha(_theme.Text, txA));
        SetBrush("MutedBrush", WithAlpha(_theme.Muted, txA));
        SetBrush("AccentBrush", WithAlpha(_theme.Accent, Math.Max(txA, 0.75)));
        SetBrush("AccentControlBrush", WithAlpha(_theme.Accent, Math.Max(txA, 0.84)));
        SetBrush("DividerBrush", WithAlpha(_theme.Border, Math.Max(bgA * 0.9, 0.20)));
        SetBrush("ControlInkBrush", WithAlpha(_theme.Text, 0.88));
        SetBrush("ControlHoverBrush", WithAlpha(_theme.Text, 0.08));
        SetBrush("ControlHoverStrongBrush", WithAlpha(_theme.Text, 0.14));
        SetBrush("PinActiveBgBrush", WithAlpha(_theme.Accent, 0.18));
        SetBrush("SelectionBrush", WithAlpha(_theme.Accent, 0.35));
        SetBrush("CheckBorderBrush", WithAlpha(_theme.Muted, Math.Max(txA * 0.75, 0.58)));
        SetBrush("ScrollThumbBrush", WithAlpha(_theme.Muted, Math.Max(txA * 0.55, 0.26)));

        // 设置抽屉与便签同步呈现背景 / 文字透明度，拖动滑块时无需返回即可看到效果；
        // 输入框、滑块和操作按钮保留最低可读对比度，避免调到 0% 后难以操作。
        var drawerSurfaceAlpha = Math.Max(bgA, 0.62);
        var drawerActionAlpha = Math.Max(txA, 0.68);
        SetBrush("DrawerBgBrush", WithAlpha(_theme.Bg, bgA));
        SetBrush("DrawerSurfaceBrush", WithAlpha(_theme.Surface, drawerSurfaceAlpha));
        SetBrush("DrawerHoverBrush", WithAlpha(Blend(_theme.Surface, _theme.Text, 0.07), Math.Max(drawerSurfaceAlpha, 0.70)));
        SetBrush("DrawerBorderBrush", WithAlpha(_theme.Border, Math.Max(bgA * 0.95, 0.16)));
        SetBrush("DrawerInkBrush", WithAlpha(_theme.Text, txA));
        SetBrush("DrawerMutedBrush", WithAlpha(_theme.Muted, txA));
        SetBrush("DrawerAccentBrush", WithAlpha(_theme.Accent, Math.Max(txA, 0.75)));
        SetBrush("DrawerOnAccentBrush", _theme.OnAccent);
        SetBrush("DrawerThumbFillBrush", _theme.Bg);
        SetBrush("DrawerSliderTrackBrush", Blend(_theme.Surface, _theme.Muted, 0.34));
        var drawerDanger = _theme.IsDark ? Color.FromRgb(0xFF, 0x9C, 0x8E) : Color.FromRgb(0xB3, 0x48, 0x3C);
        SetBrush("DrawerDangerBrush", WithAlpha(drawerDanger, drawerActionAlpha));
        Resources["DrawerPreviewBackdropBrush"] = CreatePreviewBackdrop(_theme);

        // 边缘停靠标签使用固定可读的强调色，不受便签透明度影响。
        SetBrush("DockTabBrush", WithAlpha(_theme.Accent, 0.92));
        SetBrush("DockTabBorderBrush", WithAlpha(_theme.OnAccent, 0.24));
        SetBrush("DockTabDotBrush", WithAlpha(_theme.OnAccent, 0.88));

        UpdatePinVisual();
        UpdateThemeSwatches();
    }

    private void BuildThemeSwatches()
    {
        ThemeSwatchesPanel.Children.Clear();
        _themeSwatches.Clear();

        foreach (var theme in NoteThemes.All)
        {
            var outer = new Border
            {
                Width = 36,
                Height = 36,
                CornerRadius = new CornerRadius(18),
                Margin = new Thickness(0, 0, 4, 4),
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = theme.Name,
            };

            var innerGrid = new Grid
            {
                Width = 28,
                Height = 28,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            innerGrid.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(theme.Bg),
                BorderBrush = new SolidColorBrush(theme.Border),
                BorderThickness = new Thickness(1),
            });
            innerGrid.Children.Add(new Ellipse
            {
                Width = 9,
                Height = 9,
                Fill = new SolidColorBrush(theme.Accent),
                Stroke = new SolidColorBrush(theme.Bg),
                StrokeThickness = 1.5,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 1.5, 1.5),
            });
            outer.Child = innerGrid;

            var swatchId = theme.Id;
            outer.MouseLeftButtonUp += (_, _) => SelectTheme(swatchId);
            _themeSwatches[theme.Id] = outer;
            ThemeSwatchesPanel.Children.Add(outer);
        }
    }

    private void UpdateThemeSwatches()
    {
        if (!Resources.Contains("DrawerInkBrush") || Resources["DrawerInkBrush"] is not Brush ringBrush) return;
        foreach (var pair in _themeSwatches)
        {
            pair.Value.BorderBrush = pair.Key == _theme.Id ? ringBrush : Brushes.Transparent;
        }
    }

    private void SelectTheme(string themeId)
    {
        if (string.Equals(_note.ThemeId, themeId, StringComparison.OrdinalIgnoreCase)) return;
        _note.ThemeId = themeId;
        ApplyTheme();
        MarkDirty();
    }

    // ---------------------------------------------------------------- 标题栏与窗口操作

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;

        _dragStartLeft = Left;
        _dragStartTop = Top;
        _dragStartWasDocked = _dockEdge != NoteModel.DockNone;
        _isHeaderDragging = true;
        _dockLeaveSince = null;
        try
        {
            DragMove();
        }
        catch
        {
            // 忽略拖动被打断的情况。
        }
        finally
        {
            _isHeaderDragging = false;
        }

        if (_allowClose || !_isLoaded) return;
        if (Math.Abs(Left - _dragStartLeft) < 0.5 && Math.Abs(Top - _dragStartTop) < 0.5) return;
        OnHeaderDragCompleted();
    }

    private void ResizeGrip_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (!_isLoaded) return;
        var docked = _dockEdge != NoteModel.DockNone;
        var workWidth = docked ? _dockWorkWidth : SystemParameters.WorkArea.Width - 16;
        var workHeight = docked ? _dockWorkHeight : SystemParameters.WorkArea.Height - 16;
        var maxWidth = Math.Min(1000, Math.Max(MinWidth, workWidth));
        var maxHeight = Math.Min(1100, Math.Max(MinHeight, workHeight));
        var newWidth = Math.Clamp(Width + e.HorizontalChange, MinWidth, maxWidth);
        var newHeight = Math.Clamp(Height + e.VerticalChange, MinHeight, maxHeight);

        if (docked && _dockEdge == NoteModel.DockRight)
        {
            Left = _dockWorkLeft + _dockWorkWidth - newWidth;
        }
        if (docked && _dockEdge == NoteModel.DockBottom)
        {
            Top = _dockWorkTop + _dockWorkHeight - newHeight;
        }

        Width = newWidth;
        Height = newHeight;
    }

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        // 置顶状态不再影响靠边停靠：保持当前停靠/展开状态，仅切换置顶层级。
        _note.IsAlwaysOnTop = !_note.IsAlwaysOnTop;
        Topmost = _note.IsAlwaysOnTop;
        UpdatePinVisual();
        UpdateDockHint();
        MarkDirty();
    }

    private void UpdatePinVisual()
    {
        if (_note.IsAlwaysOnTop)
        {
            PinButton.SetResourceReference(BackgroundProperty, "PinActiveBgBrush");
            PinButton.SetResourceReference(ForegroundProperty, "AccentControlBrush");
            PinButton.ToolTip = "取消置顶";
        }
        else
        {
            PinButton.Background = Brushes.Transparent;
            PinButton.SetResourceReference(ForegroundProperty, "ControlInkBrush");
            PinButton.ToolTip = "置顶屏幕（始终显示在最前）";
        }
    }

    private void NewButton_Click(object sender, RoutedEventArgs e)
    {
        App.Instance.CreateNewNote();
    }

    private void MenuButton_Click(object sender, RoutedEventArgs e)
    {
        if (_drawerOpen) CloseDrawer();
        else OpenDrawer();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        HideNote();
    }

    // ---------------------------------------------------------------- 正文编辑

    private void TitleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitializing) return;
        _note.Title = TitleBox.Text;
        Title = _note.DisplayTitle;
        UpdatePlaceholders();
        MarkDirty();
    }

    private void BodyBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitializing) return;
        _note.Content = BodyBox.Text;
        UpdatePlaceholders();
        var empty = string.IsNullOrWhiteSpace(BodyBox.Text);
        if (empty != _lastBodyEmpty)
        {
            if (!empty) _forceBodyVisible = false;
            UpdateEditorLayout();
        }
        MarkDirty();
    }

    private void TitleBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (BodyBox.Visibility != Visibility.Visible)
            {
                // 有清单且正文为空时，在标题里按 Enter 也能展开并进入正文输入。
                _forceBodyVisible = true;
                UpdateEditorLayout();
                UpdatePlaceholders();
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    if (BodyBox.Visibility != Visibility.Visible) return;
                    BodyBox.Focus();
                    BodyBox.CaretIndex = BodyBox.Text.Length;
                    BodyBox.BringIntoView();
                }));
                return;
            }
            BodyBox.Focus();
            BodyBox.CaretIndex = BodyBox.Text.Length;
        }
    }

    private void Editor_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        UpdatePlaceholders();
    }

    private void Editor_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        UpdatePlaceholders();
        if (_forceBodyVisible && string.IsNullOrWhiteSpace(BodyBox.Text))
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (_forceBodyVisible && !BodyBox.IsKeyboardFocused && string.IsNullOrWhiteSpace(BodyBox.Text))
                {
                    _forceBodyVisible = false;
                    UpdateEditorLayout();
                }
            }));
        }
    }

    private void UpdatePlaceholders()
    {
        TitlePlaceholder.Visibility = string.IsNullOrEmpty(TitleBox.Text) && !TitleBox.IsKeyboardFocused
            ? Visibility.Visible
            : Visibility.Collapsed;
        BodyPlaceholder.Visibility = BodyBox.Visibility == Visibility.Visible && string.IsNullOrEmpty(BodyBox.Text) && !BodyBox.IsKeyboardFocused
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- 自适应编辑区布局

    private void UpdateResponsiveChrome(double width)
    {
        if (BrandLabel == null || CreatedText == null || CountdownMainText == null || CountdownCard == null) return;
        if (double.IsNaN(width) || width <= 0) width = Width;

        var narrow = width < 290;
        BrandLabel.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        if (FontHint != null)
        {
            FontHint.Visibility = width < 340 ? Visibility.Collapsed : Visibility.Visible;
        }

        var timeText = _note.CreatedAt.ToLocalTime().ToString("yyyy.MM.dd HH:mm");
        var createdLabel = narrow ? timeText : "创建于 " + timeText;
        if (!string.Equals(CreatedText.Text, createdLabel, StringComparison.Ordinal))
        {
            CreatedText.Text = createdLabel;
        }

        double countdownFont = width < 300 ? 16 : width < 345 ? 18 : width < 390 ? 20 : 22;
        if (Math.Abs(CountdownMainText.FontSize - countdownFont) > 0.01)
        {
            CountdownMainText.FontSize = countdownFont;
        }

        CountdownCard.Padding = width < 340 ? new Thickness(12, 9, 12, 9) : new Thickness(14, 10, 14, 10);
    }

    /// <summary>
    /// 正文与任务共用一个内容区：
    /// 正文为空时收起正文——有任务时任务直接上移到标题下方；两者都为空时“写点什么…”与添加入口相邻。
    /// 所有内容放在同一个纵向滚动区里，窗口再矮也能滚动查看。
    /// </summary>
    private void UpdateEditorLayout()
    {
        if (BodyHost == null || BodyBox == null || BodyPlaceholder == null || ChecklistArea == null || TaskSectionsPanel == null) return;

        var bodyEmpty = string.IsNullOrWhiteSpace(BodyBox.Text);
        _lastBodyEmpty = bodyEmpty;
        var hasTasks = _note.Checklist.Count > 0;
        if (bodyEmpty && !hasTasks)
        {
            // 没有任务可依附时，强制展开的正文状态不应遗留到下一次添加任务。
            _forceBodyVisible = false;
        }
        var editingBody = !bodyEmpty || (_forceBodyVisible && hasTasks);
        var wasCompactWithTasks = BodyHost.Visibility == Visibility.Collapsed;

        if (editingBody)
        {
            BodyHost.Visibility = Visibility.Visible;
            BodyBox.Visibility = Visibility.Visible;
            BodyBox.ClearValue(HeightProperty);
            BodyBox.VerticalAlignment = VerticalAlignment.Top;
            BodyPlaceholder.Visibility = Visibility.Collapsed;
            ChecklistArea.Margin = new Thickness(20, 2, 16, 6);
        }
        else if (!hasTasks)
        {
            // 完全空白时保留一块紧凑的“写点什么…”输入区，与添加入口紧挨在一起。
            BodyHost.Visibility = Visibility.Visible;
            BodyBox.Visibility = Visibility.Visible;
            BodyBox.Height = 30;
            BodyBox.VerticalAlignment = VerticalAlignment.Top;
            ChecklistArea.Margin = new Thickness(20, 2, 16, 6);
            UpdatePlaceholders();
        }
        else
        {
            // 有任务且正文为空：隐藏正文整块区域，任务区上移。
            BodyHost.Visibility = Visibility.Collapsed;
            BodyBox.Visibility = Visibility.Collapsed;
            BodyPlaceholder.Visibility = Visibility.Collapsed;
            ChecklistArea.Margin = new Thickness(20, 4, 16, 6);
            if (_isLoaded && !wasCompactWithTasks)
            {
                ContentScroll?.ScrollToTop();
            }
        }

        if (_showBodyButton != null)
        {
            _showBodyButton.Visibility = !editingBody && hasTasks ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void ShowBodyButton_Click(object sender, RoutedEventArgs e)
    {
        _forceBodyVisible = true;
        UpdateEditorLayout();
        UpdatePlaceholders();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (BodyBox.Visibility != Visibility.Visible) return;
            BodyBox.Focus();
            BodyBox.CaretIndex = BodyBox.Text.Length;
            BodyBox.BringIntoView();
        }));
    }

    private void ContentScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        // 内容区整体滚动；按住 Ctrl 时保留给正文调整字号。
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) return;
        if (ContentScroll == null) return;
        ContentScroll.ScrollToVerticalOffset(ContentScroll.VerticalOffset - e.Delta / 3.0);
        e.Handled = true;
    }

    private void BodyBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            ChangeFontSize(e.Delta > 0 ? 1 : -1);
            e.Handled = true;
            return;
        }

        if (ContentScroll != null)
        {
            ContentScroll.ScrollToVerticalOffset(ContentScroll.VerticalOffset - e.Delta / 3.0);
            e.Handled = true;
        }
    }

    private void MarkDirty()
    {
        _note.UpdatedAt = DateTimeOffset.Now;
        SaveStatusText.ToolTip = BuildUpdatedTooltip();
        SaveDot.SetResourceReference(Shape.FillProperty, "MutedBrush");
        SaveStatusText.Text = "保存中…";
        App.Instance.ScheduleSave();
    }

    private string BuildUpdatedTooltip()
    {
        return "最后编辑：" + _note.UpdatedAt.ToLocalTime().ToString("yyyy.MM.dd HH:mm:ss");
    }

    private void OnAppDataSaved()
    {
        SaveDot.SetResourceReference(Shape.FillProperty, "AccentControlBrush");
        SaveStatusText.Text = "已保存 " + DateTime.Now.ToString("HH:mm");
        SaveStatusText.ToolTip = BuildUpdatedTooltip();
    }

    private void OnAppDataSaveFailed(string message)
    {
        SaveDot.SetResourceReference(Shape.FillProperty, "DrawerDangerBrush");
        SaveStatusText.Text = "保存失败";
        SaveStatusText.ToolTip = "保存失败：" + message;
    }

    private void NoteWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        _lastKeyboardActivityAt = DateTime.UtcNow;
        if (e.Key == Key.Escape)
        {
            if (_drawerOpen)
            {
                CloseDrawer();
                e.Handled = true;
            }
            return;
        }

        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.S)
        {
            App.Instance.SaveNow();
            e.Handled = true;
        }
        else if (e.Key == Key.N)
        {
            App.Instance.CreateNewNote();
            e.Handled = true;
        }
    }

    // ---------------------------------------------------------------- 待办与循环任务

    private static readonly (string Key, string Title, string Tip)[] TaskSections =
    {
        (ChecklistItem.RepeatNone, "待办清单", "普通待办，不自动重置"),
        (ChecklistItem.RepeatDaily, "每日循环", "每天 00:00 自动重置勾选状态"),
        (ChecklistItem.RepeatWeekly, "每周循环", "每周一 00:00 自动重置勾选状态"),
        (ChecklistItem.RepeatMonthly, "每月循环", "每月 1 日 00:00 自动重置勾选状态"),
    };

    private void AddChecklistItem_Click(object sender, RoutedEventArgs e)
    {
        AddChecklistItem(ChecklistItem.RepeatNone, focusNewItem: true);
    }

    private void AddRecurringTask_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string repeat })
        {
            AddChecklistItem(ChecklistItem.NormalizeRepeat(repeat), focusNewItem: true);
        }
    }

    private ChecklistItem AddChecklistItem(string repeat, bool focusNewItem)
    {
        var item = new ChecklistItem
        {
            Repeat = ChecklistItem.NormalizeRepeat(repeat),
            CreatedAt = DateTimeOffset.Now,
        };
        _note.Checklist.Add(item);
        _pendingFocusTaskId = focusNewItem ? item.Id : null;
        RebuildChecklist();
        MarkDirty();
        return item;
    }

    private void RebuildChecklist()
    {
        TaskSectionsPanel.Children.Clear();
        _taskBoxes.Clear();
        _taskChecks.Clear();
        _sectionCountTexts.Clear();
        _showBodyButton = null;

        var showBodyAdded = false;
        var builtSections = 0;
        foreach (var section in TaskSections)
        {
            var sectionKey = section.Key;
            var items = _note.Checklist.Where(i => i.Repeat == sectionKey).ToList();
            if (items.Count == 0) continue;

            var sectionPanel = new StackPanel
            {
                Margin = new Thickness(0, builtSections == 0 ? 0 : 5, 0, 0),
            };

            var header = new Grid { Margin = new Thickness(0, 0, 2, 2) };
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var titleText = new TextBlock
            {
                Text = section.Title,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = section.Tip,
            };
            titleText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            var countText = new TextBlock
            {
                Text = $"{CountDone(items)} / {items.Count}",
                FontSize = 11,
                Opacity = 0.8,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            countText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            _sectionCountTexts[sectionKey] = countText;
            left.Children.Add(titleText);
            left.Children.Add(countText);

            var right = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
            };

            if (!showBodyAdded)
            {
                var showBodyButton = new Button
                {
                    Style = (Style)FindResource("LinkButton"),
                    Content = "写正文",
                    ToolTip = "展开正文输入框",
                    Padding = new Thickness(5, 1, 2, 0),
                    Margin = new Thickness(0, 0, 2, 0),
                    FontSize = 11,
                    Visibility = Visibility.Collapsed,
                };
                showBodyButton.SetResourceReference(Control.ForegroundProperty, "AccentControlBrush");
                AutomationProperties.SetAutomationId(showBodyButton, "ShowBodyButton");
                showBodyButton.Click += ShowBodyButton_Click;
                right.Children.Add(showBodyButton);
                _showBodyButton = showBodyButton;
                showBodyAdded = true;
            }

            var addButton = new Button
            {
                Style = (Style)FindResource("LinkButton"),
                Content = "＋ 添加",
                ToolTip = $"添加{section.Title}项",
                Padding = new Thickness(5, 1, 0, 1),
                FontSize = 11,
            };
            addButton.SetResourceReference(Control.ForegroundProperty, "AccentControlBrush");
            AutomationProperties.SetAutomationId(addButton, "AddTask_" + sectionKey);
            addButton.Click += (_, _) => AddChecklistItem(sectionKey, focusNewItem: true);
            right.Children.Add(addButton);

            header.Children.Add(left);
            header.Children.Add(right);
            sectionPanel.Children.Add(header);

            var itemsPanel = new StackPanel();
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var index = i;

                var row = new Grid { Margin = new Thickness(0, 1, 0, 1) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var check = new CheckBox
                {
                    Style = (Style)FindResource("TaskCheckBox"),
                    IsChecked = item.IsDone,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 2, 8, 0),
                };
                check.Checked += (_, _) => OnTaskChecked(item, true);
                check.Unchecked += (_, _) => OnTaskChecked(item, false);
                _taskChecks[item.Id] = check;

                var box = new TextBox
                {
                    Style = (Style)FindResource("TaskTextBox"),
                    Text = item.Text,
                    FontSize = Math.Clamp(_note.FontSize - 1, 11, 23),
                    VerticalAlignment = VerticalAlignment.Top,
                    Tag = item,
                };
                ApplyTaskDoneVisual(box, item.IsDone);

                box.TextChanged += (_, _) =>
                {
                    if (item.Text == box.Text) return;
                    item.Text = box.Text;
                    MarkDirty();
                };
                box.PreviewKeyDown += (_, args) =>
                {
                    if (args.Key == Key.Enter)
                    {
                        args.Handled = true;
                        HandleTaskEnter(sectionKey, item, index);
                    }
                    else if (args.Key == Key.Back && string.IsNullOrEmpty(box.Text) && box.CaretIndex == 0)
                    {
                        args.Handled = true;
                        RemoveTaskItem(item, focusNeighbor: true);
                    }
                };
                box.LostKeyboardFocus += (_, _) =>
                {
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => CleanupEmptyTask(item)));
                };

                Grid.SetColumn(box, 1);

                var deleteButton = new Button
                {
                    Style = (Style)FindResource("TaskDeleteButton"),
                    Content = new TextBlock
                    {
                        Text = "\uE711",
                        FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                        FontSize = 8.5,
                    },
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(4, 1, 0, 0),
                    ToolTip = "删除任务",
                };
                deleteButton.Click += (_, _) => RemoveTaskItem(item, focusNeighbor: true);
                Grid.SetColumn(deleteButton, 2);

                row.Children.Add(check);
                row.Children.Add(box);
                row.Children.Add(deleteButton);
                itemsPanel.Children.Add(row);
                _taskBoxes[item.Id] = box;
            }
            sectionPanel.Children.Add(itemsPanel);
            TaskSectionsPanel.Children.Add(sectionPanel);
            builtSections++;
        }

        var hasNone = _note.Checklist.Any(i => i.Repeat == ChecklistItem.RepeatNone);
        var hasDaily = _note.Checklist.Any(i => i.Repeat == ChecklistItem.RepeatDaily);
        var hasWeekly = _note.Checklist.Any(i => i.Repeat == ChecklistItem.RepeatWeekly);
        var hasMonthly = _note.Checklist.Any(i => i.Repeat == ChecklistItem.RepeatMonthly);
        AddChecklistButton.Visibility = hasNone ? Visibility.Collapsed : Visibility.Visible;
        AddDailyButton.Visibility = hasDaily ? Visibility.Collapsed : Visibility.Visible;
        AddWeeklyButton.Visibility = hasWeekly ? Visibility.Collapsed : Visibility.Visible;
        AddMonthlyButton.Visibility = hasMonthly ? Visibility.Collapsed : Visibility.Visible;
        AddTaskRow.Visibility = !hasNone || !hasDaily || !hasWeekly || !hasMonthly
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (_pendingFocusTaskId != null && _taskBoxes.TryGetValue(_pendingFocusTaskId, out _))
        {
            var pendingId = _pendingFocusTaskId;
            _pendingFocusTaskId = null;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (!_taskBoxes.TryGetValue(pendingId, out var box)) return;
                box.Focus();
                box.CaretIndex = box.Text.Length;
                box.BringIntoView();
            }));
        }

        UpdateEditorLayout();
    }

    private static int CountDone(List<ChecklistItem> items) => items.Count(i => i.IsDone);

    private static void ApplyTaskDoneVisual(TextBox box, bool isDone)
    {
        box.TextDecorations = isDone ? TextDecorations.Strikethrough : null;
        box.SetResourceReference(Control.ForegroundProperty, isDone ? "MutedBrush" : "InkBrush");
    }

    private void OnTaskChecked(ChecklistItem item, bool isDone)
    {
        if (item.IsDone == isDone) return;
        item.IsDone = isDone;
        if (item.IsRecurring)
        {
            item.CompletedPeriodKey = isDone
                ? ChecklistItem.GetPeriodKey(item.Repeat, DateTimeOffset.Now)
                : string.Empty;
        }
        if (_taskBoxes.TryGetValue(item.Id, out var box))
        {
            ApplyTaskDoneVisual(box, isDone);
        }
        UpdateSectionCount(item.Repeat);
        MarkDirty();
    }

    private void UpdateSectionCount(string repeat)
    {
        if (!_sectionCountTexts.TryGetValue(repeat, out var countText)) return;
        var items = _note.Checklist.Where(i => i.Repeat == repeat).ToList();
        countText.Text = $"{CountDone(items)} / {items.Count}";
    }

    private void CheckRecurringResets(DateTimeOffset now)
    {
        var changed = false;
        foreach (var item in _note.Checklist)
        {
            if (item.ResetIfPeriodChanged(now)) changed = true;
        }
        if (!changed) return;

        foreach (var item in _note.Checklist)
        {
            if (_taskChecks.TryGetValue(item.Id, out var check) && check.IsChecked != item.IsDone)
            {
                check.IsChecked = item.IsDone;
            }
            if (_taskBoxes.TryGetValue(item.Id, out var box))
            {
                ApplyTaskDoneVisual(box, item.IsDone);
            }
        }
        foreach (var section in TaskSections)
        {
            UpdateSectionCount(section.Key);
        }
        MarkDirty();
    }

    private void HandleTaskEnter(string repeat, ChecklistItem item, int index)
    {
        var sectionItems = _note.Checklist.Where(i => i.Repeat == repeat).ToList();
        if (index >= 0 && index < sectionItems.Count - 1)
        {
            var next = sectionItems[index + 1];
            if (_taskBoxes.TryGetValue(next.Id, out var nextBox))
            {
                nextBox.Focus();
                nextBox.CaretIndex = nextBox.Text.Length;
            }
            return;
        }

        if (!string.IsNullOrWhiteSpace(item.Text))
        {
            AddChecklistItem(repeat, focusNewItem: true);
        }
    }

    private void RemoveTaskItem(ChecklistItem item, bool focusNeighbor)
    {
        var repeat = item.Repeat;
        var sectionItems = _note.Checklist.Where(i => i.Repeat == repeat).ToList();
        var index = sectionItems.IndexOf(item);
        if (index < 0 || !_note.Checklist.Remove(item)) return;

        sectionItems.RemoveAt(index);
        if (focusNeighbor && sectionItems.Count > 0)
        {
            var nextIndex = Math.Clamp(index, 0, sectionItems.Count - 1);
            _pendingFocusTaskId = sectionItems[nextIndex].Id;
        }
        else if (_pendingFocusTaskId == item.Id)
        {
            _pendingFocusTaskId = null;
        }

        RebuildChecklist();
        MarkDirty();
    }

    private void CleanupEmptyTask(ChecklistItem item)
    {
        if (!_note.Checklist.Contains(item)) return;
        if (!string.IsNullOrWhiteSpace(item.Text)) return;
        _note.Checklist.Remove(item);
        if (_pendingFocusTaskId == item.Id)
        {
            _pendingFocusTaskId = null;
        }
        RebuildChecklist();
        MarkDirty();
    }

    // ---------------------------------------------------------------- 倒计时

    private void OpenCountdownSettings_Click(object sender, RoutedEventArgs e)
    {
        OpenDrawer(focusCountdown: true);
    }

    private void UpdateCountdownCardMode()
    {
        var hasCountdown = _note.CountdownTarget.HasValue;
        CountdownCard.Visibility = hasCountdown ? Visibility.Visible : Visibility.Collapsed;
        AddCountdownCard.Visibility = hasCountdown ? Visibility.Collapsed : Visibility.Visible;
        if (hasCountdown) UpdateCountdownVisual();
    }

    private void OnCountdownTick()
    {
        if (!_isLoaded) return;

        var now = DateTimeOffset.Now;
        CheckRecurringResets(now);
        if (_note.CountdownTarget is not DateTimeOffset target) return;

        UpdateCountdownVisual(now);
        if (!_note.CountdownNotified && now >= target)
        {
            App.Instance.HandleCountdownExpired(_note);
        }
    }

    private void UpdateCountdownVisual()
    {
        UpdateCountdownVisual(DateTimeOffset.Now);
    }

    private void UpdateCountdownVisual(DateTimeOffset now)
    {
        if (_note.CountdownTarget is not DateTimeOffset target) return;

        var expired = now >= target;
        var diff = expired ? now - target : target - now;
        var days = (long)Math.Floor(diff.TotalDays);
        var clock = days > 0
            ? $"{days} 天 {diff.Hours:00}:{diff.Minutes:00}:{diff.Seconds:00}"
            : $"{diff.Hours:00}:{diff.Minutes:00}:{diff.Seconds:00}";

        CountdownLabel.Text = expired
            ? $"「{_note.DisplayCountdownName}」已结束"
            : $"距离「{_note.DisplayCountdownName}」还有";
        CountdownMainText.Text = expired ? $"已过 {clock}" : clock;
        CountdownMainText.SetResourceReference(ForegroundProperty, expired ? "MutedBrush" : "InkBrush");

        var localTarget = target.ToLocalTime();
        var localNow = now.ToLocalTime();
        CountdownTargetText.Text = localTarget.Year == localNow.Year
            ? localTarget.ToString("MM.dd HH:mm")
            : localTarget.ToString("yyyy.MM.dd HH:mm");

        double progress;
        var totalSeconds = (target - _note.CreatedAt).TotalSeconds;
        if (expired || totalSeconds <= 0)
        {
            progress = 1;
        }
        else
        {
            progress = Math.Clamp((now - _note.CreatedAt).TotalSeconds / totalSeconds, 0, 1);
        }

        CountdownProgress.Value = progress;
        CountdownProgressText.Text = expired ? "目标时间已到" : $"已走过 {progress * 100:0}%";
    }

    private void UpdateCountdownButtons()
    {
        ClearCountdownButton.Visibility = _note.CountdownTarget.HasValue ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void SetCountdownFields(DateTextBoxPair pair, DateTime target)
    {
        pair.Date.Text = target.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        pair.Time.Text = target.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    private readonly record struct DateTextBoxPair(TextBox Date, TextBox Time);

    private DateTextBoxPair CountdownFields => new(CountdownDateBox, CountdownTimeBox);

    private void CountdownPreset_Click(object sender, RoutedEventArgs e)
    {
        var tag = (sender as FrameworkElement)?.Tag as string ?? "hour1";
        var now = DateTime.Now;
        DateTime target;
        switch (tag)
        {
            case "tomorrow":
                target = now.Date.AddDays(1).AddHours(9);
                break;
            case "day3":
                target = now.AddDays(3);
                break;
            case "monday":
                target = NextMondayAtNine(now);
                break;
            default:
                target = now.AddHours(1);
                break;
        }

        target = new DateTime(target.Year, target.Month, target.Day, target.Hour, target.Minute, 0, target.Kind);
        if (target <= DateTime.Now) target = DateTime.Now.AddMinutes(2);
        SetCountdownFields(CountdownFields, target);
        TrySaveCountdown();
    }

    private static DateTime NextMondayAtNine(DateTime now)
    {
        var daysUntilMonday = ((int)DayOfWeek.Monday - (int)now.DayOfWeek + 7) % 7;
        if (daysUntilMonday == 0) daysUntilMonday = 7;
        return now.Date.AddDays(daysUntilMonday).AddHours(9);
    }

    private void CountdownInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        TrySaveCountdown();
    }

    private void SaveCountdownButton_Click(object sender, RoutedEventArgs e)
    {
        TrySaveCountdown();
    }

    private bool TrySaveCountdown()
    {
        var dateText = CountdownDateBox.Text.Trim();
        var timeText = CountdownTimeBox.Text.Trim();

        if (!CountdownInput.TryParseDate(dateText, out var date))
        {
            ShowCountdownMessage("日期格式不正确，请填写如 2027-12-27、2027/12/27、27-12-27 或 2027年12月27日。", isError: true);
            CountdownDateBox.Focus();
            CountdownDateBox.SelectAll();
            return false;
        }

        if (!CountdownInput.TryParseTime(timeText, out var time))
        {
            ShowCountdownMessage("时间格式不正确，请按 23:59 或 9:30 的格式填写。", isError: true);
            CountdownTimeBox.Focus();
            CountdownTimeBox.SelectAll();
            return false;
        }

        var localTarget = date.Date + time;
        if (localTarget <= DateTime.Now.AddSeconds(3))
        {
            ShowCountdownMessage("目标时间需要晚于当前时间，请调整一下。", isError: true);
            return false;
        }

        var target = new DateTimeOffset(localTarget, TimeZoneInfo.Local.GetUtcOffset(localTarget));
        _note.CountdownName = CountdownNameBox.Text.Trim();
        _note.CountdownTarget = target;
        _note.CountdownNotified = false;

        CountdownDateBox.Text = localTarget.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        CountdownTimeBox.Text = localTarget.ToString("HH:mm", CultureInfo.InvariantCulture);
        UpdateCountdownCardMode();
        UpdateCountdownButtons();
        MarkDirty();
        ShowCountdownMessage("倒计时已保存，到点后会通过托盘消息提醒你。", isError: false);
        return true;
    }

    private void ClearCountdownButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_note.CountdownTarget.HasValue) return;
        _note.CountdownTarget = null;
        _note.CountdownName = string.Empty;
        _note.CountdownNotified = false;

        var defaultTarget = DateTime.Now.Date.AddDays(1).AddHours(9);
        SetCountdownFields(CountdownFields, defaultTarget);
        CountdownNameBox.Text = string.Empty;
        UpdateCountdownCardMode();
        UpdateCountdownButtons();
        MarkDirty();
        ShowCountdownMessage("已清除这张便签的倒计时。", isError: false);
    }

    private void ShowCountdownMessage(string text, bool isError)
    {
        CountdownMessage.Text = text;
        CountdownMessage.SetResourceReference(TextBlock.ForegroundProperty, isError ? "DrawerDangerBrush" : "DrawerAccentBrush");
    }

    private void ShowActionMessage(string text, bool isError)
    {
        ActionMessage.Text = text;
        ActionMessage.SetResourceReference(TextBlock.ForegroundProperty, isError ? "DrawerDangerBrush" : "DrawerAccentBrush");
    }

    // ---------------------------------------------------------------- 靠边隐藏停靠（QQ 式自动隐藏）

    private bool IsDockActive()
    {
        return App.Instance.Settings.EdgeDockEnabled;
    }

    private void InitializeDockOnLoad()
    {
        var savedEdge = NoteModel.NormalizeDockEdge(_note.DockEdge);
        if (savedEdge != NoteModel.DockNone && IsDockActive())
        {
            _preDockLeft = _note.WindowLeft ?? Left;
            _preDockTop = _note.WindowTop ?? Top;
            _preDockCaptured = true;
            EnterDock(savedEdge, startCollapsed: true);
        }
        else if (savedEdge != NoteModel.DockNone)
        {
            // 已关闭靠边隐藏时，不恢复停靠状态。
            _note.DockEdge = NoteModel.DockNone;
            App.Instance.ScheduleSave();
        }
        UpdateDockHint();
    }

    private void OnWindowIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!_isLoaded) return;
        RefreshClickThroughState();
        if (_dockEdge == NoteModel.DockNone) return;
        if (IsVisible)
        {
            if (!IsDockActive())
            {
                Undock(restorePreDockPosition: true);
                return;
            }
            StopDockAnimation();
            SetDockImmediate(expanded: _dockExpanded);
            StartDockTimer();
        }
        else
        {
            _dockTimer.Stop();
            StopDockAnimation();
        }
    }

    private void PrepareDockForHide()
    {
        if (_dockEdge == NoteModel.DockNone) return;
        _dockTimer.Stop();
        StopDockAnimation();
        SetDockImmediate(expanded: false);
    }

    private void StartDockTimer()
    {
        if (_dockEdge != NoteModel.DockNone && !_dockTimer.IsEnabled)
        {
            _dockTimer.Start();
        }
    }

    private void OnHeaderDragCompleted()
    {
        if (!IsDockActive())
        {
            if (_dockEdge != NoteModel.DockNone) Undock(restorePreDockPosition: true);
            return;
        }

        var edge = DetectDockEdge();
        if (edge != NoteModel.DockNone)
        {
            if (!_dragStartWasDocked)
            {
                // 记住停靠前的位置，取消停靠 / 置顶 / 关闭功能时回到原处。
                _preDockLeft = _dragStartLeft;
                _preDockTop = _dragStartTop;
                _preDockCaptured = true;
                _note.WindowLeft = _preDockLeft;
                _note.WindowTop = _preDockTop;
            }
            EnterDock(edge, startCollapsed: false);
            App.Instance.ScheduleSave();
        }
        else if (_dockEdge != NoteModel.DockNone)
        {
            // 从边缘拖走：在落点就地取消停靠。
            Undock(restorePreDockPosition: false);
        }
    }

    private string DetectDockEdge()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !Native.GetWindowRect(hwnd, out var wr)) return NoteModel.DockNone;

        var rect = new Drawing.Rectangle(wr.Left, wr.Top, Math.Max(1, wr.Right - wr.Left), Math.Max(1, wr.Bottom - wr.Top));
        var screen = WinForms.Screen.FromRectangle(rect);
        var workArea = screen.WorkingArea;
        var bounds = screen.Bounds;
        var dpi = Native.GetDpiForWindow(hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var threshold = (int)Math.Round(DockSnapDistance * scale);

        // 多显示器拼接处的“内缝”不算屏幕边缘，避免把停靠条塞进两块屏幕之间。
        var hasLeftNeighbor = false;
        var hasRightNeighbor = false;
        var hasTopNeighbor = false;
        var hasBottomNeighbor = false;
        foreach (var other in WinForms.Screen.AllScreens)
        {
            if (ReferenceEquals(other, screen)) continue;
            var b = other.Bounds;
            var verticalOverlap = Math.Min(b.Bottom, bounds.Bottom) - Math.Max(b.Top, bounds.Top);
            var horizontalOverlap = Math.Min(b.Right, bounds.Right) - Math.Max(b.Left, bounds.Left);
            if (verticalOverlap > 40)
            {
                if (b.Right == bounds.Left) hasLeftNeighbor = true;
                if (b.Left == bounds.Right) hasRightNeighbor = true;
            }
            if (horizontalOverlap > 40)
            {
                if (b.Bottom == bounds.Top) hasTopNeighbor = true;
                if (b.Top == bounds.Bottom) hasBottomNeighbor = true;
            }
        }

        var best = NoteModel.DockNone;
        var bestDistance = int.MaxValue;
        void Consider(string edge, int distance)
        {
            if (distance < bestDistance)
            {
                best = edge;
                bestDistance = distance;
            }
        }

        // 允许拖拽时冲过屏幕边缘（窗口在光标拖动下可能部分出屏），因此“越过”按 0 距离计算。
        if (!hasLeftNeighbor && wr.Right > workArea.Left + 80 && wr.Left <= workArea.Left + threshold)
            Consider(NoteModel.DockLeft, Math.Max(0, wr.Left - workArea.Left));
        if (!hasRightNeighbor && wr.Left < workArea.Right - 80 && wr.Right >= workArea.Right - threshold)
            Consider(NoteModel.DockRight, Math.Max(0, workArea.Right - wr.Right));
        if (!hasTopNeighbor && wr.Bottom > workArea.Top + 60 && wr.Top <= workArea.Top + threshold)
            Consider(NoteModel.DockTop, Math.Max(0, wr.Top - workArea.Top));
        if (!hasBottomNeighbor && wr.Top < workArea.Bottom - 60 && wr.Bottom >= workArea.Bottom - threshold)
            Consider(NoteModel.DockBottom, Math.Max(0, wr.Bottom - workArea.Bottom));

        return best;
    }

    private void EnterDock(string edge, bool startCollapsed)
    {
        edge = NoteModel.NormalizeDockEdge(edge);
        if (edge == NoteModel.DockNone || !_isLoaded) return;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !Native.GetWindowRect(hwnd, out var wr)) return;

        var rect = new Drawing.Rectangle(wr.Left, wr.Top, Math.Max(1, wr.Right - wr.Left), Math.Max(1, wr.Bottom - wr.Top));
        var screen = WinForms.Screen.FromRectangle(rect);
        _dockWorkAreaPx = screen.WorkingArea;

        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1;
        _dockWorkLeft = Left + (_dockWorkAreaPx.Left - wr.Left) / scaleX;
        _dockWorkTop = Top + (_dockWorkAreaPx.Top - wr.Top) / scaleY;
        _dockWorkWidth = _dockWorkAreaPx.Width / scaleX;
        _dockWorkHeight = _dockWorkAreaPx.Height / scaleY;

        _dockEdge = edge;
        _note.DockEdge = edge;
        _dockExpandedLeft = Left;
        _dockExpandedTop = Top;
        RecalculateDockExpandedPosition();

        StopDockAnimation();
        UpdateDockHandlePlacement();
        SetDockImmediate(expanded: !startCollapsed);
        StartDockTimer();
        UpdateDockHint();
    }

    private void RecalculateDockExpandedPosition()
    {
        if (_dockEdge == NoteModel.DockNone) return;

        var maxLeft = Math.Max(_dockWorkLeft, _dockWorkLeft + _dockWorkWidth - Width);
        var maxTop = Math.Max(_dockWorkTop, _dockWorkTop + _dockWorkHeight - Height);
        switch (_dockEdge)
        {
            case NoteModel.DockLeft:
                _dockExpandedLeft = _dockWorkLeft;
                _dockExpandedTop = Math.Clamp(_dockExpandedTop, _dockWorkTop, maxTop);
                break;
            case NoteModel.DockRight:
                _dockExpandedLeft = maxLeft;
                _dockExpandedTop = Math.Clamp(_dockExpandedTop, _dockWorkTop, maxTop);
                break;
            case NoteModel.DockTop:
                _dockExpandedTop = _dockWorkTop;
                _dockExpandedLeft = Math.Clamp(_dockExpandedLeft, _dockWorkLeft, maxLeft);
                break;
            case NoteModel.DockBottom:
                _dockExpandedTop = maxTop;
                _dockExpandedLeft = Math.Clamp(_dockExpandedLeft, _dockWorkLeft, maxLeft);
                break;
        }
    }

    private (double Left, double Top) GetDockCollapsedPosition()
    {
        var left = _dockExpandedLeft;
        var top = _dockExpandedTop;
        switch (_dockEdge)
        {
            case NoteModel.DockLeft:
                left -= Width - DockPeekSize;
                break;
            case NoteModel.DockRight:
                left += Width - DockPeekSize;
                break;
            case NoteModel.DockTop:
                top -= Height - DockPeekSize;
                break;
            case NoteModel.DockBottom:
                top += Height - DockPeekSize;
                break;
        }
        return (left, top);
    }

    private double GetDockTargetPosition(bool expanded)
    {
        var horizontal = _dockEdge is NoteModel.DockLeft or NoteModel.DockRight;
        if (expanded) return horizontal ? _dockExpandedLeft : _dockExpandedTop;
        var collapsed = GetDockCollapsedPosition();
        return horizontal ? collapsed.Left : collapsed.Top;
    }

    private void UpdateDockHandlePlacement()
    {
        if (DockPeekHandle == null || DockPeekDots == null) return;
        switch (_dockEdge)
        {
            case NoteModel.DockLeft:
                DockPeekHandle.Width = DockPeekSize;
                DockPeekHandle.Height = DockHandleLength;
                DockPeekHandle.HorizontalAlignment = HorizontalAlignment.Right;
                DockPeekHandle.VerticalAlignment = VerticalAlignment.Center;
                DockPeekHandle.CornerRadius = new CornerRadius(0, 5, 5, 0);
                DockPeekDots.Orientation = Orientation.Vertical;
                break;
            case NoteModel.DockRight:
                DockPeekHandle.Width = DockPeekSize;
                DockPeekHandle.Height = DockHandleLength;
                DockPeekHandle.HorizontalAlignment = HorizontalAlignment.Left;
                DockPeekHandle.VerticalAlignment = VerticalAlignment.Center;
                DockPeekHandle.CornerRadius = new CornerRadius(5, 0, 0, 5);
                DockPeekDots.Orientation = Orientation.Vertical;
                break;
            case NoteModel.DockTop:
                DockPeekHandle.Width = DockHandleLength;
                DockPeekHandle.Height = DockPeekSize;
                DockPeekHandle.HorizontalAlignment = HorizontalAlignment.Center;
                DockPeekHandle.VerticalAlignment = VerticalAlignment.Bottom;
                DockPeekHandle.CornerRadius = new CornerRadius(0, 0, 5, 5);
                DockPeekDots.Orientation = Orientation.Horizontal;
                break;
            case NoteModel.DockBottom:
                DockPeekHandle.Width = DockHandleLength;
                DockPeekHandle.Height = DockPeekSize;
                DockPeekHandle.HorizontalAlignment = HorizontalAlignment.Center;
                DockPeekHandle.VerticalAlignment = VerticalAlignment.Top;
                DockPeekHandle.CornerRadius = new CornerRadius(5, 5, 0, 0);
                DockPeekDots.Orientation = Orientation.Horizontal;
                break;
        }
    }

    private void SetDockImmediate(bool expanded)
    {
        _dockLeaveSince = null;
        _dockExpanded = expanded;
        if (expanded)
        {
            CardBorder.Visibility = Visibility.Visible;
            DockPeekHandle.Visibility = Visibility.Collapsed;
            Left = _dockExpandedLeft;
            Top = _dockExpandedTop;
            ClearDockRegion();
        }
        else
        {
            UpdateDockHandlePlacement();
            CardBorder.Visibility = Visibility.Collapsed;
            DockPeekHandle.Visibility = Visibility.Visible;
            var (left, top) = GetDockCollapsedPosition();
            Left = left;
            Top = top;
            ApplyDockPeekRegion();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (_isLoaded && !_allowClose && _dockEdge != NoteModel.DockNone && !_dockExpanded && !_isDockAnimating)
                {
                    ApplyDockPeekRegion();
                }
            }));
        }
    }

    private void RevealDock(bool animate)
    {
        if (_dockEdge == NoteModel.DockNone || _dockExpanded || !_isLoaded || !IsVisible || !IsDockActive()) return;
        StopDockAnimation();
        _dockLeaveSince = null;
        _dockExpanded = true;
        CardBorder.Visibility = Visibility.Visible;
        DockPeekHandle.Visibility = Visibility.Collapsed;

        if (!animate)
        {
            SetDockImmediate(expanded: true);
            return;
        }

        ApplyDockClipToWorkArea();
        StartDockSlide(expand: true);
    }

    private void CollapseDock(bool animate)
    {
        if (_dockEdge == NoteModel.DockNone || !_dockExpanded || !_isLoaded) return;
        StopDockAnimation();
        _dockLeaveSince = null;
        _dockExpanded = false;
        UpdateDockHandlePlacement();
        CardBorder.Visibility = Visibility.Visible;
        DockPeekHandle.Visibility = Visibility.Visible;

        if (!animate)
        {
            SetDockImmediate(expanded: false);
            return;
        }

        StartDockSlide(expand: false);
    }

    private void StartDockSlide(bool expand)
    {
        var horizontal = _dockEdge is NoteModel.DockLeft or NoteModel.DockRight;
        var current = horizontal ? Left : Top;
        var target = GetDockTargetPosition(expand);
        _dockAnimFrom = current;
        _dockAnimTo = target;
        _dockAnimExpand = expand;
        _dockAnimStart = DateTime.UtcNow;
        _isDockAnimating = true;

        if (Math.Abs(target - current) < 0.01)
        {
            FinishDockAnimation();
            return;
        }
        _dockAnimTimer.Start();
        ApplyDockClipToWorkArea();
    }

    private void OnDockAnimTick()
    {
        if (!_isLoaded || _allowClose || _dockEdge == NoteModel.DockNone)
        {
            StopDockAnimation();
            return;
        }

        var elapsed = (DateTime.UtcNow - _dockAnimStart).TotalMilliseconds;
        var progress = Math.Clamp(elapsed / DockAnimationMs, 0, 1);
        var eased = 1 - Math.Pow(1 - progress, 3);
        var value = _dockAnimFrom + (_dockAnimTo - _dockAnimFrom) * eased;
        if (_dockEdge is NoteModel.DockLeft or NoteModel.DockRight)
        {
            Left = value;
        }
        else
        {
            Top = value;
        }

        if (progress < 1)
        {
            ApplyDockClipToWorkArea();
            return;
        }
        FinishDockAnimation();
    }

    private void FinishDockAnimation()
    {
        if (!_isDockAnimating) return;
        _dockAnimTimer.Stop();
        _isDockAnimating = false;
        _dockLeaveSince = null;
        if (_dockEdge == NoteModel.DockNone) return;

        if (_dockAnimExpand)
        {
            CardBorder.Visibility = Visibility.Visible;
            DockPeekHandle.Visibility = Visibility.Collapsed;
            Left = _dockExpandedLeft;
            Top = _dockExpandedTop;
            ClearDockRegion();
        }
        else
        {
            UpdateDockHandlePlacement();
            CardBorder.Visibility = Visibility.Collapsed;
            DockPeekHandle.Visibility = Visibility.Visible;
            var (left, top) = GetDockCollapsedPosition();
            Left = left;
            Top = top;
            ApplyDockPeekRegion();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (_isLoaded && !_allowClose && _dockEdge != NoteModel.DockNone && !_dockExpanded && !_isDockAnimating)
                {
                    ApplyDockPeekRegion();
                }
            }));
        }
    }

    private void StopDockAnimation()
    {
        _dockAnimTimer.Stop();
        _isDockAnimating = false;
    }

    private void Undock(bool restorePreDockPosition)
    {
        if (_dockEdge == NoteModel.DockNone) return;
        StopDockAnimation();
        _dockTimer.Stop();
        _dockEdge = NoteModel.DockNone;
        _note.DockEdge = NoteModel.DockNone;
        _dockExpanded = false;
        _dockLeaveSince = null;
        CardBorder.Visibility = Visibility.Visible;
        DockPeekHandle.Visibility = Visibility.Collapsed;

        if (restorePreDockPosition && _preDockCaptured)
        {
            Left = _preDockLeft;
            Top = _preDockTop;
        }
        ClearDockRegion();

        _preDockCaptured = false;
        _note.WindowLeft = Left;
        _note.WindowTop = Top;
        UpdateDockHint();
        App.Instance.ScheduleSave();
    }

    private void DockPeekHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (_dockEdge == NoteModel.DockNone || _dockExpanded) return;
        e.Handled = true;
        StopDockAnimation();
        RevealDock(animate: true);
    }

    private void OnDockTimerTick()
    {
        if (!_isLoaded || _allowClose || !IsVisible || _dockEdge == NoteModel.DockNone) return;
        if (!IsDockActive())
        {
            Undock(restorePreDockPosition: true);
            return;
        }
        if (_isDockAnimating || _isHeaderDragging) return;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !Native.GetWindowRect(hwnd, out var wr) || !Native.GetCursorPos(out var cursor)) return;

        if (!_dockExpanded)
        {
            var hit = GetDockPeekHitRect(wr, hwnd);
            if (cursor.X >= hit.Left && cursor.X <= hit.Right && cursor.Y >= hit.Top && cursor.Y <= hit.Bottom)
            {
                RevealDock(animate: true);
            }
            return;
        }

        // 抽屉打开时保持展开，避免调整设置 / 倒计时中途缩回去。
        if (_drawerOpen)
        {
            _dockLeaveSince = null;
            return;
        }

        // 正在打字时不要突然收起，停手后再按正常延迟隐藏。
        var now = DateTime.UtcNow;
        if ((now - _lastKeyboardActivityAt).TotalMilliseconds < DockKeyboardHoldMs)
        {
            _dockLeaveSince = null;
            return;
        }

        var inside = cursor.X >= wr.Left - 2 && cursor.X <= wr.Right + 2 && cursor.Y >= wr.Top - 2 && cursor.Y <= wr.Bottom + 2;
        if (inside)
        {
            _dockLeaveSince = null;
            return;
        }

        if (_dockLeaveSince == null)
        {
            _dockLeaveSince = now;
            return;
        }
        if ((now - _dockLeaveSince.Value).TotalMilliseconds >= DockAutoHideDelayMs)
        {
            CollapseDock(animate: true);
        }
    }

    private Drawing.Rectangle GetDockPeekLocalRect(int width, int height, IntPtr hwnd)
    {
        var dpi = hwnd != IntPtr.Zero ? Native.GetDpiForWindow(hwnd) : 0;
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var peek = Math.Max(2, (int)Math.Ceiling(DockPeekSize * scale));
        var length = Math.Max(8, (int)Math.Ceiling(DockHandleLength * scale));
        var w = Math.Max(1, width);
        var h = Math.Max(1, height);

        return _dockEdge switch
        {
            NoteModel.DockLeft => new Drawing.Rectangle(Math.Max(0, w - peek), Math.Max(0, (h - length) / 2), Math.Min(peek, w), Math.Min(length, h)),
            NoteModel.DockRight => new Drawing.Rectangle(0, Math.Max(0, (h - length) / 2), Math.Min(peek, w), Math.Min(length, h)),
            NoteModel.DockTop => new Drawing.Rectangle(Math.Max(0, (w - length) / 2), Math.Max(0, h - peek), Math.Min(length, w), Math.Min(peek, h)),
            NoteModel.DockBottom => new Drawing.Rectangle(Math.Max(0, (w - length) / 2), 0, Math.Min(length, w), Math.Min(peek, h)),
            _ => Drawing.Rectangle.Empty,
        };
    }

    private Drawing.Rectangle GetDockPeekHitRect(Native.RECT wr, IntPtr hwnd)
    {
        var w = Math.Max(1, wr.Right - wr.Left);
        var h = Math.Max(1, wr.Bottom - wr.Top);
        var local = GetDockPeekLocalRect(w, h, hwnd);
        if (local.IsEmpty) return Drawing.Rectangle.Empty;
        const int margin = 4;
        return new Drawing.Rectangle(wr.Left + local.Left - margin, wr.Top + local.Top - margin, local.Width + margin * 2, local.Height + margin * 2);
    }

    private void ApplyDockPeekRegion()
    {
        if (_dockEdge == NoteModel.DockNone) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !Native.GetWindowRect(hwnd, out var wr)) return;
        var w = wr.Right - wr.Left;
        var h = wr.Bottom - wr.Top;
        if (w <= 0 || h <= 0) return;
        var local = GetDockPeekLocalRect(w, h, hwnd);
        if (local.IsEmpty) return;
        var rgn = Native.CreateRectRgn(local.Left, local.Top, local.Right, local.Bottom);
        Native.SetWindowRgn(hwnd, rgn, true);
    }

    private void ApplyDockClipToWorkArea()
    {
        if (_dockEdge == NoteModel.DockNone || _dockWorkAreaPx.Width <= 0 || _dockWorkAreaPx.Height <= 0) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !Native.GetWindowRect(hwnd, out var wr)) return;
        var w = wr.Right - wr.Left;
        var h = wr.Bottom - wr.Top;
        if (w <= 0 || h <= 0) return;

        var left = Math.Clamp(_dockWorkAreaPx.Left - wr.Left, 0, w);
        var top = Math.Clamp(_dockWorkAreaPx.Top - wr.Top, 0, h);
        var right = Math.Clamp(_dockWorkAreaPx.Right - wr.Left, 0, w);
        var bottom = Math.Clamp(_dockWorkAreaPx.Bottom - wr.Top, 0, h);

        if (right <= left || bottom <= top)
        {
            ApplyDockPeekRegion();
            return;
        }
        var rgn = Native.CreateRectRgn(left, top, right, bottom);
        Native.SetWindowRgn(hwnd, rgn, true);
    }

    private void ClearDockRegion()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            Native.SetWindowRgn(hwnd, IntPtr.Zero, true);
        }
    }

    private static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, [MarshalAs(UnmanagedType.Bool)] bool bRedraw);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect);

        [DllImport("user32.dll")]
        public static extern uint GetDpiForWindow(IntPtr hwnd);

        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TRANSPARENT = 0x00000020;
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOZORDER = 0x0004;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_FRAMECHANGED = 0x0020;

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    }

    // ---------------------------------------------------------------- 设置抽屉
    private void OpenDrawer(bool focusCountdown = false)
    {
        _drawerOpen = true;
        _dockLeaveSince = null;
        RefreshClickThroughState();
        PopulateDrawer();
        // 设置界面打开时隐藏底下的便签内容，让抽屉本身充当实时透明度预览，避免两层文字重叠。
        CardRoot.Visibility = Visibility.Collapsed;
        CardBorder.Background = Brushes.Transparent;
        DrawerHost.Visibility = Visibility.Visible;
        DrawerHost.Opacity = 0;
        DrawerHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        });
        DrawerScroll.ScrollToTop();

        if (focusCountdown)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                CountdownSection.BringIntoView();
                CountdownNameBox.Focus();
            }));
        }
    }

    private void PopulateDrawer()
    {
        _suppressDrawerEvents = true;
        try
        {
            BgOpacitySlider.Value = Math.Round(_note.BackgroundOpacity);
            TextOpacitySlider.Value = Math.Round(_note.TextOpacity);
            BgOpacityValue.Text = $"{Math.Round(_note.BackgroundOpacity):0}%";
            TextOpacityValue.Text = $"{Math.Round(_note.TextOpacity):0}%";
            PopulateClickThroughSettings();
            FontSizeText.Text = $"{_note.FontSize:0} px";
            FontMinusButton.IsEnabled = _note.FontSize > 12.01;
            FontPlusButton.IsEnabled = _note.FontSize < 23.99;

            CountdownNameBox.Text = _note.CountdownName ?? string.Empty;
            if (_note.CountdownTarget is DateTimeOffset target)
            {
                var local = target.ToLocalTime().DateTime;
                SetCountdownFields(CountdownFields, local);
            }
            else
            {
                SetCountdownFields(CountdownFields, DateTime.Now.Date.AddDays(1).AddHours(9));
            }

            CountdownMessage.Text = string.Empty;
            ActionMessage.Text = string.Empty;
            UpdateCountdownButtons();
            UpdateThemeSwatches();
            if (EdgeDockToggle != null)
            {
                EdgeDockToggle.IsChecked = App.Instance.Settings.EdgeDockEnabled;
            }
            UpdateDockHint();
        }
        finally
        {
            _suppressDrawerEvents = false;
        }
    }

    private void EdgeDockToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressDrawerEvents || !_isLoaded) return;
        var enabled = EdgeDockToggle.IsChecked == true;
        App.Instance.SetEdgeDockEnabled(enabled);
        UpdateDockHint();
    }

    private void OnEdgeDockSettingChanged()
    {
        if (!App.Instance.Settings.EdgeDockEnabled && _dockEdge != NoteModel.DockNone)
        {
            Undock(restorePreDockPosition: true);
        }
        if (EdgeDockToggle != null)
        {
            EdgeDockToggle.IsChecked = App.Instance.Settings.EdgeDockEnabled;
        }
        UpdateDockHint();
    }

    private void UpdateDockHint()
    {
        if (DockHint == null) return;
        if (!App.Instance.Settings.EdgeDockEnabled)
        {
            DockHint.Text = "已关闭：拖到屏幕边缘不会自动停靠";
        }
        else if (_dockEdge != NoteModel.DockNone)
        {
            DockHint.Text = _note.IsAlwaysOnTop
                ? "已停靠并置顶：鼠标移入边缘标签可展开"
                : "已停靠：鼠标移入边缘标签可展开";
        }
        else if (_note.IsAlwaysOnTop)
        {
            DockHint.Text = "已置顶：拖到屏幕边缘同样会停靠并自动隐藏";
        }
        else
        {
            DockHint.Text = "拖到屏幕边缘自动停靠，置顶时同样生效";
        }
    }

    private void CloseDrawer()
    {
        if (!_drawerOpen) return;
        _drawerOpen = false;
        DrawerHost.BeginAnimation(OpacityProperty, null);
        DrawerHost.Opacity = 1;
        DrawerHost.Visibility = Visibility.Collapsed;
        CardRoot.Visibility = Visibility.Visible;
        CardBorder.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        CountdownMessage.Text = string.Empty;
        ActionMessage.Text = string.Empty;
        UpdateCountdownCardMode();
        RefreshClickThroughState();
        App.Instance.SaveNow();
    }

    private void CloseDrawer_Click(object sender, RoutedEventArgs e)
    {
        CloseDrawer();
    }

    private void BgOpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressDrawerEvents || !_isLoaded || BgOpacityValue == null) return;
        var value = Math.Round(e.NewValue);
        _note.BackgroundOpacity = value;
        BgOpacityValue.Text = $"{value:0}%";
        UpdateClickThroughHint();
        ApplyTheme();
        RefreshClickThroughState();
        MarkDirty();
    }

    private void TextOpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressDrawerEvents || !_isLoaded || TextOpacityValue == null) return;
        var value = Math.Round(e.NewValue);
        _note.TextOpacity = value;
        TextOpacityValue.Text = $"{value:0}%";
        ApplyTheme();
        MarkDirty();
    }

    // ---------------------------------------------------------------- 低透明穿透

    private bool IsClickThroughThresholdReached =>
        _note.ClickThroughThreshold > 0 && _note.BackgroundOpacity + 0.001 < _note.ClickThroughThreshold;

    private void RefreshClickThroughState()
    {
        var should = _isLoaded && IsVisible && !_drawerOpen && IsClickThroughThresholdReached;
        if (!should)
        {
            _clickThroughActive = false;
            _clickThroughTimer.Stop();
            ApplyWindowClickThrough(false);
            return;
        }

        if (!_clickThroughActive)
        {
            _clickThroughActive = true;
            if (IsKeyboardFocusWithin) Keyboard.ClearFocus();
            _clickThroughTimer.Start();
        }
        UpdateClickThroughHitRegion();
    }

    private void OnClickThroughTimerTick(object? sender, EventArgs e)
    {
        if (!_clickThroughActive)
        {
            _clickThroughTimer.Stop();
            return;
        }
        UpdateClickThroughHitRegion();
    }

    private void UpdateClickThroughHitRegion()
    {
        // 鼠标位于顶部四个按钮上时恢复窗口点击，其余位置一律让鼠标穿透到下层窗口。
        ApplyWindowClickThrough(!IsCursorOverHeaderActionButton());
    }

    private bool IsCursorOverHeaderActionButton()
    {
        if (!Native.GetCursorPos(out var cursor)) return false;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !Native.GetWindowRect(hwnd, out var wr)) return false;

        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1;
        var screenPoint = new Point(cursor.X, cursor.Y);
        return IsScreenPointInsideButton(PinButton, screenPoint, wr, scaleX, scaleY)
            || IsScreenPointInsideButton(NewButton, screenPoint, wr, scaleX, scaleY)
            || IsScreenPointInsideButton(MenuButton, screenPoint, wr, scaleX, scaleY)
            || IsScreenPointInsideButton(CloseButton, screenPoint, wr, scaleX, scaleY);
    }

    private bool IsScreenPointInsideButton(FrameworkElement button, Point screenPoint, Native.RECT windowRect, double scaleX, double scaleY)
    {
        if (!button.IsVisible || button.ActualWidth <= 0 || button.ActualHeight <= 0) return false;
        var topLeftLocal = button.TransformToAncestor(this).Transform(new Point(0, 0));
        var bottomRightLocal = button.TransformToAncestor(this).Transform(new Point(button.ActualWidth, button.ActualHeight));
        var left = windowRect.Left + topLeftLocal.X * scaleX;
        var top = windowRect.Top + topLeftLocal.Y * scaleY;
        var right = windowRect.Left + bottomRightLocal.X * scaleX;
        var bottom = windowRect.Top + bottomRightLocal.Y * scaleY;
        return screenPoint.X >= left && screenPoint.X <= right
            && screenPoint.Y >= top && screenPoint.Y <= bottom;
    }

    private void ApplyWindowClickThrough(bool enabled)
    {
        if (_windowClickThroughApplied == enabled) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        var exStyle = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
        var newStyle = enabled
            ? exStyle | Native.WS_EX_TRANSPARENT
            : exStyle & ~Native.WS_EX_TRANSPARENT;
        if (newStyle == exStyle)
        {
            _windowClickThroughApplied = enabled;
            return;
        }

        Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, newStyle);
        // 让扩展样式立即生效，同时不改变窗口位置、尺寸和 Z 序。
        Native.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_FRAMECHANGED);
        _windowClickThroughApplied = enabled;
    }

    private void PopulateClickThroughSettings()
    {
        var threshold = Math.Round(_note.ClickThroughThreshold);
        ClickThroughThresholdText.Text = threshold <= 0 ? "关闭" : $"{threshold:0}%";
        ClickThroughMinusButton.IsEnabled = threshold > 0;
        ClickThroughPlusButton.IsEnabled = threshold < 100;
        UpdateClickThroughHint();
    }

    private void UpdateClickThroughHint()
    {
        if (ClickThroughHint == null) return;
        var threshold = Math.Round(_note.ClickThroughThreshold);
        if (threshold <= 0)
        {
            ClickThroughHint.Text = "已关闭：整张便签均可点击";
        }
        else if (_note.BackgroundOpacity + 0.001 < threshold)
        {
            ClickThroughHint.Text = $"当前背景 {Math.Round(_note.BackgroundOpacity):0}% 低于阈值；返回便签后仅顶部 4 个按钮可点击，其余区域可穿透操作下层窗口";
        }
        else
        {
            ClickThroughHint.Text = $"背景不透明度低于 {threshold:0}% 时仅顶部 4 个按钮可点击，其余区域可穿透操作下层软件；0 为关闭";
        }
    }

    private void ClickThroughMinusButton_Click(object sender, RoutedEventArgs e)
    {
        ChangeClickThroughThreshold(-5);
    }

    private void ClickThroughPlusButton_Click(object sender, RoutedEventArgs e)
    {
        ChangeClickThroughThreshold(5);
    }

    private void ChangeClickThroughThreshold(int delta)
    {
        var value = Math.Clamp(Math.Round(_note.ClickThroughThreshold) + delta, 0, 100);
        if (Math.Abs(value - _note.ClickThroughThreshold) < 0.01) return;
        _note.ClickThroughThreshold = value;
        PopulateClickThroughSettings();
        RefreshClickThroughState();
        MarkDirty();
    }

    private void FontMinusButton_Click(object sender, RoutedEventArgs e)
    {
        ChangeFontSize(-1);
    }

    private void FontPlusButton_Click(object sender, RoutedEventArgs e)
    {
        ChangeFontSize(1);
    }

    private void ChangeFontSize(int delta)
    {
        var size = Math.Clamp(Math.Round(_note.FontSize + delta), 12, 24);
        if (Math.Abs(size - _note.FontSize) < 0.01) return;
        _note.FontSize = size;
        ApplyFontSize();
        MarkDirty();
    }

    private void ApplyFontSize()
    {
        var size = Math.Clamp(_note.FontSize, 12, 24);
        BodyBox.FontSize = size;
        FontSizeText.Text = $"{size:0} px";
        FontMinusButton.IsEnabled = size > 12.01;
        FontPlusButton.IsEnabled = size < 23.99;
        RebuildChecklist();
    }

    // ---------------------------------------------------------------- 抽屉操作

    private void DuplicateButton_Click(object sender, RoutedEventArgs e)
    {
        CloseDrawer();
        App.Instance.CreateNewNote(_note);
    }

    private void ExportTxtButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "导出便签为文本",
            Filter = "文本文件 (*.txt)|*.txt",
            FileName = SanitizeFileName(_note.DisplayTitle) + ".txt",
            DefaultExt = ".txt",
            AddExtension = true,
            OverwritePrompt = true,
        };
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (System.IO.Directory.Exists(desktop)) dialog.InitialDirectory = desktop;

        if (dialog.ShowDialog(this) != true) return;

        try
        {
            System.IO.File.WriteAllText(dialog.FileName, DataService.BuildTextExport(_note), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            ShowActionMessage("已导出：" + Path.GetFileName(dialog.FileName), isError: false);
        }
        catch (Exception ex)
        {
            DataService.LogError("导出 TXT 失败", ex);
            ShowActionMessage("导出失败：" + ex.Message, isError: true);
        }
    }

    private void TrashButton_Click(object sender, RoutedEventArgs e)
    {
        App.Instance.MoveToTrash(_note);
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder();
        foreach (var ch in name.Trim())
        {
            builder.Append(invalid.Contains(ch) ? '_' : ch);
        }
        var result = builder.ToString().Trim(' ', '.');
        if (string.IsNullOrWhiteSpace(result)) result = "便签";
        if (result.Length > 40) result = result[..40];
        return result;
    }
}