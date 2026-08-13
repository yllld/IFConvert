using System.Security;

namespace ConverterIFC.RevitIntegration;

public sealed class AddinInstaller
{
    private const string AddinId = "B6ED51CF-EE9D-4F98-9B22-DC8C95FA7484";

    public string GetPluginPath(string applicationDirectory, int version) =>
        Path.Combine(applicationDirectory, "Plugins", version.ToString(), $"ConverterIFC.Revit.{version}.dll");

    public string InstallForCurrentUser(string applicationDirectory, int version)
    {
        var pluginPath = GetPluginPath(applicationDirectory, version);
        if (!File.Exists(pluginPath))
        {
            throw new FileNotFoundException(
                $"Не найдена сборка плагина для Revit {version}.",
                pluginPath);
        }

        var manifestDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Autodesk",
            "Revit",
            "Addins",
            version.ToString());
        Directory.CreateDirectory(manifestDirectory);

        var legacyManifestPath = Path.Combine(manifestDirectory, "ConverterIFC.addin");
        if (File.Exists(legacyManifestPath))
        {
            File.Delete(legacyManifestPath);
        }

        var manifestPath = Path.Combine(manifestDirectory, "IFConvert.addin");
        var escapedAssemblyPath = SecurityElement.Escape(Path.GetFullPath(pluginPath));
        var manifest = $"""
                       <?xml version="1.0" encoding="utf-8" standalone="no"?>
                       <RevitAddIns>
                         <AddIn Type="Application">
                           <Name>IFConvert Queue</Name>
                           <Assembly>{escapedAssemblyPath}</Assembly>
                           <AddInId>{AddinId}</AddInId>
                           <FullClassName>ConverterIFC.Revit.ExportApplication</FullClassName>
                           <VendorId>CNVI</VendorId>
                           <VendorDescription>IFConvert — RVT to IFC batch converter</VendorDescription>
                         </AddIn>
                       </RevitAddIns>
                       """;

        File.WriteAllText(manifestPath, manifest);
        return manifestPath;
    }
}
