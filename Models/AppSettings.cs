namespace ShiGuangNotes.Models;

public sealed class AppSettings
{
    public bool AutoStart { get; set; } = true;
    public bool EdgeDockEnabled { get; set; } = true;
    public bool IsFirstRun { get; set; } = true;
}

public sealed class BackupPackage
{
    public int Version { get; set; } = 1;
    public DateTimeOffset ExportedAt { get; set; } = DateTimeOffset.Now;
    public List<NoteModel> Notes { get; set; } = new();
}