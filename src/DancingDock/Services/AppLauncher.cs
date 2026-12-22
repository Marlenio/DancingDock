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

            if (isUrl)
            {
                if (!target.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    target = "https://" + target;
                psi.FileName = target;
            }
            else if (item.RunAsAdmin)
            {
                // Standard Windows UAC mechanism.
                psi.FileName = target;
                psi.Verb = "runas";
                if (!string.IsNullOrEmpty(arguments)) psi.Arguments = arguments;
            }
            else if (item.Kind == DockItemType.Folder || item.Kind == DockItemType.Document
                     || (File.Exists(target) && !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                     && !target.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)
                     && !target.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
                     && !target.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)))
            {
                // Open with the default associated application.
                psi.FileName = target;
            }
            else
            {
                psi.FileName = target;
                if (!string.IsNullOrEmpty(arguments)) psi.Arguments = arguments;
            }

            Process? process = Process.Start(psi);
            Logger.Info($"Launched '{item.Name}' -> {target}");
            return process != null || isUrl;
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
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{target}\"") { UseShellExecute = true });
            }
            else if (File.Exists(target))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{target}\"") { UseShellExecute = true });
            }
            else return false;
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error($"OpenFolder failed: {ex.Message}");
            return false;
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