using System.Diagnostics;
using System.IO;
using DancingDock.Models;

namespace DancingDock.Services;

/// <summary>
/// Launches dock items: executables, documents, folders, URLs and scripts.
/// Handles environment variables, Unicode paths, arguments and UAC elevation.
/// </summary>
public static class AppLauncher
{
    /// <summary>Expands Windows environment variables in a path (pure, testable).</summary>
    public static string ExpandPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;
        return Environment.ExpandEnvironmentVariables(path);
    }

    public static bool Launch(DockItem item, bool forceNewInstance = false)
    {
        try
        {
            string target = ExpandPath(item.Target);
            string arguments = ExpandPath(item.Arguments);
            string workingDir = string.IsNullOrWhiteSpace(item.WorkingDirectory)
                ? SafeGetDirectory(target)
                : ExpandPath(item.WorkingDirectory);

            var psi = new ProcessStartInfo
            {
                UseShellExecute = true,
                WorkingDirectory = Directory.Exists(workingDir) ? workingDir : string.Empty
            };

            bool isUrl = target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                      || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                      || target.StartsWith("www.", StringComparison.OrdinalIgnoreCase);
            bool isFolder = item.Kind == DockItemType.Folder || Directory.Exists(target);
            bool isAssociatedFile = item.Kind == DockItemType.Document
                     || (File.Exists(target) && !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                     && !target.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)
                     && !target.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
                     && !target.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase));
            bool shellAssociated = isFolder || isAssociatedFile;

            // Windows' default association for .ps1 opens the script in an
            // editor instead of running it, so scripts are executed explicitly
            // with Windows PowerShell (present on every Windows 10/11).
            bool isPowerShellScript = File.Exists(target)
                && target.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase);

            // Shell associations and URLs do not reliably accept arbitrary
            // parameters, including when the runas verb is requested.
            if (!string.IsNullOrEmpty(arguments) && (isUrl || shellAssociated))
            {
                Logger.Warn($"Arguments are not supported for shell target '{target}'.");
                return false;
            }

            if (isUrl)
            {
                if (!target.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    target = "https://" + target;
                psi.FileName = target;
            }
            else if (isPowerShellScript)
            {
                string powershell = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.System),
                    "WindowsPowerShell", "v1.0", "powershell.exe");
                psi.FileName = powershell;
                psi.Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{target}\"";
                if (!string.IsNullOrEmpty(arguments)) psi.Arguments += " " + arguments;
                if (item.RunAsAdmin) psi.Verb = "runas";
            }
            else if (item.RunAsAdmin)
            {
                // Standard Windows UAC mechanism; ShellExecute supports parameters here.
                psi.FileName = target;
                psi.Verb = "runas";
                if (!string.IsNullOrEmpty(arguments)) psi.Arguments = arguments;
            }
            else if (shellAssociated)
            {
                // Open with the default associated application.
                psi.FileName = target;
            }
            else
            {
                psi.FileName = target;
                if (!string.IsNullOrEmpty(arguments)) psi.Arguments = arguments;
            }

            // With UseShellExecute=true a successful shell launch can return a
            // null Process. No exception is success; dispose any Process returned.
            return StartShell(psi, item.Name, target);
        }
        catch (Exception ex)
        {
            Logger.Error($"Launch failed for '{item.Name}' ({item.Target}): {ex.Message}");
            return false;
        }
    }

    /// <summary>Opens the containing folder with the item selected.</summary>
    public static bool OpenFolder(DockItem item)
    {
        try
        {
            string target = ExpandPath(item.Target);
            if (Directory.Exists(target))
            {
                return StartShell(new ProcessStartInfo("explorer.exe", $"\"{target}\"") { UseShellExecute = true }, item.Name, target);
            }
            else if (File.Exists(target))
            {
                return StartShell(new ProcessStartInfo("explorer.exe", $"/select,\"{target}\"") { UseShellExecute = true }, item.Name, target);
            }
            else return false;
        }
        catch (Exception ex)
        {
            Logger.Error($"OpenFolder failed: {ex.Message}");
            return false;
        }
    }

    private static bool StartShell(ProcessStartInfo psi, string name, string target)
    {
        Process? process = Process.Start(psi);
        try
        {
            Logger.Info($"Launched '{name}' -> {target}");
            // ShellExecute can succeed without returning a Process object.
            return true;
        }
        finally
        {
            process?.Dispose();
        }
    }

    private static string SafeGetDirectory(string target)
    {
        try
        {
            if (File.Exists(target)) return Path.GetDirectoryName(target) ?? string.Empty;
        }
        catch { /* ignore */ }
        return string.Empty;
    }

    /// <summary>
    /// Classifies a target path into a DockItemType (pure, testable).
    /// </summary>
    public static DockItemType ClassifyTarget(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return DockItemType.Document;

        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            return DockItemType.Url;

        // Extensionless directories must remain folders, including when
        // CreateItemFromPath calls this classifier without an explicit kind.
        if (Directory.Exists(ExpandPath(target))) return DockItemType.Folder;

        string ext = Path.GetExtension(target).ToLowerInvariant();
        return ext switch
        {
            ".exe" => DockItemType.Application,
            ".lnk" => DockItemType.Application,
            ".bat" or ".cmd" or ".ps1" => DockItemType.Script,
            _ => DockItemType.Document
        };
    }
}