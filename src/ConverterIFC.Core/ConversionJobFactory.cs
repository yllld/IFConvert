using ConverterIFC.Contracts;

namespace ConverterIFC.Jobs;

public static class ConversionJobFactory
{
    public static IReadOnlyList<string> Scan(string sourceDirectory, bool includeSubdirectories)
    {
        if (!Directory.Exists(sourceDirectory))
        {
            throw new DirectoryNotFoundException($"Исходная папка не найдена: {sourceDirectory}");
        }

        var searchOption = includeSubdirectories
            ? SearchOption.AllDirectories
            : SearchOption.TopDirectoryOnly;

        return Directory.EnumerateFiles(sourceDirectory, "*.rvt", searchOption)
            .OrderBy(path => path, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    public static ConversionJob Create(
        string sourceDirectory,
        string outputDirectory,
        int revitVersion,
        bool includeSubdirectories,
        bool overwriteExisting)
    {
        return CreateForFiles(
            sourceDirectory,
            outputDirectory,
            revitVersion,
            Scan(sourceDirectory, includeSubdirectories),
            overwriteExisting);
    }

    public static ConversionJob CreateForFiles(
        string sourceDirectory,
        string outputDirectory,
        int revitVersion,
        IEnumerable<string> sourceFiles,
        bool overwriteExisting)
    {
        RevitDiscovery.RevitInstallLocator.ValidateVersion(revitVersion);
        var sourceRoot = Path.GetFullPath(sourceDirectory);
        var outputRoot = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(outputRoot);

        var id = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8];
        var jobDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "IFConvert",
            "Jobs",
            id);

        var job = new ConversionJob
        {
            Id = id,
            RevitVersion = revitVersion,
            OutputDirectory = outputRoot,
            LogPath = Path.Combine(jobDirectory, "conversion.log"),
            OverwriteExisting = overwriteExisting,
            State = JobStates.Queued,
            Message = "Задание создано.",
            CreatedUtc = DateTime.UtcNow.ToString("O")
        };

        foreach (var sourcePath in sourceFiles
                     .Select(Path.GetFullPath)
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(path => path, StringComparer.CurrentCultureIgnoreCase))
        {
            var relativePath = Path.GetRelativePath(sourceRoot, sourcePath);
            var relativeDirectory = Path.GetDirectoryName(relativePath) ?? string.Empty;
            var outputPath = Path.Combine(
                outputRoot,
                relativeDirectory,
                Path.GetFileNameWithoutExtension(sourcePath) + ".ifc");

            job.Items.Add(new ConversionItem
            {
                SourcePath = Path.GetFullPath(sourcePath),
                OutputPath = Path.GetFullPath(outputPath),
                State = ItemStates.Queued,
                Message = "Ожидает запуска."
            });
        }

        return job;
    }

    public static string GetJobFilePath(ConversionJob job) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "IFConvert",
        "Jobs",
        job.Id,
        "job.xml");
}
