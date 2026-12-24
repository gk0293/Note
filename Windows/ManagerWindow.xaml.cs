using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using ShiGuangNotes.Models;
using ShiGuangNotes.Services;
using Path = System.IO.Path;

namespace ShiGuangNotes.Windows;

public partial class ManagerWindow : Window
{
    private readonly DispatcherTimer _toastTimer;
    private string _filter = "all";
    private Action? _confirmAction;
    private Action? _emptyAction;
    private bool _allowClose;

    public ManagerWindow()
    {
        InitializeComponent();

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastBorder.Visibility = Visibility.Collapsed;
        };

        SearchBox.GotKeyboardFocus += (_, _) => UpdateSearchUi();
        SearchBox.LostKeyboardFocus += (_, _) => UpdateSearchUi();

        Loaded += (_, _) =>
        {
            UpdateSearchUi();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(RefreshView));
        };
        Closing += OnManagerClosing;
    }

    public void CloseForGood()
    {
        if (_allowClose) return;
        _allowClose = true;
        _toastTimer.Stop();
        Close();
    }

    public void HideManager()
    {
        ConfirmOverlay.Visibility = Visibility.Collapsed;
        _confirmAction = null;
        Hide();
        App.Instance.OnManagerHidden();
    }

    private void OnManagerClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose) return;
        e.Cancel = true;
        HideManager();
    }

    private void DragArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        try
        {
            DragMove();
        }
        catch
        {
            // 忽略拖动被打断的情况。
        }
    }

    private void CloseManager_Click(object sender, RoutedEventArgs e)
    {
        HideManager();
    }

    private void ManagerWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (ConfirmOverlay.Visibility == Visibility.Visible) CloseConfirm();
            else HideManager();
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        if (e.Key == Key.F)
        {
            e.Handled = true;
            SearchBox.Focus();
            SearchBox.SelectAll();
        }
        else if (e.Key == Key.N)
        {
            e.Handled = true;
            App.Instance.CreateNewNote();
        }
    }

    // ---------------------------------------------------------------- 列表刷新

    public void RefreshView()
    {
        if (!IsLoaded || !IsVisible) return;

        var notes = App.Instance.Notes;
        var active = notes.Where(n => !n.IsDeleted).ToList();
        var deleted = notes.Where(n => n.IsDeleted).ToList();
        var now = DateTimeOffset.Now;

        AllCountText.Text = active.Count.ToString(CultureInfo.InvariantCulture);
        PinnedCountText.Text = active.Count(n => n.IsAlwaysOnTop).ToString(CultureInfo.InvariantCulture);
        CountdownCountText.Text = active.Count(n => n.HasCountdown).ToString(CultureInfo.InvariantCulture);
        TrashCountText.Text = deleted.Count.ToString(CultureInfo.InvariantCulture);

        AutoStartToggle.IsChecked = App.Instance.Settings.AutoStart;

        var query = SearchBox.Text.Trim();
        UpdateSearchUi();

        IEnumerable<NoteModel> source = _filter == "trash" ? deleted : active;
        if (_filter == "pinned") source = source.Where(n => n.IsAlwaysOnTop);
        if (_filter == "countdown") source = source.Where(n => n.HasCountdown);
        if (query.Length > 0) source = source.Where(n => MatchesQuery(n, query));

        var list = source.ToList();
        switch (_filter)
        {
            case "countdown":
                list = list
                    .OrderBy(n => n.CountdownTarget.HasValue && n.CountdownTarget.Value > now ? 0 : 1)
                    .ThenBy(n => n.CountdownTarget)
                    .ToList();
                break;
            case "trash":
                list = list.OrderByDescending(n => n.DeletedAt ?? DateTimeOffset.MinValue).ToList();
                break;
            default:
                list = list.OrderByDescending(n => n.UpdatedAt).ToList();
                break;
        }

        var (title, baseSubtitle) = _filter switch
        {
            "pinned" => ("置顶屏幕", $"{active.Count(n => n.IsAlwaysOnTop)} 张便签固定在屏幕最前"),
            "countdown" => ("含倒计时", "重要时刻，一目了然"),
            "trash" => ("回收站", "删除的便签会暂存在这里，可随时恢复"),
            _ => ("全部便签", $"共 {active.Count} 张 · {active.Count(n => n.IsOpen)} 张正在显示"),
        };

        PageTitle.Text = title;
        PageSubtitle.Text = query.Length > 0
            ? $"{baseSubtitle} · 搜索「{Shorten(query, 16)}」找到 {list.Count} 张"
            : baseSubtitle;

        EmptyTrashButton.Visibility = _filter == "trash" && deleted.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        CardsPanel.Children.Clear();
        foreach (var note in list)
        {
            CardsPanel.Children.Add(BuildCard(note));
        }

        if (list.Count == 0)
        {
            CardsScroll.Visibility = Visibility.Collapsed;
            EmptyState.Visibility = Visibility.Visible;
            ConfigureEmptyState(query);
        }
        else
        {
            EmptyState.Visibility = Visibility.Collapsed;
            CardsScroll.Visibility = Visibility.Visible;
        }
    }

    private void ConfigureEmptyState(string query)
    {
        string icon;
        string title;
        string subtitle;
        string? actionLabel = null;
        Action? action = null;

        if (query.Length > 0)
        {
            icon = "\uE721";
            title = "没有找到匹配的便签";
            subtitle = $"没有与「{Shorten(query, 18)}」匹配的内容，换个关键词试试。";
            actionLabel = "清空搜索";
            action = () =>
            {
                SearchBox.Text = string.Empty;
                SearchBox.Focus();
            };
        }
        else
        {
            switch (_filter)
            {
                case "trash":
                    icon = "\uE74D";
                    title = "回收站是空的";
                    subtitle = "删除的便签会暂存在这里，随时可以恢复。";
                    break;
                case "pinned":
                    icon = "\uE718";
                    title = "还没有置顶的便签";
                    subtitle = "打开一张便签，点亮右上角的图钉，就能让它固定在屏幕最前。";
                    actionLabel = "查看全部便签";
                    action = () => AllRadio.IsChecked = true;
                    break;
                case "countdown":
                    icon = "\uE823";
                    title = "还没有倒计时便签";
                    subtitle = "在便签的「⋯」设置面板里添加目标日期，重要时刻一目了然。";
                    actionLabel = "查看全部便签";
                    action = () => AllRadio.IsChecked = true;
                    break;
                default:
                    icon = "\uE70B";
                    title = "开始第一张便签";
                    subtitle = "记录灵感、待办和重要日子。所有内容都会自动保存在本机。";
                    actionLabel = "＋ 新建便签";
                    action = () => App.Instance.CreateNewNote();
                    break;
            }
        }

        EmptyIcon.Text = icon;
        EmptyTitle.Text = title;
        EmptySubtitle.Text = subtitle;
        _emptyAction = action;
        if (actionLabel == null)
        {
            EmptyActionButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            EmptyActionButton.Content = actionLabel;
            EmptyActionButton.Visibility = Visibility.Visible;
        }
    }

    private void EmptyAction_Click(object sender, RoutedEventArgs e)
    {
        _emptyAction?.Invoke();
    }

    private static bool MatchesQuery(NoteModel note, string query)
    {
        var tokens = query.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0) return true;

        var haystack = string.Join("\n", new[]
        {
            note.Title,
            note.Content,
            note.CountdownName,
            string.Join("\n", note.Checklist.Select(i => i.Text)),
        });

        return tokens.All(token => haystack.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    private static string Shorten(string value, int maxLength)
    {
        value = value.Trim();
        return value.Length <= maxLength ? value : value[..maxLength] + "…";
    }

    // ---------------------------------------------------------------- 卡片构建

    private Border BuildCard(NoteModel note)
    {
        var theme = NoteThemes.Get(note.ThemeId);
        var ink = new SolidColorBrush(theme.Text);
        var muted = new SolidColorBrush(theme.Muted);
        var accent = new SolidColorBrush(theme.Accent);
        var danger = new SolidColorBrush(theme.IsDark ? Color.FromRgb(0xFF, 0x9C, 0x8E) : Color.FromRgb(0xB3, 0x48, 0x3C));
        var surface = new SolidColorBrush(theme.Surface);
        var normalBorder = new SolidColorBrush(theme.Border);
        var previewBrush = new SolidColorBrush(WithAlpha(theme.Text, 0.72));
        var emptyPreviewBrush = new SolidColorBrush(WithAlpha(theme.Text, 0.45));
        var isTrash = _filter == "trash";

        var shadow = new DropShadowEffect
        {
            BlurRadius = 16,
            ShadowDepth = 4,
            Direction = 270,
            Opacity = 0.10,
            Color = Colors.Black,
        };

        var card = new Border
        {
            Width = 232,
            Height = 188,
            Margin = new Thickness(0, 0, 14, 14),
            CornerRadius = new CornerRadius(18),
            Background = new SolidColorBrush(theme.Bg),
            BorderBrush = normalBorder,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(15, 12, 13, 9),
            Cursor = isTrash ? Cursors.Arrow : Cursors.Hand,
            Effect = shadow,
            ToolTip = null,
        };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });      // 状态
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });      // 标题
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 正文预览
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });      // 倒计时 / 待办摘要
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });      // 页脚

        // --- 第 0 行：状态徽标 + 置顶标识
        var topRow = new Grid { Height = 21 };
        var isDocked = !isTrash && note.IsOpen && NoteModel.NormalizeDockEdge(note.DockEdge) != NoteModel.DockNone;
        var status = isTrash ? "回收站" : isDocked ? "已停靠" : note.IsOpen ? "显示中" : "已收起";
        var statusDotColor = !isTrash && note.IsOpen ? theme.Accent : theme.Muted;
        var pillContent = new StackPanel { Orientation = Orientation.Horizontal };
        pillContent.Children.Add(new Ellipse
        {
            Width = 5,
            Height = 5,
            Fill = new SolidColorBrush(statusDotColor),
            Margin = new Thickness(0, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        pillContent.Children.Add(new TextBlock
        {
            Text = status,
            FontSize = 10,
            FontWeight = FontWeights.Medium,
            Foreground = muted,
            VerticalAlignment = VerticalAlignment.Center,
        });
        var statusPill = new Border
        {
            Background = surface,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(7, 2.5, 8, 2.5),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Child = pillContent,
        };
        topRow.Children.Add(statusPill);

        if (note.IsAlwaysOnTop && !isTrash)
        {
            topRow.Children.Add(new TextBlock
            {
                Text = "\uE718",
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 11.5,
                Foreground = accent,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "已置顶屏幕",
            });
        }
        Grid.SetRow(topRow, 0);
        grid.Children.Add(topRow);

        // --- 第 1 行：标题
        var titleText = new TextBlock
        {
            Text = note.DisplayTitle,
            FontSize = 15.5,
            FontWeight = FontWeights.Bold,
            Foreground = ink,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 7, 0, 0),
            ToolTip = note.DisplayTitle,
        };
        Grid.SetRow(titleText, 1);
        grid.Children.Add(titleText);

        // --- 第 2 行：正文预览
        var preview = BuildPreview(note);
        var previewText = new TextBlock
        {
            Text = string.IsNullOrEmpty(preview) ? "暂无正文，点击开始记录" : preview,
            FontSize = 11.5,
            Foreground = string.IsNullOrEmpty(preview) ? emptyPreviewBrush : previewBrush,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 17.5,
            MaxHeight = 37,
            Margin = new Thickness(0, 5, 0, 2),
            VerticalAlignment = VerticalAlignment.Top,
        };
        Grid.SetRow(previewText, 2);
        grid.Children.Add(previewText);

        // --- 第 3 行：倒计时或待办摘要
        FrameworkElement meta = BuildCardMeta(note, theme, accent, muted, surface);
        Grid.SetRow(meta, 3);
        grid.Children.Add(meta);

        // --- 第 4 行：分隔线与页脚
        var footer = new StackPanel();
        footer.Children.Add(new Border
        {
            Height = 1,
            Background = new SolidColorBrush(WithAlpha(theme.Border, 0.95)),
            Margin = new Thickness(0, 2, 0, 5),
        });

        var footerRow = new Grid { Height = 26 };
        var created = new TextBlock
        {
            Text = $"{note.CreatedAt.ToLocalTime():MM.dd} 创建",
            FontSize = 10.5,
            Foreground = muted,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = $"创建于 {note.CreatedAt.ToLocalTime():yyyy.MM.dd HH:mm}\n最后编辑 {note.UpdatedAt.ToLocalTime():yyyy.MM.dd HH:mm}",
        };
        footerRow.Children.Add(created);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };

        if (isTrash)
        {
            actions.Children.Add(MakeCardTextButton("彻底删除", danger, "永久删除，无法恢复", (_, e) =>
            {
                e.Handled = true;
                AskConfirm(
                    "彻底删除这张便签？",
                    $"「{note.DisplayTitle}」将被永久删除，无法恢复。",
                    "彻底删除",
                    "\uE74D",
                    () => App.Instance.DeletePermanently(note));
            }));
            actions.Children.Add(MakeCardTextButton("恢复", accent, "恢复并打开便签", (_, e) =>
            {
                e.Handled = true;
                App.Instance.RestoreNote(note);
            }));
        }
        else
        {
            actions.Children.Add(MakeCardIconButton("\uE74D", muted, "移入回收站", (_, e) =>
            {
                e.Handled = true;
                App.Instance.MoveToTrash(note);
            }));
            actions.Children.Add(MakeCardTextButton("打开", accent, "打开这张便签", (_, e) =>
            {
                e.Handled = true;
                App.Instance.ShowNote(note, activate: true);
            }));
        }

        footerRow.Children.Add(actions);
        footer.Children.Add(footerRow);
        Grid.SetRow(footer, 4);
        grid.Children.Add(footer);

        card.Child = grid;

        if (!isTrash)
        {
            card.MouseLeftButtonUp += (_, e) =>
            {
                if (e.Handled) return;
                App.Instance.ShowNote(note, activate: true);
            };
            card.MouseEnter += (_, _) =>
            {
                card.BorderBrush = new SolidColorBrush(theme.Accent);
                shadow.Opacity = 0.20;
                shadow.BlurRadius = 22;
            };
            card.MouseLeave += (_, _) =>
            {
                card.BorderBrush = normalBorder;
                shadow.Opacity = 0.10;
                shadow.BlurRadius = 16;
            };
        }

        return card;
    }

    private FrameworkElement BuildCardMeta(NoteModel note, NoteTheme theme, Brush accent, Brush muted, Brush surface)
    {
        var container = new Grid { Height = 25, Margin = new Thickness(0, 2, 0, 0) };

        if (note.CountdownTarget is DateTimeOffset target)
        {
            var now = DateTimeOffset.Now;
            var expired = now >= target;
            var diff = expired ? now - target : target - now;
            string text;
            if (expired)
            {
                text = "倒计时已结束";
            }
            else
            {
                var days = (long)Math.Floor(diff.TotalDays);
                text = days > 0
                    ? $"还有 {days} 天 {diff.Hours:00}:{diff.Minutes:00}"
                    : $"还有 {diff.Hours:00}:{diff.Minutes:00}:{diff.Seconds:00}";
            }

            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock
            {
                Text = "\uE823",
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 10,
                Foreground = expired ? muted : accent,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0),
            });
            content.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = expired ? muted : accent,
                VerticalAlignment = VerticalAlignment.Center,
            });

            var pill = new Border
            {
                Background = surface,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 3.5, 9, 3.5),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Child = content,
                ToolTip = $"距离「{note.DisplayCountdownName}」目标时间：{target.ToLocalTime():yyyy-MM-dd HH:mm}",
            };
            container.Children.Add(pill);
        }
        else if (note.Checklist.Count > 0)
        {
            var done = note.Checklist.Count(i => i.IsDone);
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock
            {
                Text = "\uE73E",
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 10,
                Foreground = muted,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0),
            });
            content.Children.Add(new TextBlock
            {
                Text = $"待办 {done} / {note.Checklist.Count}",
                FontSize = 10.5,
                Foreground = muted,
                VerticalAlignment = VerticalAlignment.Center,
            });
            container.Children.Add(new Border
            {
                Background = surface,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 3.5, 9, 3.5),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Child = content,
            });
        }

        return container;
    }

    private static string BuildPreview(NoteModel note)
    {
        var builder = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(note.Content))
        {
            var previousWasSpace = false;
            foreach (var ch in note.Content.Trim())
            {
                if (ch == '\r') continue;
                if (char.IsWhiteSpace(ch))
                {
                    if (!previousWasSpace) builder.Append(' ');
                    previousWasSpace = true;
                }
                else
                {
                    builder.Append(ch);
                    previousWasSpace = false;
                }
            }
        }
        else if (note.Checklist.Count > 0)
        {
            builder.Append("待办：");
            builder.Append(string.Join("；", note.Checklist
                .Where(i => !string.IsNullOrWhiteSpace(i.Text))
                .Take(3)
                .Select(i => (i.IsDone ? "✓ " : string.Empty) + i.Text.Trim())));
        }

        var text = builder.ToString().Trim();
        if (text.Length == 0) return string.Empty;
        return text.Length <= 44 ? text : text[..44].TrimEnd() + "…";
    }

    private Button MakeCardTextButton(string text, Brush foreground, string tooltip, RoutedEventHandler onClick)
    {
        var button = new Button
        {
            Style = (Style)FindResource("CardTextButton"),
            Content = text,
            Foreground = foreground,
            ToolTip = tooltip,
            VerticalAlignment = VerticalAlignment.Center,
        };
        button.Click += onClick;
        return button;
    }

    private Button MakeCardIconButton(string glyph, Brush foreground, string tooltip, RoutedEventHandler onClick)
    {
        var button = new Button
        {
            Style = (Style)FindResource("CardIconButton"),
            Content = new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 10.5,
            },
            Foreground = foreground,
            ToolTip = tooltip,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 2, 0),
        };
        button.Click += onClick;
        return button;
    }

    private static Color WithAlpha(Color color, double alpha)
    {
        return Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), color.R, color.G, color.B);
    }

    // ---------------------------------------------------------------- 筛选与搜索

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _filter = (sender as FrameworkElement)?.Tag as string ?? "all";
        CardsScroll.ScrollToTop();
        RefreshView();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (SearchPlaceholder == null || ClearSearchButton == null) return;
        UpdateSearchUi();
        if (IsLoaded)
        {
            CardsScroll.ScrollToTop();
            RefreshView();
        }
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        SearchBox.Focus();
    }

    private void UpdateSearchUi()
    {
        if (SearchPlaceholder == null || ClearSearchButton == null || SearchBox == null) return;
        var hasText = !string.IsNullOrEmpty(SearchBox.Text);
        SearchPlaceholder.Visibility = !hasText && !SearchBox.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
        ClearSearchButton.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- 操作

    private void NewNote_Click(object sender, RoutedEventArgs e)
    {
        App.Instance.CreateNewNote();
    }

    private void ShowAll_Click(object sender, RoutedEventArgs e)
    {
        var count = App.Instance.ShowAllNotes();
        if (count == 0)
        {
            ShowToast("还没有可以显示的便签，先新建一张吧");
        }
        else
        {
            ShowToast($"已显示 {count} 张便签");
        }
    }

    private void ExportBackup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "导出拾光便签备份",
            Filter = "拾光便签备份 (*.json)|*.json",
            FileName = $"拾光便签备份_{DateTime.Now:yyyyMMdd_HHmm}.json",
            DefaultExt = ".json",
            AddExtension = true,
            OverwritePrompt = true,
        };
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (System.IO.Directory.Exists(desktop)) dialog.InitialDirectory = desktop;

        if (dialog.ShowDialog(this) != true) return;

        try
        {
            App.Instance.ExportBackup(dialog.FileName);
            ShowToast("备份已导出：" + Path.GetFileName(dialog.FileName));
        }
        catch (Exception ex)
        {
            DataService.LogError("导出备份失败", ex);
            ShowToast("导出备份失败：" + ex.Message, isError: true);
        }
    }

    private void ImportBackup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "导入拾光便签备份",
            Filter = "拾光便签备份 (*.json)|*.json|所有文件 (*.*)|*.*",
            Multiselect = false,
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) != true) return;

        try
        {
            var count = App.Instance.ImportBackup(dialog.FileName);
            RefreshView();
            ShowToast($"已导入 {count} 张便签，已放入「全部便签」列表");
        }
        catch (Exception ex)
        {
            DataService.LogError("导入备份失败", ex);
            ShowToast("导入失败：请确认选择的是拾光便签备份文件", isError: true);
        }
    }

    private void EmptyTrash_Click(object sender, RoutedEventArgs e)
    {
        var count = App.Instance.Notes.Count(n => n.IsDeleted);
        if (count == 0) return;
        AskConfirm(
            "清空回收站？",
            $"将永久删除回收站中的 {count} 张便签，此操作无法撤销。",
            "清空回收站",
            "\uE74D",
            () =>
            {
                App.Instance.EmptyTrash();
                ShowToast("回收站已清空");
            });
    }

    private void AutoStartToggle_Click(object sender, RoutedEventArgs e)
    {
        var enabled = AutoStartToggle.IsChecked == true;
        if (!App.Instance.SetAutoStart(enabled))
        {
            AutoStartToggle.IsChecked = !enabled;
            ShowToast("开机自启设置失败，请检查安全软件是否拦截了启动项", isError: true);
            return;
        }
        ShowToast(enabled ? "已开启开机自启，下次登录 Windows 时会自动运行" : "已关闭开机自启");
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        AskConfirm(
            "退出拾光便签？",
            "便签内容和设置已自动保存。退出后程序会从托盘移除，再次打开时会恢复当前未收起的便签。",
            "退出程序",
            "\uE7E8",
            () => App.Instance.ExitApp());
    }

    // ---------------------------------------------------------------- 确认弹窗与轻提示

    private void AskConfirm(string title, string message, string confirmLabel, string iconGlyph, Action action)
    {
        _confirmAction = action;
        ConfirmTitle.Text = title;
        ConfirmMessage.Text = message;
        ConfirmActionButton.Content = confirmLabel;
        ConfirmIcon.Text = iconGlyph;
        ConfirmOverlay.Visibility = Visibility.Visible;
    }

    private void CloseConfirm()
    {
        ConfirmOverlay.Visibility = Visibility.Collapsed;
        _confirmAction = null;
    }

    private void ConfirmCancel_Click(object sender, RoutedEventArgs e)
    {
        CloseConfirm();
    }

    private void ConfirmAction_Click(object sender, RoutedEventArgs e)
    {
        var action = _confirmAction;
        CloseConfirm();
        action?.Invoke();
    }

    public void ShowToast(string message, bool isError = false)
    {
        ToastText.Text = message;
        ToastBorder.Background = new SolidColorBrush(isError ? Color.FromRgb(0xA5, 0x3A, 0x30) : Color.FromRgb(0x26, 0x33, 0x2F));
        ToastBorder.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }
}