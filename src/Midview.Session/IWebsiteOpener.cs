using System.ComponentModel;
using System.Diagnostics;

namespace Midview.Session;

// Opens a website in the student's browser ("Abrir site").
public interface IWebsiteOpener
{
    // Throws if Windows couldn't open it (no browser set up).
    void Open(Uri address);
}

// Windows opens an http(s) address with the default browser the way it
// opens a file with its program, and needs the same kind of thread for it.
// When the default browser's link is broken (a browser removed, a policy
// half applied), Windows answers "file not found" though a browser is right
// there: then the address goes straight to Chrome, Edge or Firefox.
public sealed class WindowsWebsiteOpener : IWebsiteOpener
{
    private readonly WindowsFileOpener _shell = new();

    public void Open(Uri address)
    {
        try
        {
            _shell.Open(address.AbsoluteUri);
        }
        catch (Win32Exception ex) when (IsBrokenDefaultBrowser(ex.NativeErrorCode))
        {
            var browser = InstalledBrowsers(File.Exists).FirstOrDefault();
            if (browser is null)
            {
                throw;
            }
            WindowsFileOpener.ShellStart(new ProcessStartInfo(browser, $"\"{address.AbsoluteUri}\"")
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(browser) ?? string.Empty,
            });
        }
    }

    // ERROR_FILE_NOT_FOUND, ERROR_PATH_NOT_FOUND, ERROR_NO_ASSOCIATION.
    public static bool IsBrokenDefaultBrowser(int nativeErrorCode) =>
        nativeErrorCode is 2 or 3 or 1155;

    // Where the browsers a lab has are installed, Chrome first (the lab's
    // usual one), then Edge (always on Windows 10/11), then Firefox.
    public static IEnumerable<string> InstalledBrowsers(Func<string, bool> exists)
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        string[] candidates =
        [
            Path.Combine(programFiles, @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(programFilesX86, @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(localAppData, @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(programFilesX86, @"Microsoft\Edge\Application\msedge.exe"),
            Path.Combine(programFiles, @"Microsoft\Edge\Application\msedge.exe"),
            Path.Combine(programFiles, @"Mozilla Firefox\firefox.exe"),
            Path.Combine(programFilesX86, @"Mozilla Firefox\firefox.exe"),
        ];
        return candidates
            .Where(path => !string.IsNullOrEmpty(path) && Path.IsPathRooted(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(exists);
    }
}
