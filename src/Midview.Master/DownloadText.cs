using System.IO;
using Midview.Protocol;

namespace Midview.Master;

// The words of a download notice and the rule of which downloads raise one.
// Pure: the windows only show what this returns.
public static class DownloadText
{
    public const string UnknownSite = "site desconhecido";

    private static readonly HashSet<string> ProgramExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".bat", ".cmd", ".zip", ".rar", ".7z", ".apk",
    };

    // Programs and archives: what a teacher most wants to hear of.
    public static bool IsProgram(string fileName) =>
        ProgramExtensions.Contains(Path.GetExtension(fileName ?? ""));

    // Whether the setting lets this download raise the notice and the badge.
    public static bool Alerts(DownloadEvent e, DownloadAlerts setting) => setting switch
    {
        DownloadAlerts.All => true,
        DownloadAlerts.ProgramsOnly => IsProgram(e.FileName),
        _ => false,
    };

    public static string Title(string machine, IReadOnlyList<DownloadEvent> events) =>
        events.Count == 1
            ? $"{machine} baixou {events[0].FileName}"
            : $"{machine} baixou {events.Count} arquivos";

    // "de site · na Área de Trabalho · 14:32"; localTime is already local.
    public static string Detail(DownloadEvent e, DateTime localTime)
    {
        var site = e.Site is null ? UnknownSite : $"de {e.Site}";
        return $"{site} · {Folder(e)} · {localTime:HH:mm}";
    }

    public static string Badge(int count) => count <= 0 ? "" : $"⬇ {count}";

    public static string Site(DownloadEvent e) => e.Site ?? UnknownSite;

    private static string Folder(DownloadEvent e)
    {
        if (e.FolderLabel is { Length: > 0 } label)
        {
            return label is "Área de Trabalho" or "Pasta da turma" ? $"na {label}" : $"em {label}";
        }

        // The last two parts of the path; a drive root stays as it is.
        var trimmed = e.Folder.TrimEnd('\\', '/');
        var parts = trimmed.Split('\\', '/');
        if (parts.Length <= 1)
        {
            return $"em {e.Folder}";
        }
        return parts.Length <= 2 ? $"em {trimmed}" : $"em {parts[^2]}\\{parts[^1]}";
    }
}
