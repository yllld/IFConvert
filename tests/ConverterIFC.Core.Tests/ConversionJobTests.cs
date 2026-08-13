using ConverterIFC.Configuration;
using ConverterIFC.Contracts;
using ConverterIFC.Jobs;
using ConverterIFC.RevitDiscovery;
using ConverterIFC.Storage;
using OpenMcdf;
using System.Text;
using Xunit;

namespace ConverterIFC.Core.Tests;

public sealed class ConversionJobTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ConverterIFC-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void Scan_RespectsSubdirectoryFlag()
    {
        var source = Path.Combine(_root, "source");
        var nested = Path.Combine(source, "nested");
        Directory.CreateDirectory(nested);
        File.WriteAllText(Path.Combine(source, "one.rvt"), "test");
        File.WriteAllText(Path.Combine(nested, "two.rvt"), "test");
        File.WriteAllText(Path.Combine(source, "ignore.txt"), "test");

        Assert.Single(ConversionJobFactory.Scan(source, false));
        Assert.Equal(2, ConversionJobFactory.Scan(source, true).Count);
    }

    [Fact]
    public void Create_PreservesRelativeFoldersAndUsesIfcExtension()
    {
        var source = Path.Combine(_root, "source");
        var output = Path.Combine(_root, "output");
        var nested = Path.Combine(source, "section");
        Directory.CreateDirectory(nested);
        File.WriteAllText(Path.Combine(nested, "building.rvt"), "test");

        var job = ConversionJobFactory.Create(source, output, 2025, true, false);

        var item = Assert.Single(job.Items);
        Assert.Equal(2025, job.RevitVersion);
        Assert.Equal(Path.Combine(output, "section", "building.ifc"), item.OutputPath);
        Assert.Equal(ItemStates.Queued, item.State);
    }

    [Fact]
    public void CreateForFiles_ContainsOnlyRequestedVersionGroup()
    {
        var source = Path.Combine(_root, "source");
        var output = Path.Combine(_root, "output");
        Directory.CreateDirectory(source);
        var first = Path.Combine(source, "first.rvt");
        var second = Path.Combine(source, "second.rvt");
        File.WriteAllText(first, "test");
        File.WriteAllText(second, "test");

        var job = ConversionJobFactory.CreateForFiles(source, output, 2023, new[] { second }, false);

        var item = Assert.Single(job.Items);
        Assert.Equal(2023, job.RevitVersion);
        Assert.Equal(second, item.SourcePath);
        Assert.Equal(Path.Combine(output, "second.ifc"), item.OutputPath);
    }

    [Fact]
    public void JobFileStore_RoundTripsStatus()
    {
        var path = Path.Combine(_root, "job", "job.xml");
        var job = new ConversionJob
        {
            Id = "test-job",
            RevitVersion = 2022,
            State = JobStates.Running,
            Items =
            {
                new ConversionItem
                {
                    SourcePath = @"C:\Models\sample.rvt",
                    OutputPath = @"C:\IFC\sample.ifc",
                    State = ItemStates.Exporting
                }
            }
        };

        JobFileStore.Save(path, job);
        var restored = JobFileStore.Load(path);

        Assert.Equal(job.Id, restored.Id);
        Assert.Equal(JobStates.Running, restored.State);
        Assert.Equal(ItemStates.Exporting, Assert.Single(restored.Items).State);
    }

    [Fact]
    public void JobFileStore_TryLoadReturnsFalseForPartialXml()
    {
        var path = Path.Combine(_root, "partial", "job.xml");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "<ConversionJob>");

        var loaded = JobFileStore.TryLoad(path, out var job);

        Assert.False(loaded);
        Assert.Null(job);
    }

    [Fact]
    public void SettingsStore_RoundTripsCustomRevitPath()
    {
        var path = Path.Combine(_root, "settings", "settings.xml");
        var store = new SettingsStore(path);
        var settings = new AppSettings
        {
            SelectedRevitVersion = 2026,
            SourceDirectory = @"C:\Models",
            RevitPaths =
            {
                new RevitPathSetting { Version = 2026, ExecutablePath = @"D:\Revit 2026\Revit.exe" }
            }
        };

        store.Save(settings);
        var restored = store.Load();

        Assert.Equal(2026, restored.SelectedRevitVersion);
        Assert.Equal(@"D:\Revit 2026\Revit.exe", Assert.Single(restored.RevitPaths).ExecutablePath);
    }

    [Theory]
    [InlineData(2021)]
    [InlineData(2022)]
    [InlineData(2023)]
    [InlineData(2024)]
    [InlineData(2025)]
    [InlineData(2026)]
    public void RvtVersionDetector_ReadsBasicFileInfoStream(int version)
    {
        var path = Path.Combine(_root, $"model-{version}.rvt");
        Directory.CreateDirectory(_root);
        using (var root = RootStorage.Create(path))
        using (var stream = root.CreateStream("BasicFileInfo"))
        {
            var data = Encoding.Unicode.GetBytes(
                $"Autodesk Revit {version}\r\nFormat: {version}\r\nBuild: test\0");
            stream.Write(data, 0, data.Length);
            root.Flush();
        }

        var result = new RvtVersionDetector().Detect(path);

        Assert.True(result.Success, result.Message);
        Assert.True(result.IsSupported);
        Assert.Equal(version, result.Version);
    }

    [Fact]
    public void RvtVersionDetector_ReportsUnsupportedVersion()
    {
        var result = new RvtVersionDetector().ParseBasicFileInfo("Format: 2020");

        Assert.True(result.Success);
        Assert.False(result.IsSupported);
        Assert.Equal(2020, result.Version);
    }

    [Fact]
    public void RvtVersionDetector_ReadsBigEndianBasicFileInfo()
    {
        var path = Path.Combine(_root, "big-endian-2025.rvt");
        Directory.CreateDirectory(_root);
        using (var root = RootStorage.Create(path))
        using (var stream = root.CreateStream("BasicFileInfo"))
        {
            var data = Encoding.BigEndianUnicode.GetBytes(
                "Worksharing: Not enabled\r\nFormat: 2025\r\nRevit Build: Autodesk Revit 2025\0");
            stream.Write(data, 0, data.Length);
            root.Flush();
        }

        var result = new RvtVersionDetector().Detect(path);

        Assert.True(result.Success, result.Message);
        Assert.Equal(2025, result.Version);
    }

    [Fact]
    public void RvtVersionDetector_HandlesControlCharactersInsideFormatLabel()
    {
        var result = new RvtVersionDetector().ParseBasicFileInfo(
            "Build: 20210921_1515 F\0o\0r\0m\0a\0t\0:\0 2022");

        Assert.True(result.Success, result.Message);
        Assert.Equal(2022, result.Version);
    }

    [Fact]
    public void RvtVersionDetector_UsesStandaloneYearAsFallback()
    {
        var result = new RvtVersionDetector().ParseBasicFileInfo(
            "metadata\0 2024 \0Build information");

        Assert.True(result.Success, result.Message);
        Assert.Equal(2024, result.Version);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)
            && Path.GetFullPath(_root).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase))
        {
            Directory.Delete(_root, true);
        }
    }
}
