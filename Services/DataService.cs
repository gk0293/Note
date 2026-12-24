using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ShiGuangNotes.Models;

namespace ShiGuangNotes.Services;

public sealed class LoadResult
{
    public List<NoteModel> Notes { get; init; } = new();
    public AppSettings Settings { get; init; } = new();
    public bool IsFresh { get; init; }
    public bool HadCorruptFile { get; init; }
}

public sealed class DataService
{
    // 便携模式：数据保存在程序目录的 Data 文件夹中，移动程序文件夹即可带走全部便签。
    public static string DataDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "Data");

    public static string NotesPath => Path.Combine(DataDirectory, "notes.json");
    public static string NotesBackupPath => Path.Combine(DataDirectory, "notes.bak.json");
    public static string SettingsPath => Path.Combine(DataDirectory, "settings.json");
    public static string ErrorLogPath => Path.Combine(DataDirectory, "error.log");
    public static string CompatLogPath => Path.Combine(DataDirectory, "compat.log");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public LoadResult Load()
    {
        Directory.CreateDirectory(DataDirectory);

        var settings = LoadSettings();
        if (!File.Exists(NotesPath))
        {
            return new LoadResult { Settings = settings, IsFresh = true };
        }

        try
        {
            var json = File.ReadAllText(NotesPath, Encoding.UTF8);
            var notes = JsonSerializer.Deserialize<List<NoteModel>>(json, JsonOptions) ?? new List<NoteModel>();
            foreach (var note in notes) note.Normalize();
            return new LoadResult { Notes = notes, Settings = settings };
        }
        catch (Exception ex)
        {
            LogError("读取便签数据失败", ex);
            TryQuarantine(NotesPath);
            return new LoadResult { Settings = settings, IsFresh = true, HadCorruptFile = true };
        }
    }

    private AppSettings LoadSettings()
    {
        if (!File.Exists(SettingsPath))
        {
            return new AppSettings { AutoStart = true, IsFirstRun = true };
        }

        try
        {
            var json = File.ReadAllText(SettingsPath, Encoding.UTF8);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch (Exception ex)
        {
            LogError("读取设置失败，已使用默认设置", ex);
            return new AppSettings { AutoStart = true, IsFirstRun = false };
        }
    }

    public void SaveNotes(IReadOnlyList<NoteModel> notes)
    {
        Directory.CreateDirectory(DataDirectory);
        var json = JsonSerializer.Serialize(notes, JsonOptions);
        WriteAtomic(NotesPath, json, NotesBackupPath);
    }

    public void SaveSettings(AppSettings settings)
    {
        Directory.CreateDirectory(DataDirectory);
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        WriteAtomic(SettingsPath, json, null);
    }

    private static void WriteAtomic(string path, string content, string? backupPath)
    {
        var tempPath = path + ".tmp";
        File.WriteAllText(tempPath, content, new UTF8Encoding(false));
        if (backupPath != null && File.Exists(path))
        {
            try
            {
                File.Copy(path, backupPath, overwrite: true);
            }
            catch
            {
                // 备份失败不应阻塞当前数据的保存。
            }
        }
        File.Move(tempPath, path, overwrite: true);
    }

    public static void ExportBackup(string path, IReadOnlyList<NoteModel> notes)
    {
        var package = new BackupPackage
        {
            Version = 1,
            ExportedAt = DateTimeOffset.Now,
            Notes = notes.ToList(),
        };
        var json = JsonSerializer.Serialize(package, JsonOptions);
        File.WriteAllText(path, json, new UTF8Encoding(false));
    }

    public static List<NoteModel> ImportBackup(string path)
    {
        var json = File.ReadAllText(path, Encoding.UTF8);
        List<NoteModel>? imported;
        try
        {
            var package = JsonSerializer.Deserialize<BackupPackage>(json, JsonOptions);
            imported = package?.Notes;
        }
        catch (JsonException)
        {
            imported = JsonSerializer.Deserialize<List<NoteModel>>(json, JsonOptions);
        }

        if (imported == null || imported.Count == 0)
        {
            throw new InvalidDataException("备份文件中没有可导入的便签。");
        }

        var now = DateTimeOffset.Now;
        var result = new List<NoteModel>();
        foreach (var source in imported)
        {
            source.Normalize();
            var baseTitle = string.IsNullOrWhiteSpace(source.Title) ? "导入的便签" : source.Title.Trim();
            var copy = new NoteModel
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = baseTitle.EndsWith("· 导入", StringComparison.Ordinal) ? baseTitle : baseTitle + " · 导入",
                Content = source.Content,
                ThemeId = source.ThemeId,
                BackgroundOpacity = source.BackgroundOpacity,
                TextOpacity = source.TextOpacity,
                ClickThroughThreshold = source.ClickThroughThreshold,
                FontSize = source.FontSize,
                IsAlwaysOnTop = source.IsAlwaysOnTop,
                CreatedAt = source.CreatedAt,
                UpdatedAt = now,
                CountdownName = source.CountdownName,
                CountdownTarget = source.CountdownTarget,
                CountdownNotified = source.CountdownTarget.HasValue && source.CountdownTarget.Value <= now,
                IsDeleted = false,
                DeletedAt = null,
                IsOpen = false,
                WindowLeft = null,
                WindowTop = null,
                WindowWidth = source.WindowWidth,
                WindowHeight = source.WindowHeight,
                Checklist = source.Checklist.Select(i => i.CloneAsNew()).ToList(),
            };
            result.Add(copy);
        }

        return result;
    }

    public static string BuildTextExport(NoteModel note, DateTimeOffset? exportedAt = null)
    {
        var sb = new StringBuilder();
        var title = string.IsNullOrWhiteSpace(note.Title) ? "无标题便签" : note.Title.Trim();
        sb.AppendLine(title);
        sb.AppendLine(new string('=', 36));
        sb.AppendLine();
        sb.AppendLine(string.IsNullOrWhiteSpace(note.Content) ? "（暂无正文）" : note.Content.TrimEnd());
        sb.AppendLine();

        var taskGroups = new (string Repeat, string Title)[]
        {
            (ChecklistItem.RepeatNone, "待办清单"),
            (ChecklistItem.RepeatDaily, "每日循环"),
            (ChecklistItem.RepeatWeekly, "每周循环"),
            (ChecklistItem.RepeatMonthly, "每月循环"),
        };
        foreach (var group in taskGroups)
        {
            var items = note.Checklist.Where(i => i.Repeat == group.Repeat).ToList();
            if (items.Count == 0) continue;
            var done = items.Count(i => i.IsDone);
            sb.AppendLine($"{group.Title}（{done}/{items.Count}）");
            sb.AppendLine(new string('-', 36));
            foreach (var item in items)
            {
                sb.AppendLine($"{(item.IsDone ? "[✓]" : "[ ]")} {item.Text}");
            }
            sb.AppendLine();
        }

        if (note.CountdownTarget.HasValue)
        {
            var local = note.CountdownTarget.Value.ToLocalTime();
            sb.AppendLine("倒计时");
            sb.AppendLine(new string('-', 36));
            sb.AppendLine($"名称：{note.DisplayCountdownName}");
            sb.AppendLine($"目标：{local:yyyy年M月d日 HH:mm}");
            sb.AppendLine();
        }

        sb.AppendLine($"创建于：{note.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"导出于：{(exportedAt ?? DateTimeOffset.Now).ToLocalTime():yyyy-MM-dd HH:mm:ss}");
        return sb.ToString();
    }

    public static NoteModel CreateWelcomeNote()
    {
        var now = DateTimeOffset.Now;
        var localNow = now.LocalDateTime;
        var targetLocal = localNow.Date.AddDays(3).AddHours(20);
        var target = new DateTimeOffset(targetLocal, TimeZoneInfo.Local.GetUtcOffset(targetLocal));

        return new NoteModel
        {
            Title = "欢迎使用拾光便签",
            Content = "把重要的事，留在眼前。\n\n点击标题或正文就能直接书写，每一处改动都会自动保存。\n\n右上角的图钉可以把便签固定在屏幕最前；点开「⋯」还能调整主题、背景不透明度、文字不透明度和正文字号。\n\n给这张便签设了一个倒计时，你也可以改成自己的重要日子。下面的待办清单可以直接勾选，按 Enter 继续添加下一项。",
            ThemeId = "warm",
            BackgroundOpacity = 100,
            TextOpacity = 100,
            FontSize = 15,
            IsAlwaysOnTop = false,
            CreatedAt = now,
            UpdatedAt = now,
            CountdownName = "周末小目标",
            CountdownTarget = target,
            CountdownNotified = false,
            IsOpen = true,
            WindowLeft = null,
            WindowTop = null,
            WindowWidth = 420,
            WindowHeight = 600,
            Checklist = new List<ChecklistItem>
            {
                new() { Text = "认识拾光便签", IsDone = true, CreatedAt = now },
                new() { Text = "点亮右上角图钉，把便签固定在屏幕最前", IsDone = false, CreatedAt = now },
                new() { Text = "打开「⋯」试试主题、透明度与字号", IsDone = false, CreatedAt = now },
                new() { Text = "每天喝够水，起身活动一下", Repeat = ChecklistItem.RepeatDaily, CreatedAt = now },
                new() { Text = "每周整理一次桌面与文件", Repeat = ChecklistItem.RepeatWeekly, CreatedAt = now },
                new() { Text = "每月导出一次便签备份", Repeat = ChecklistItem.RepeatMonthly, CreatedAt = now },
            },
        };
    }

    public static void LogError(string context, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] {context}: {ex}\r\n    环境: {SystemCompat.Describe()}\r\n";
            File.AppendAllText(ErrorLogPath, line, Encoding.UTF8);
        }
        catch
        {
            // 记录日志本身不能抛出异常。
        }
    }

    /// <summary>每次启动覆盖写入当前系统与兼容模式信息，便于低版本系统排障。</summary>
    public static void LogCompatInfo()
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] {SystemCompat.Describe()}\r\n";
            File.WriteAllText(CompatLogPath, line, Encoding.UTF8);
        }
        catch
        {
            // 记录日志本身不能抛出异常。
        }
    }

    private static void TryQuarantine(string path)
    {
        try
        {
            var target = path + $".corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Move(path, target, overwrite: true);
        }
        catch
        {
            // 隔离失败时忽略错误，程序仍会以空白数据正常启动。
        }
    }
}