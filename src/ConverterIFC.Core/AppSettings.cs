using System.Xml.Serialization;

namespace ConverterIFC.Configuration;

[Serializable]
[XmlRoot("ConverterIFCSettings")]
public sealed class AppSettings
{
    public string SourceDirectory { get; set; } = string.Empty;
    public string OutputDirectory { get; set; } = string.Empty;
    public int SelectedRevitVersion { get; set; } = 2022;
    public bool AutoDetectVersion { get; set; } = true;
    public bool IncludeSubdirectories { get; set; }
    public bool OverwriteExisting { get; set; }
    public bool MinimizeRevit { get; set; } = true;

    [XmlArray("RevitPaths")]
    [XmlArrayItem("Revit")]
    public List<RevitPathSetting> RevitPaths { get; set; } = new();
}

[Serializable]
public sealed class RevitPathSetting
{
    [XmlAttribute]
    public int Version { get; set; }

    [XmlText]
    public string ExecutablePath { get; set; } = string.Empty;
}
