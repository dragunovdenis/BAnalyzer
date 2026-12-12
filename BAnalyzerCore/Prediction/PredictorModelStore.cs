//Copyright (c) 2026 Denys Dragunov, dragunovdenis@gmail.com
//Permission is hereby granted, free of charge, to any person obtaining a copy
//of this software and associated documentation files(the "Software"), to deal
//in the Software without restriction, including without limitation the rights
//to use, copy, modify, merge, publish, distribute, sublicense, and /or sell
//copies of the Software, and to permit persons to whom the Software is furnished
//to do so, subject to the following conditions :

//The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

//THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
//INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A
//PARTICULAR PURPOSE AND NONINFRINGEMENT.IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT
//HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION
//OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
//SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

using System.IO.Compression;
using BAnalyzerCore.Utils;

namespace BAnalyzerCore.Prediction;

/// <summary>
/// A model file together with its description.
/// </summary>
public sealed record PredictorModelEntry(string FilePath, PredictorModelInfo Info);

/// <summary>
/// Stores models as ZIP files containing the description ("model.xml") and the serialized net ("net.bin").
/// </summary>
public sealed class PredictorModelStore
{
    /// <summary>Extension of the model files.</summary>
    public const string Extension = ".rnnmodel";

    private const string InfoEntry = "model.xml";
    private const string NetEntry = "net.bin";

    /// <summary>
    /// Folder of the model files.
    /// </summary>
    public string Folder { get; }

    /// <summary>
    /// Constructor.
    /// </summary>
    public PredictorModelStore(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        Folder = folder;
    }

    /// <summary>
    /// Returns the file name (without folder and extension) of the given model.
    /// </summary>
    public static string GetFileStem(PredictorModelInfo info)
    {
        var symbols = info.HasAuxiliary ? $"{info.Symbol}+{info.AuxiliarySymbol}" : info.Symbol;
        var raw = $"{symbols}_{info.Granularity.Name}_{info.Exchange}_{info.CreatedUtc:yyyyMMdd-HHmmss}";
        var invalid = Path.GetInvalidFileNameChars();
        return new string(raw.Select(c => invalid.Contains(c) ? '-' : c).ToArray());
    }

    /// <summary>
    /// Saves the given model to a new file and returns its full path.
    /// </summary>
    public string Save(PredictorModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        Directory.CreateDirectory(Folder);

        var stem = Path.Combine(Path.GetFullPath(Folder), GetFileStem(model.Info));
        var path = stem + Extension;

        for (var i = 1; File.Exists(path); i++)
            path = $"{stem}-{i}{Extension}";

        Write(path, model.Info, model.Net.Serialize());
        return path;
    }

    /// <summary>
    /// Overwrites the description of the model stored in the given file (e.g. to update the note).
    /// </summary>
    public void UpdateInfo(string filePath, PredictorModelInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        var (storedInfo, net) = Read(filePath, readNet: true);

        if (storedInfo.Id != info.Id)
            throw new InvalidOperationException("The description belongs to a different model");

        Write(filePath, info, net);
    }

    /// <summary>
    /// Returns descriptions of all the readable models in the folder (newest first);
    /// unreadable files are skipped.
    /// </summary>
    public IReadOnlyList<PredictorModelEntry> List()
    {
        if (!Directory.Exists(Folder))
            return [];

        var result = new List<PredictorModelEntry>();

        foreach (var path in Directory.EnumerateFiles(Folder, "*" + Extension))
        {
            try
            {
                result.Add(new PredictorModelEntry(Path.GetFullPath(path), Read(path, readNet: false).Info));
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException
                                          or System.Runtime.Serialization.SerializationException or System.Xml.XmlException)
            {
                // Skip unreadable files.
            }
        }

        return result.OrderByDescending(x => x.Info.CreatedUtc).ToArray();
    }

    /// <summary>
    /// Loads the model from the given file. Throws <see cref="InvalidDataException"/> if the file is
    /// not a valid model file, and <see cref="InvalidOperationException"/> if the model was trained
    /// with a native library of a different precision.
    /// </summary>
    public static PredictorModel Load(string filePath)
    {
        var (info, net) = Read(filePath, readNet: true);

        if (info.NativeSinglePrecision != Rnn.IsNativeSinglePrecision)
            throw new InvalidOperationException(
                $"The model was trained with {(info.NativeSinglePrecision ? "single" : "double")} precision " +
                $"native library and can't be used with the {(Rnn.IsNativeSinglePrecision ? "single" : "double")} precision one.");

        Rnn rnn;

        try
        {
            rnn = Rnn.Deserialize(net);
        }
        catch (InvalidOperationException e)
        {
            throw new InvalidDataException($"The net in \"{filePath}\" can't be read: {e.Message}", e);
        }

        try
        {
            return new PredictorModel(info, rnn);
        }
        catch
        {
            rnn.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Deletes the given model file.
    /// </summary>
    public static void Delete(string filePath) => File.Delete(filePath);

    /// <summary>
    /// Reads the description and (optionally) the serialized net from the given file.
    /// </summary>
    private static (PredictorModelInfo Info, byte[] Net) Read(string filePath, bool readNet)
    {
        PredictorModelInfo info;
        byte[] net = null;

        try
        {
            using var archive = ZipFile.OpenRead(filePath);
            var infoEntry = archive.GetEntry(InfoEntry) ?? throw new InvalidDataException($"\"{InfoEntry}\" is missing");

            using (var reader = new StreamReader(infoEntry.Open()))
                info = DataContractSerializationUtils.Deserialize<PredictorModelInfo>(reader.ReadToEnd());

            if (readNet)
            {
                var netEntry = archive.GetEntry(NetEntry) ?? throw new InvalidDataException($"\"{NetEntry}\" is missing");
                using var stream = netEntry.Open();
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                net = memory.ToArray();
            }
        }
        catch (Exception e) when (e is System.Runtime.Serialization.SerializationException or System.Xml.XmlException)
        {
            throw new InvalidDataException($"The model description in \"{filePath}\" can't be read: {e.Message}", e);
        }

        if (info == null || info.Version != PredictorModelInfo.CurrentVersion)
            throw new InvalidDataException($"Unsupported version of the model file \"{filePath}\"");

        if (info.FeatureVersion != FeatureExtractor.Version)
            throw new InvalidDataException($"The model in \"{filePath}\" uses an unsupported version of the features");

        return (info, net);
    }

    /// <summary>
    /// Atomically writes a model file.
    /// </summary>
    private static void Write(string filePath, PredictorModelInfo info, byte[] net) =>
        FileSystemUtils.WriteAtomically(filePath, tempPath =>
        {
            using var archive = ZipFile.Open(tempPath, ZipArchiveMode.Create);

            using (var writer = new StreamWriter(archive.CreateEntry(InfoEntry).Open()))
                writer.Write(DataContractSerializationUtils.Serialize(info));

            using var stream = archive.CreateEntry(NetEntry).Open();
            stream.Write(net);
        });
}
