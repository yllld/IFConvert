using Microsoft.Win32;
using ConverterIFC.Configuration;

namespace ConverterIFC.RevitDiscovery;

public sealed class RevitInstallLocator
{
    public const int MinimumVersion = 2021;
    public const int MaximumVersion = 2026;

    public string? FindExecutable(int version, AppSettings settings)
    {
        ValidateVersion(version);

        var configured = settings.RevitPaths
            .FirstOrDefault(item => item.Version == version)?.ExecutablePath;
        if (IsMatchingExecutable(configured, version))
        {
            return Path.GetFullPath(configured!);
        }

        foreach (var candidate in GetDefaultCandidates(version))
        {
            if (IsMatchingExecutable(candidate, version))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return FindInUninstallRegistry(version);
    }

    public static bool IsMatchingExecutable(string? path, int version)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return false;
        }

        return string.Equals(Path.GetFileName(path), "Revit.exe", StringComparison.OrdinalIgnoreCase);
    }

    public static void ValidateVersion(int version)
    {
        if (version < MinimumVersion || version > MaximumVersion)
        {
            throw new ArgumentOutOfRangeException(nameof(version), "Поддерживаются версии Revit 2021–2026.");
        }
    }

    private static IEnumerable<string> GetDefaultCandidates(int version)
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        yield return Path.Combine(programFiles, "Autodesk", $"Revit {version}", "Revit.exe");
        yield return Path.Combine(programFiles, "Autodesk", $"Autodesk Revit {version}", "Revit.exe");
    }

    private static string? FindInUninstallRegistry(int version)
    {
        var uninstallRoots = new[]
        {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
        };

        foreach (var rootPath in uninstallRoots)
        {
            using var root = Registry.LocalMachine.OpenSubKey(rootPath);
            if (root is null)
            {
                continue;
            }

            foreach (var subKeyName in root.GetSubKeyNames())
            {
                using var product = root.OpenSubKey(subKeyName);
                var displayName = product?.GetValue("DisplayName") as string;
                if (string.IsNullOrWhiteSpace(displayName)
                    || displayName.IndexOf("Revit", StringComparison.OrdinalIgnoreCase) < 0
                    || displayName.IndexOf(version.ToString(), StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                var installLocation = product?.GetValue("InstallLocation") as string;
                if (!string.IsNullOrWhiteSpace(installLocation))
                {
                    var executable = Path.Combine(installLocation, "Revit.exe");
                    if (File.Exists(executable))
                    {
                        return Path.GetFullPath(executable);
                    }
                }
            }
        }

        return null;
    }
}
