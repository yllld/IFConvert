using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using ConverterIFC.Contracts;
using ConverterIFC.Storage;

namespace ConverterIFC.Revit;

public sealed class ExportApplication : IExternalApplication
{
    private const string JobEnvironmentVariable = "CONVERTER_IFC_JOB";
    private UIControlledApplication? _controlledApplication;
    private string? _jobPath;

    public Result OnStartup(UIControlledApplication application)
    {
        _jobPath = Environment.GetEnvironmentVariable(JobEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(_jobPath))
        {
            return Result.Succeeded;
        }

        _controlledApplication = application;
        application.ControlledApplication.ApplicationInitialized += OnApplicationInitialized;
        return Result.Succeeded;
    }

    public Result OnShutdown(UIControlledApplication application)
    {
        if (_controlledApplication is not null)
        {
            _controlledApplication.ControlledApplication.ApplicationInitialized -= OnApplicationInitialized;
        }

        return Result.Succeeded;
    }

    private void OnApplicationInitialized(object? sender, ApplicationInitializedEventArgs args)
    {
        if (_controlledApplication is not null)
        {
            _controlledApplication.ControlledApplication.ApplicationInitialized -= OnApplicationInitialized;
        }

        ConversionJob? job = null;
        UIApplication? uiApplication = null;
        try
        {
            if (string.IsNullOrWhiteSpace(_jobPath) || !File.Exists(_jobPath))
            {
                return;
            }

            job = JobFileStore.Load(_jobPath!);
            var application = sender as Autodesk.Revit.ApplicationServices.Application
                ?? throw new InvalidOperationException("Revit API не передал объект Application.");
            uiApplication = new UIApplication(application);

            RunJob(application, job);
        }
        catch (Exception exception)
        {
            if (job is not null && !string.IsNullOrWhiteSpace(_jobPath))
            {
                job.State = JobStates.Failed;
                job.Message = exception.Message;
                job.FinishedUtc = DateTime.UtcNow.ToString("O");
                TrySaveJob(job);
                Log(job, "Критическая ошибка задания: " + exception);
            }
        }
        finally
        {
            if (uiApplication is not null && job is not null)
            {
                TryPostExit(uiApplication, job);
            }
        }
    }

