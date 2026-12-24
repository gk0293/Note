using System.Windows.Media;

namespace ShiGuangNotes.Models;

public sealed record NoteTheme(
    string Id,
    string Name,
    Color Bg,
    Color Surface,
    Color Text,
    Color Muted,
    Color Accent,
    Color Border,
    Color OnAccent,
    bool IsDark)
{
    public SolidColorBrush BgBrush => new(Bg);
    public SolidColorBrush AccentBrush => new(Accent);
}

public static class NoteThemes
{
    public static readonly IReadOnlyList<NoteTheme> All = new List<NoteTheme>
    {
        new("warm", "暖纸", Hex("#FFF6E4"), Hex("#F7E7CA"), Hex("#3B2F25"), Hex("#8A7862"), Hex("#BF5A35"), Hex("#E8D5B5"), Hex("#FFF9F2"), false),
        new("mint", "薄荷", Hex("#E9F5EE"), Hex("#D4EBDF"), Hex("#203C33"), Hex("#648176"), Hex("#2F8B6E"), Hex("#C3E0D2"), Hex("#FFFFFF"), false),
        new("sky", "雾蓝", Hex("#EAF2FB"), Hex("#D6E5F4"), Hex("#22364C"), Hex("#657C93"), Hex("#3B77B4"), Hex("#C3DAEE"), Hex("#FFFFFF"), false),
        new("sakura", "樱粉", Hex("#FBEDF0"), Hex("#F4DDE3"), Hex("#442D34"), Hex("#8D7078"), Hex("#C95675"), Hex("#EBCBD3"), Hex("#FFFFFF"), false),
        new("lemon", "柠檬", Hex("#FFF8DA"), Hex("#F6EAB7"), Hex("#423A1C"), Hex("#81764B"), Hex("#B4861A"), Hex("#EADB9F"), Hex("#2E2508"), false),
        new("lavender", "薰衣草", Hex("#F1ECFA"), Hex("#E2D8F4"), Hex("#322B47"), Hex("#746C8B"), Hex("#785FBA"), Hex("#D5C8EB"), Hex("#FFFFFF"), false),
        new("ink", "夜墨", Hex("#20252C"), Hex("#2B313A"), Hex("#F3EEE6"), Hex("#A7B0BA"), Hex("#F0A55B"), Hex("#3A424E"), Hex("#2A1A08"), true),
    };

    public static NoteTheme Get(string? id)
    {
        return All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];
    }

    private static Color Hex(string hex)
    {
        return (Color)ColorConverter.ConvertFromString(hex)!;
    }
}