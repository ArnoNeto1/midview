using System.Text.RegularExpressions;

namespace Midview.Agent;

// The student's folders, as full paths. ClassFolder is null when the class has none.
public sealed record StudentFolders(string Desktop, string Downloads, string Documents, string? ClassFolder);

// A file worth telling the teacher about. HostUrl is kept for copy detection.
public sealed record DownloadCandidate(
    string FileName, string Folder, string? FolderLabel, string? Site, string? HostUrl);

public static class DownloadFilter
{
    private static readonly string[] IgnoredExtensions =
        { ".crdownload", ".part", ".partial", ".tmp", ".download" };

    private static readonly Regex DrivePath = new(@"^[A-Za-z]:\\", RegexOptions.Compiled);

    private static readonly string[] ArchiveExtensions = { ".zip", ".rar", ".7z" };

    private static readonly string WindowsFolder = WindowsFolderOf();

    // Returns the download, or null when the file is not one a browser brought
    // from the internet (or is a browser's own half-written or cached file).
    public static DownloadCandidate? Decide(string fullPath, ZoneMark mark, StudentFolders folders)
    {
        if (mark.ZoneId is not (3 or 4)) return null;
        if (!WorthReading(fullPath)) return null;

        var fileName = Path.GetFileName(fullPath);
        var folder = Path.GetDirectoryName(fullPath) ?? "";

        // Pulled out of a zip or copied from a disk: the mark points at a local path.
        if (IsLocalSource(mark.HostUrl) || IsLocalSource(mark.ReferrerUrl)) return null;

        // Pulled out of a downloaded archive by WinRAR or 7-Zip, which copy the
        // archive's mark (its web address) onto every file they extract.
        if (IsFromArchive(mark.HostUrl, fileName) || IsFromArchive(mark.ReferrerUrl, fileName)) return null;

        var site = HostOf(mark.HostUrl) ?? HostOf(mark.ReferrerUrl);
        return new DownloadCandidate(fileName, folder, LabelOf(folder, folders), site, mark.HostUrl);
    }

    // What can be told from the path alone, before the file's mark is read: false
    // for a browser's half-written file, or a file in a cache or a system folder.
    public static bool WorthReading(string fullPath)
    {
        var fileName = Path.GetFileName(fullPath);
        if (fileName.Length == 0) return false;

        foreach (var ext in IgnoredExtensions)
            if (fileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) return false;

        return !IsIgnoredLocation(Path.GetDirectoryName(fullPath) ?? "");
    }

    private static bool IsIgnoredLocation(string folder)
    {
        var dir = folder.TrimEnd('\\') + "\\";
        if (dir.Contains(@"\INetCache\", StringComparison.OrdinalIgnoreCase)) return true;

        var local = dir.IndexOf(@"\AppData\Local\", StringComparison.OrdinalIgnoreCase);
        if (local >= 0
            && dir.IndexOf(@"\Cache", local + @"\AppData\Local".Length, StringComparison.OrdinalIgnoreCase) >= 0)
            return true;

        return IsUnder(dir, WindowsFolder) || IsUnder(dir, @"C:\ProgramData\Midview");
    }

    private static string WindowsFolderOf()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return string.IsNullOrEmpty(windows) ? @"C:\Windows" : windows;
    }

    // The url names an archive (its last path segment, decoded) and the file is
    // not that archive: the browser may have added " (1)" before the extension.
    private static bool IsFromArchive(string? url, string fileName)
    {
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        var segment = Uri.UnescapeDataString(uri.AbsolutePath.TrimEnd('/'));
        segment = segment[(segment.LastIndexOf('/') + 1)..];
        var ext = Path.GetExtension(segment);
        if (!ArchiveExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase)) return false;

        if (string.Equals(fileName, segment, StringComparison.OrdinalIgnoreCase)) return false;
        var stem = Path.GetFileNameWithoutExtension(segment);
        var sameArchiveRenamed = fileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase)
            && fileName.StartsWith(stem, StringComparison.OrdinalIgnoreCase);
        return !sameArchiveRenamed;
    }

    private static bool IsLocalSource(string? url) =>
        url is not null
        && (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || DrivePath.IsMatch(url));

    private static string? HostOf(string? url)
    {
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        return uri.Host.Length > 0 ? uri.Host : null;
    }

    // The deepest of the student's folders that holds the file wins.
    private static string? LabelOf(string folder, StudentFolders f)
    {
        var dir = folder.TrimEnd('\\') + "\\";
        string? best = null;
        var bestLength = -1;

        void Try(string? path, string label)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            if (!IsUnder(dir, path) || path.TrimEnd('\\').Length <= bestLength) return;
            best = label;
            bestLength = path.TrimEnd('\\').Length;
        }

        Try(f.Desktop, "Área de Trabalho");
        Try(f.Downloads, "Downloads");
        Try(f.Documents, "Documentos");
        Try(f.ClassFolder, "Pasta da turma");
        return best;
    }

    // dir must end with a backslash.
    private static bool IsUnder(string dir, string root) =>
        dir.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
}
