using System;
using System.IO;
using System.Threading;
using System.Xml.Serialization;
using ConverterIFC.Contracts;

namespace ConverterIFC.Storage;

public static class JobFileStore
{
    private static readonly XmlSerializer Serializer = new(typeof(ConversionJob));

    public static ConversionJob Load(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return (ConversionJob)(Serializer.Deserialize(stream)
            ?? throw new InvalidDataException("Файл задания не содержит данных."));
    }

    public static bool TryLoad(string path, out ConversionJob? job)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                job = Load(path);
                return true;
            }
            catch (IOException)
            {
                if (attempt < 3)
                {
                    Thread.Sleep(80);
                }
            }
            catch (InvalidOperationException)
            {
                if (attempt < 3)
                {
                    Thread.Sleep(80);
                }
            }
        }

        job = null;
        return false;
    }

    public static void Save(string path, ConversionJob job)
    {
        var directory = Path.GetDirectoryName(path)
            ?? throw new InvalidOperationException("У файла задания отсутствует каталог.");
        Directory.CreateDirectory(directory);

        var temporaryPath = path + ".tmp";
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                using (var stream = new FileStream(
                           temporaryPath,
                           FileMode.Create,
                           FileAccess.Write,
                           FileShare.None))
                {
                    Serializer.Serialize(stream, job);
                    stream.Flush(true);
                }

                if (File.Exists(path))
                {
                    File.Replace(temporaryPath, path, null, true);
                }
                else
                {
                    File.Move(temporaryPath, path);
                }

                return;
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(100);
            }
        }
    }
}
