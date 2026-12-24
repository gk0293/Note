using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace ShiGuangNotes.Models;

public sealed class NoteModel : INotifyPropertyChanged
{
    private string _id = Guid.NewGuid().ToString("N");
    private string _title = string.Empty;
    private string _content = string.Empty;
    private string _themeId = "warm";
    private double _backgroundOpacity = 100;
    private double _textOpacity = 100;
    private double _clickThroughThreshold = 20;
    private double _fontSize = 15;
    private bool _isAlwaysOnTop;
    private DateTimeOffset _createdAt = DateTimeOffset.Now;
    private DateTimeOffset _updatedAt = DateTimeOffset.Now;
    private string _countdownName = string.Empty;
    private DateTimeOffset? _countdownTarget;
    private bool _countdownNotified;
    private bool _isDeleted;
    private DateTimeOffset? _deletedAt;
    private bool _isOpen;
    private double? _windowLeft;
    private double? _windowTop;
    private double _windowWidth = DefaultWindowWidth;
    private double _windowHeight = DefaultWindowHeight;
    private string _dockEdge = DockNone;
    private List<ChecklistItem> _checklist = new();

    public const string DockNone = "none";
    public const string DockLeft = "left";
    public const string DockRight = "right";
    public const string DockTop = "top";
    public const string DockBottom = "bottom";

    public const double DefaultWindowWidth = 420;
    public const double DefaultWindowHeight = 540;
    public const double MinWindowWidth = 260;
    public const double MaxWindowWidth = 1100;
    public const double MinWindowHeight = 180;
    public const double MaxWindowHeight = 1300;

    public static string NormalizeDockEdge(string? edge)
    {
        return edge?.Trim().ToLowerInvariant() switch
        {
            DockLeft => DockLeft,
            DockRight => DockRight,
            DockTop => DockTop,
            DockBottom => DockBottom,
            _ => DockNone,
        };
    }

    public string Id { get => _id; set => SetField(ref _id, value); }
    public string Title { get => _title; set => SetField(ref _title, value ?? string.Empty); }
    public string Content { get => _content; set => SetField(ref _content, value ?? string.Empty); }
    public string ThemeId { get => _themeId; set => SetField(ref _themeId, value ?? "warm"); }
    public double BackgroundOpacity { get => _backgroundOpacity; set => SetField(ref _backgroundOpacity, Math.Clamp(value, 0, 100)); }
    public double TextOpacity { get => _textOpacity; set => SetField(ref _textOpacity, Math.Clamp(value, 0, 100)); }
    public double ClickThroughThreshold { get => _clickThroughThreshold; set => SetField(ref _clickThroughThreshold, Math.Clamp(value, 0, 100)); }
    public double FontSize { get => _fontSize; set => SetField(ref _fontSize, Math.Clamp(value, 12, 24)); }
    public bool IsAlwaysOnTop { get => _isAlwaysOnTop; set => SetField(ref _isAlwaysOnTop, value); }
    public DateTimeOffset CreatedAt { get => _createdAt; set => SetField(ref _createdAt, value); }
    public DateTimeOffset UpdatedAt { get => _updatedAt; set => SetField(ref _updatedAt, value); }

    public string CountdownName { get => _countdownName; set => SetField(ref _countdownName, value ?? string.Empty); }
    public DateTimeOffset? CountdownTarget { get => _countdownTarget; set => SetField(ref _countdownTarget, value); }
    public bool CountdownNotified { get => _countdownNotified; set => SetField(ref _countdownNotified, value); }

    public bool IsDeleted { get => _isDeleted; set => SetField(ref _isDeleted, value); }
    public DateTimeOffset? DeletedAt { get => _deletedAt; set => SetField(ref _deletedAt, value); }
    public bool IsOpen { get => _isOpen; set => SetField(ref _isOpen, value); }

    public double? WindowLeft { get => _windowLeft; set => SetField(ref _windowLeft, value); }
    public double? WindowTop { get => _windowTop; set => SetField(ref _windowTop, value); }
    public double WindowWidth { get => _windowWidth; set => SetField(ref _windowWidth, Math.Clamp(value, MinWindowWidth, MaxWindowWidth)); }
    public double WindowHeight { get => _windowHeight; set => SetField(ref _windowHeight, Math.Clamp(value, MinWindowHeight, MaxWindowHeight)); }
    public string DockEdge { get => _dockEdge; set => SetField(ref _dockEdge, NormalizeDockEdge(value)); }

    public List<ChecklistItem> Checklist
    {
        get => _checklist;
        set => SetField(ref _checklist, value ?? new List<ChecklistItem>());
    }

    [JsonIgnore]
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? "无标题便签" : Title.Trim();

    [JsonIgnore]
    public string DisplayCountdownName => string.IsNullOrWhiteSpace(CountdownName) ? "目标时刻" : CountdownName.Trim();

    [JsonIgnore]
    public bool HasCountdown => CountdownTarget.HasValue;

    public event PropertyChangedEventHandler? PropertyChanged;

    public NoteModel CloneAsNew(string? title = null)
    {
        var copy = new NoteModel
        {
            Title = title ?? Title,
            Content = Content,
            ThemeId = ThemeId,
            BackgroundOpacity = BackgroundOpacity,
            TextOpacity = TextOpacity,
            ClickThroughThreshold = ClickThroughThreshold,
            FontSize = FontSize,
            IsAlwaysOnTop = IsAlwaysOnTop,
            CreatedAt = DateTimeOffset.Now,
            UpdatedAt = DateTimeOffset.Now,
            CountdownName = CountdownName,
            CountdownTarget = CountdownTarget,
            CountdownNotified = false,
            IsDeleted = false,
            DeletedAt = null,
            IsOpen = true,
            WindowLeft = null,
            WindowTop = null,
            WindowWidth = WindowWidth,
            WindowHeight = WindowHeight,
            Checklist = Checklist.Select(i => i.CloneAsNew()).ToList(),
        };
        return copy;
    }

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(Id)) Id = Guid.NewGuid().ToString("N");
        ThemeId = NoteThemes.Get(ThemeId).Id;
        BackgroundOpacity = Math.Clamp(BackgroundOpacity, 0, 100);
        TextOpacity = Math.Clamp(TextOpacity, 0, 100);
        ClickThroughThreshold = Math.Clamp(ClickThroughThreshold, 0, 100);
        FontSize = Math.Clamp(FontSize, 12, 24);
        WindowWidth = Math.Clamp(WindowWidth <= 0 ? DefaultWindowWidth : WindowWidth, MinWindowWidth, MaxWindowWidth);
        WindowHeight = Math.Clamp(WindowHeight <= 0 ? DefaultWindowHeight : WindowHeight, MinWindowHeight, MaxWindowHeight);
        DockEdge = NormalizeDockEdge(DockEdge);
        if (Checklist == null) Checklist = new List<ChecklistItem>();
        var now = DateTimeOffset.Now;
        foreach (var item in Checklist)
        {
            if (string.IsNullOrWhiteSpace(item.Id)) item.Id = Guid.NewGuid().ToString("N");
            item.Repeat = ChecklistItem.NormalizeRepeat(item.Repeat);
            item.ResetIfPeriodChanged(now);
        }
        if (UpdatedAt == default) UpdatedAt = CreatedAt;
        if (CreatedAt == default) CreatedAt = DateTimeOffset.Now;
    }

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}