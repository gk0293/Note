using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace ShiGuangNotes.Models;

public sealed class ChecklistItem : INotifyPropertyChanged
{
    public const string RepeatNone = "none";
    public const string RepeatDaily = "daily";
    public const string RepeatWeekly = "weekly";
    public const string RepeatMonthly = "monthly";

    private string _text = string.Empty;
    private bool _isDone;
    private string _repeat = RepeatNone;
    private string _completedPeriodKey = string.Empty;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Text
    {
        get => _text;
        set => SetField(ref _text, value ?? string.Empty);
    }

    public bool IsDone
    {
        get => _isDone;
        set => SetField(ref _isDone, value);
    }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;

    /// <summary>none / daily / weekly / monthly。</summary>
    public string Repeat
    {
        get => _repeat;
        set => SetField(ref _repeat, NormalizeRepeat(value));
    }

    /// <summary>最近一次勾选完成所属周期，用于跨日/跨周/跨月后自动重置。</summary>
    public string CompletedPeriodKey
    {
        get => _completedPeriodKey;
        set => SetField(ref _completedPeriodKey, value ?? string.Empty);
    }

    [JsonIgnore]
    public bool IsRecurring => !string.Equals(_repeat, RepeatNone, StringComparison.Ordinal);

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>复制任务内容并分配新 Id，用于复制便签或导入备份。</summary>
    public ChecklistItem CloneAsNew()
    {
        return new ChecklistItem
        {
            Text = Text,
            IsDone = IsDone,
            Repeat = Repeat,
            CompletedPeriodKey = CompletedPeriodKey,
            CreatedAt = CreatedAt,
        };
    }

    public static string NormalizeRepeat(string? repeat)
    {
        return (repeat ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            RepeatDaily => RepeatDaily,
            RepeatWeekly => RepeatWeekly,
            RepeatMonthly => RepeatMonthly,
            _ => RepeatNone,
        };
    }

    /// <summary>
    /// 当前时间所属周期标识：每日 yyyy-MM-dd；每周取周一日期 yyyy-MM-dd；每月 yyyy-MM。
    /// </summary>
    public static string GetPeriodKey(string repeat, DateTimeOffset now)
    {
        var local = now.ToLocalTime();
        return NormalizeRepeat(repeat) switch
        {
            RepeatDaily => local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            RepeatWeekly => GetWeekStart(local).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            RepeatMonthly => local.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            _ => string.Empty,
        };
    }

    /// <summary>如果已经进入新的周期，则把循环任务恢复为未完成。返回是否发生重置。</summary>
    public bool ResetIfPeriodChanged(DateTimeOffset now)
    {
        if (!IsRecurring || !_isDone) return false;
        var key = GetPeriodKey(_repeat, now);
        if (string.IsNullOrEmpty(key)) return false;
        if (string.Equals(_completedPeriodKey, key, StringComparison.Ordinal)) return false;

        CompletedPeriodKey = string.Empty;
        IsDone = false;
        return true;
    }

    private static DateTime GetWeekStart(DateTimeOffset local)
    {
        var date = local.Date;
        // 周一为一周的开始。
        var offset = ((int)date.DayOfWeek + 6) % 7;
        return date.AddDays(-offset);
    }

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}