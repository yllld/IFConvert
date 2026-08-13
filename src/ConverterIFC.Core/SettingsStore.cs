using System.Xml.Serialization;

namespace ConverterIFC.Configuration;

public sealed class SettingsStore
{
    private static readonly XmlSerializer Serializer = new(typeof(AppSettings));
    private readonly string? _legacySettingsPath;

    public SettingsStore(string? settingsPath = null)
    {
        if (settingsPath is not null)
        {
            SettingsPath = settingsPath;
            return;
        }

        var localApplicationData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        SettingsPath = Path.Combine(localApplicationData, "IFConvert", "settings.xml");
        _legacySettingsPath = Path.Combine(localApplicationData, "ConverterIFC", "settings.xml");
    }

    public string SettingsPath { get; }

    public AppSettings Load()
    {
        var sourcePath = SettingsPath;
        if (!File.Exists(sourcePath) && _legacySettingsPath is not null && File.Exists(_legacySettingsPath))
        {
            sourcePath = _legacySettingsPath;
        }

        if (!File.Exists(sourcePath))
        {
            return new AppSettings();
        }

        try
        {
            AppSettings settings;
            using (var stream = File.OpenRead(sourcePath))
            {
                settings = (AppSettings?)Serializer.Deserialize(stream) ?? new AppSettings();
            }

            if (!string.Equals(sourcePath, SettingsPath, StringComparison.OrdinalIgnoreCase))
            {
                Save(settings);
            }

            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        var directory = Path.GetDirectoryName(SettingsPath)!;
        Directory.CreateDirectory(directory);
        var tempPath = SettingsPath + ".tmp";
        using (var stream = File.Create(tempPath))
        {
            Serializer.Serialize(stream, settings);
        }

        File.Move(tempPath, SettingsPath, true);
    }
}
