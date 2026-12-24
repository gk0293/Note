using System.Globalization;
using System.Text;

namespace ShiGuangNotes.Services;

/// <summary>
/// 倒计时日期 / 时间输入解析：兼容常见日期分隔符、中文日期、两位年份与全角数字。
/// </summary>
public static class CountdownInput
{
    private static readonly string[] DateFormats =
    {
        "yyyy-M-d",
        "yyyy/M/d",
        "yyyy.M.d",
        "yyyyMMdd",
        "yyyy年M月d日",
    };

    private static readonly string[] TimeFormats =
    {
        @"hh\:mm",
        @"h\:mm",
    };

    /// <summary>解析目标日期；27-12-27 会按 2027-12-27 处理。</summary>
    public static bool TryParseDate(string? input, out DateTime date)
    {
        var normalized = Normalize(input);
        if (TryParseDateCore(normalized, out date)) return true;

        // 两位年份统一按 20xx 年补全，例如 27-12-27 → 2027-12-27、271227 → 20271227。
        return TryParseDateCore("20" + normalized, out date);
    }

    public static bool TryParseTime(string? input, out TimeSpan time)
    {
        var normalized = Normalize(input);
        if (!TimeSpan.TryParseExact(normalized, TimeFormats, CultureInfo.InvariantCulture, out time))
        {
            return false;
        }
        return time >= TimeSpan.Zero && time < TimeSpan.FromDays(1);
    }

    private static bool TryParseDateCore(string text, out DateTime date)
    {
        return DateTime.TryParseExact(
            text,
            DateFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);
    }

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;

        var sb = new StringBuilder(value.Length);
        foreach (var raw in value.Trim())
        {
            var ch = raw;
            if (ch >= '０' && ch <= '９') ch = (char)('0' + (ch - '０'));
            ch = ch switch
            {
                '：' => ':',
                '／' => '/',
                '．' => '.',
                '－' or '—' or '–' => '-',
                '　' => ' ',
                _ => ch,
            };
            if (!char.IsWhiteSpace(ch)) sb.Append(ch);
        }
        return sb.ToString();
    }
}