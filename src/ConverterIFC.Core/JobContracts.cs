using System;
using System.Collections.Generic;
using System.Xml.Serialization;

namespace ConverterIFC.Contracts;

public static class JobStates
{
    public const string Queued = "Queued";
    public const string StartingRevit = "StartingRevit";
    public const string Running = "Running";
    public const string Completed = "Completed";
    public const string CompletedWithErrors = "CompletedWithErrors";
    public const string Failed = "Failed";
}

public static class ItemStates
{
    public const string Queued = "Queued";
    public const string Opening = "Opening";
    public const string Exporting = "Exporting";
    public const string Completed = "Completed";
    public const string Skipped = "Skipped";
    public const string Failed = "Failed";
}

[Serializable]
[XmlRoot("ConversionJob")]
public sealed class ConversionJob
{
    public string Id { get; set; } = string.Empty;
    public int RevitVersion { get; set; }
    public string OutputDirectory { get; set; } = string.Empty;
    public string LogPath { get; set; } = string.Empty;
    public bool OverwriteExisting { get; set; }
    public string State { get; set; } = JobStates.Queued;
    public string Message { get; set; } = string.Empty;
    public string CreatedUtc { get; set; } = string.Empty;
    public string StartedUtc { get; set; } = string.Empty;
    public string FinishedUtc { get; set; } = string.Empty;
    public int RevitProcessId { get; set; }

    [XmlArray("Items")]
    [XmlArrayItem("Item")]
    public List<ConversionItem> Items { get; set; } = new();
}

[Serializable]
public sealed class ConversionItem
{
    public string SourcePath { get; set; } = string.Empty;
    public string OutputPath { get; set; } = string.Empty;
    public string State { get; set; } = ItemStates.Queued;
    public string Message { get; set; } = string.Empty;
    public string DetectedFormat { get; set; } = string.Empty;
    public string StartedUtc { get; set; } = string.Empty;
    public string FinishedUtc { get; set; } = string.Empty;
}
