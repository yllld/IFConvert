using System.Text;
using System.Text.RegularExpressions;
using OpenMcdf;

namespace ConverterIFC.RevitDiscovery;

public sealed class RvtVersionDetector
{
    private const int MaximumBasicFileInfoSize = 16 * 1024 * 1024;
    private static readonly Regex FormatRegex = new(
        @"F\W*o\W*r\W*m\W*a\W*t[\s\S]{0,80}?(?<year>20\d{2})(?!\d)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex ProductRegex = new(
        @"R\W*e\W*v\W*i\W*t[\s\S]{0,80}?(?<year>20\d{2})(?!\d)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex StandaloneYearRegex = new(
        @"(?<!\d)(?<year>20\d{2})(?!\d)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public RevitVersionDetection Detect(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return RevitVersionDetection.Failure("Файл RVT не найден.");
        }

        try
        {
            using var root = RootStorage.OpenRead(filePath);
            using var stream = root.OpenStream("BasicFileInfo");
            if (stream.Length <= 0 || stream.Length > MaximumBasicFileInfoSize)
            {
                return RevitVersionDetection.Failure("Поток BasicFileInfo имеет некорректный размер.");
            }

            using var buffer = new MemoryStream((int)stream.Length);
            stream.CopyTo(buffer);
            var rawData = buffer.ToArray();
            var decodedVariants = new[]
            {
                Encoding.Unicode.GetString(rawData).TrimEnd('\0'),
                Encoding.BigEndianUnicode.GetString(rawData).TrimEnd('\0')
            };

            foreach (var decoded in decodedVariants)
            {
                if (TryParseLabeledVersion(decoded, out var version))
                {
                    return CreateDetection(version);
                }
            }

            foreach (var decoded in decodedVariants)
            {
                if (TryParseStandaloneVersion(decoded, out var version))
                {
                    return CreateDetection(version);
                }
            }

            return RevitVersionDetection.Failure("Версия Revit не найдена в BasicFileInfo.");
        }
        catch (Exception exception)
        {
            return RevitVersionDetection.Failure(
                "Не удалось прочитать BasicFileInfo: " + exception.Message);
        }
    }

    public RevitVersionDetection ParseBasicFileInfo(string basicFileInfo)
    {
        if (string.IsNullOrWhiteSpace(basicFileInfo))
        {
            return RevitVersionDetection.Failure("BasicFileInfo не содержит данных.");
        }

        if (TryParseLabeledVersion(basicFileInfo, out var version)
            || TryParseStandaloneVersion(basicFileInfo, out version))
        {
            return CreateDetection(version);
        }

        return RevitVersionDetection.Failure("Версия Revit не найдена в BasicFileInfo.");
    }

    private static bool TryParseLabeledVersion(string value, out int version)
    {
        var match = FormatRegex.Match(value);
        if (!match.Success)
        {
            match = ProductRegex.Match(value);
        }

        return int.TryParse(match.Groups["year"].Value, out version);
    }

    private static bool TryParseStandaloneVersion(string value, out int version)
    {
        var match = StandaloneYearRegex.Match(value);
        return int.TryParse(match.Groups["year"].Value, out version);
    }

    private static RevitVersionDetection CreateDetection(int version)
    {
        var supported = version is >= RevitInstallLocator.MinimumVersion and <= RevitInstallLocator.MaximumVersion;
        return new RevitVersionDetection(
            version,
            supported,
            supported
                ? $"Определён Revit {version}."
                : $"Определён Revit {version}, но конвертер поддерживает только 2021–2026.");
    }
}

public sealed record RevitVersionDetection(int? Version, bool IsSupported, string Message)
{
    public bool Success => Version.HasValue;

    public static RevitVersionDetection Failure(string message) => new(null, false, message);
}