    private void RunJob(Autodesk.Revit.ApplicationServices.Application application, ConversionJob job)
    {
        if (!string.Equals(application.VersionNumber, job.RevitVersion.ToString(), StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Запущен Revit {application.VersionNumber}, а задание предназначено для Revit {job.RevitVersion}.");
        }

        job.State = JobStates.Running;
        job.Message = $"Revit {job.RevitVersion} обрабатывает очередь.";
        job.StartedUtc = DateTime.UtcNow.ToString("O");
        job.RevitProcessId = Process.GetCurrentProcess().Id;
        SaveJob(job);
        Log(job, $"Начало задания {job.Id}. Моделей: {job.Items.Count}.");

        foreach (var item in job.Items)
        {
            ProcessItem(application, job, item);
        }

        var failedCount = job.Items.Count(item => item.State == ItemStates.Failed);
        var skippedCount = job.Items.Count(item => item.State == ItemStates.Skipped);
        job.State = failedCount == 0 && skippedCount == 0
            ? JobStates.Completed
            : JobStates.CompletedWithErrors;
        job.Message = failedCount == 0 && skippedCount == 0
            ? $"Готово: {job.Items.Count} из {job.Items.Count}."
            : $"Готово. Успешно: {job.Items.Count - failedCount - skippedCount}, ошибок: {failedCount}, пропущено: {skippedCount}.";
        job.FinishedUtc = DateTime.UtcNow.ToString("O");
        SaveJob(job);
        Log(job, job.Message);
    }

    private void ProcessItem(
        Autodesk.Revit.ApplicationServices.Application application,
        ConversionJob job,
        ConversionItem item)
    {
        Document? document = null;
        item.StartedUtc = DateTime.UtcNow.ToString("O");
        try
        {
            if (!File.Exists(item.SourcePath))
            {
                throw new FileNotFoundException("Исходная модель не найдена.", item.SourcePath);
            }

            if (File.Exists(item.OutputPath) && !job.OverwriteExisting)
            {
                item.State = ItemStates.Skipped;
                item.Message = "IFC уже существует; перезапись отключена.";
                item.FinishedUtc = DateTime.UtcNow.ToString("O");
                SaveJob(job);
                Log(job, $"Пропущено: {item.SourcePath}. IFC уже существует.");
                return;
            }

            item.State = ItemStates.Opening;
            item.Message = "Открытие модели.";
            SaveJob(job);
            Log(job, "Открывается: " + item.SourcePath);

            var basicInfo = BasicFileInfo.Extract(item.SourcePath);
            item.DetectedFormat = basicInfo.Format;

            var modelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(item.SourcePath);
            var openOptions = new OpenOptions { Audit = false };
            if (basicInfo.IsWorkshared)
            {
                openOptions.DetachFromCentralOption = DetachFromCentralOption.DetachAndPreserveWorksets;
            }

            document = application.OpenDocumentFile(modelPath, openOptions);
            if (document.IsFamilyDocument)
            {
                throw new InvalidOperationException("Семейства Revit не экспортируются: требуется проект RVT.");
            }

            var outputDirectory = Path.GetDirectoryName(item.OutputPath)
                ?? throw new InvalidOperationException("У выходного IFC отсутствует каталог.");
            Directory.CreateDirectory(outputDirectory);
            if (File.Exists(item.OutputPath))
            {
                File.Delete(item.OutputPath);
            }

            item.State = ItemStates.Exporting;
            item.Message = "Экспорт IFC со стандартными настройками Revit.";
            SaveJob(job);

            bool exported;
            using (var options = new IFCExportOptions())
            using (var transaction = new Transaction(document, "IFConvert export"))
            {
                transaction.Start();
                try
                {
                    exported = document.Export(outputDirectory, Path.GetFileName(item.OutputPath), options);
                }
                finally
                {
                    if (transaction.GetStatus() == TransactionStatus.Started)
                    {
                        transaction.RollBack();
                    }
                }
            }

            if (!exported || !File.Exists(item.OutputPath))
            {
                throw new InvalidOperationException("Revit не подтвердил создание IFC-файла.");
            }

            item.State = ItemStates.Completed;
            item.Message = string.IsNullOrWhiteSpace(item.DetectedFormat)
                ? "IFC создан."
                : $"IFC создан. Формат исходного файла: {item.DetectedFormat}.";
            Log(job, "Готово: " + item.OutputPath);
        }
        catch (Exception exception)
        {
            item.State = ItemStates.Failed;
            item.Message = exception.Message;
            Log(job, $"Ошибка: {item.SourcePath}{Environment.NewLine}{exception}");
        }
        finally
        {
            if (document is not null && document.IsValidObject)
            {
                try
                {
                    document.Close(false);
                }
                catch (Exception closeException)
                {
                    Log(job, "Не удалось закрыть модель: " + closeException);
                }
            }

            item.FinishedUtc = DateTime.UtcNow.ToString("O");
            SaveJob(job);
        }
    }

    private void SaveJob(ConversionJob job)
    {
        if (string.IsNullOrWhiteSpace(_jobPath))
        {
            throw new InvalidOperationException("Не задан путь к файлу задания.");
        }

        JobFileStore.Save(_jobPath!, job);
    }

    private void TrySaveJob(ConversionJob job)
    {
        try
        {
            SaveJob(job);
        }
        catch
        {
            // На этом этапе исходная ошибка важнее вторичной ошибки записи статуса.
        }
    }

    private static void Log(ConversionJob job, string message)
    {
        try
        {
            var directory = Path.GetDirectoryName(job.LogPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.AppendAllText(
                job.LogPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch
        {
            // Логирование не должно прерывать экспорт.
        }
    }

    private static void TryPostExit(UIApplication application, ConversionJob job)
    {
        try
        {
            var commandId = RevitCommandId.LookupPostableCommandId(PostableCommand.ExitRevit);
            if (application.CanPostCommand(commandId))
            {
                application.PostCommand(commandId);
            }
            else
            {
                Log(job, "Revit завершил очередь, но команда автоматического выхода сейчас недоступна.");
            }
        }
        catch (Exception exception)
        {
            Log(job, "Не удалось автоматически закрыть Revit: " + exception.Message);
        }
    }
}
