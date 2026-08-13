using System.Diagnostics;
using System.Runtime.InteropServices;
using ConverterIFC.Configuration;
using ConverterIFC.Contracts;
using ConverterIFC.RevitDiscovery;
using ConverterIFC.RevitIntegration;
using ConverterIFC.Storage;

namespace ConverterIFC.App;

internal sealed class ConversionLauncher
{
    private readonly RevitInstallLocator _locator = new();
    private readonly AddinInstaller _addinInstaller = new();

    public Process Launch(
        ConversionJob job,
        string jobPath,
        AppSettings settings,
        string applicationDirectory)
    {
        var executable = _locator.FindExecutable(job.RevitVersion, settings)
            ?? throw new FileNotFoundException(
                $"Revit {job.RevitVersion} не найден. Укажите путь к Revit.exe.");

        _addinInstaller.InstallForCurrentUser(applicationDirectory, job.RevitVersion);

        job.State = JobStates.StartingRevit;
        job.Message = $"Запускается Revit {job.RevitVersion}.";
        JobFileStore.Save(jobPath, job);

        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = false
        };
        startInfo.Environment["CONVERTER_IFC_JOB"] = Path.GetFullPath(jobPath);
        startInfo.Environment["CONVERTER_IFC_VERSION"] = job.RevitVersion.ToString();

        return Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Не удалось запустить Revit {job.RevitVersion}.");
    }

    public static async Task MinimizeWhenReadyAsync(Process process, CancellationToken cancellationToken)
    {
        var started = DateTime.UtcNow;
        while (!process.HasExited && DateTime.UtcNow - started < TimeSpan.FromMinutes(2))
        {
            cancellationToken.ThrowIfCancellationRequested();
            process.Refresh();
            if (process.MainWindowHandle != IntPtr.Zero)
            {
                ShowWindowAsync(process.MainWindowHandle, ShowMinimized);
                return;
            }

            await Task.Delay(500, cancellationToken);
        }
    }

    private const int ShowMinimized = 2;

    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr windowHandle, int command);
}
