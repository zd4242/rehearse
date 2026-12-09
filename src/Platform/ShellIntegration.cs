using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Rehearse.Platform;

/// <summary>
/// Hands a file to the OS shell: revealing it in the file browser, or opening it with whatever
/// application the OS associates with the file type.
/// </summary>
internal static class ShellIntegration
{
    /// <summary>
    /// Opens the OS file browser with the file selected. Where no "reveal" argument exists the
    /// containing folder is opened instead, which is the closest the platform offers.
    /// </summary>
    public static void RevealInFileBrowser(string filePath)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            // explorer parses /select, itself, so the path goes in quoted with no space after
            // the comma. explorer also reports a non-zero exit code on success, so it isn't checked.
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{filePath}\"",
                UseShellExecute = false
            });
            return;
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "open",
                ArgumentList = { "-R", filePath },
                UseShellExecute = false
            });
            return;
        }

        var containingDirectory = Path.GetDirectoryName(filePath);
        if (string.IsNullOrEmpty(containingDirectory))
            return;

        Process.Start(new ProcessStartInfo
        {
            FileName = "xdg-open",
            ArgumentList = { containingDirectory },
            UseShellExecute = false
        });
    }

    /// <summary>
    /// Opens a folder directly in the OS file browser.
    /// </summary>
    public static void OpenFolderInFileBrowser(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
            return;

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                ArgumentList = { folderPath },
                UseShellExecute = false
            });
            return;
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "open",
                ArgumentList = { folderPath },
                UseShellExecute = false
            });
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = "xdg-open",
            ArgumentList = { folderPath },
            UseShellExecute = false
        });
    }

    /// <summary>
    /// Launches the file with the application the OS has associated with its type. Shell
    /// execution is what performs the association lookup, so it cannot be turned off here.
    /// </summary>
    public static void OpenWithDefaultApplication(string filePath)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = filePath,
            UseShellExecute = true
        });
    }

    /// <summary>
    /// Opens an http or https URL in the system's default web browser.
    /// </summary>
    public static bool OpenUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            return false;

        Process.Start(new ProcessStartInfo
        {
            FileName = uri.AbsoluteUri,
            UseShellExecute = true
        });
        return true;
    }
}
