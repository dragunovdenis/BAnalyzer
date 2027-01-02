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

using System.Security.Cryptography;
using System.Text;
using BAnalyzerCore.Utils;

namespace BAnalyzerCore.TradeSim;

/// <summary>
/// The outcome of loading the accounts of the models.
/// </summary>
/// <param name="States">The accounts that could be loaded.</param>
/// <param name="Problems">What is wrong with the files that could not be, one text per file.</param>
public sealed record ModelAccountsLoadResult(IReadOnlyList<ModelAccountState> States, IReadOnlyList<string> Problems);

/// <summary>
/// Persistence of the accounts of the models.
/// </summary>
public interface IModelAccountStore
{
    /// <summary>
    /// Loads the account of the given model; returns "null" if it has none, and throws if it can't be read.
    /// </summary>
    ModelAccountState Load(string model);

    /// <summary>
    /// Loads the accounts of all the models; never throws.
    /// </summary>
    ModelAccountsLoadResult LoadAll();

    /// <summary>
    /// Saves the given account.
    /// </summary>
    void Save(ModelAccountState state);

    /// <summary>
    /// Puts a copy of the given account aside, where it is kept and not loaded any more.
    /// </summary>
    void Archive(ModelAccountState state);
}

/// <summary>
/// Stores the account of each model in an XML file of its own.
/// </summary>
/// <remarks>
/// A file that can't be read, e.g. one written by a newer version of the program, is left alone: the model can't
/// trade until that is settled, or its trades so far would be lost.
/// </remarks>
public sealed class ModelAccountFileStore : IModelAccountStore
{
    /// <summary>
    /// The extension of the files.
    /// </summary>
    private const string Extension = ".xml";

    /// <summary>
    /// The folder of the accounts that were put aside, within that of the others.
    /// </summary>
    public const string ArchiveFolder = "old";

    /// <summary>
    /// The folder of the files.
    /// </summary>
    public string Folder { get; }

    /// <summary>
    /// The clock; the tests replace it.
    /// </summary>
    internal Func<DateTime> UtcNow { get; init; } = () => DateTime.UtcNow;

    /// <summary>
    /// How often a file is tried to be read or written.
    /// </summary>
    private const int Attempts = 3;

    /// <summary>
    /// Waits between two attempts; the tests replace it.
    /// </summary>
    internal Action Pause { get; init; } = () => Thread.Sleep(30);

    /// <summary>
    /// Constructor.
    /// </summary>
    public ModelAccountFileStore(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        Folder = folder;
    }

    /// <summary>
    /// Returns the path to the file of the given model. The names of models have characters that names of files
    /// can't have, so a part of the hash keeps "a:b" and "a_b" apart.
    /// </summary>
    public string GetFilePath(string model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        var name = string.Concat(model.Select(x => char.IsAsciiLetterOrDigit(x) || x is '.' or '-' ? x : '_'));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(model)))[..8].ToLowerInvariant();

        return Path.Combine(Folder, $"{(name.Length > 80 ? name[..80] : name)}-{hash}{Extension}");
    }

    /// <inheritdoc/>
    public ModelAccountState Load(string model)
    {
        var path = GetFilePath(model);

        if (!File.Exists(path))
            return null;

        var state = LoadFile(path);

        return state.Model == model ? state : throw new InvalidDataException("It belongs to another model.");
    }

    /// <inheritdoc/>
    public ModelAccountsLoadResult LoadAll()
    {
        var states = new List<ModelAccountState>();
        var problems = new List<string>();
        string[] files;

        try
        {
            files = Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*" + Extension) : [];
        }
        catch (Exception e)
        {
            return new ModelAccountsLoadResult([], [$"The folder of the accounts could not be read: {e.Message}"]);
        }

        foreach (var file in files)
            try
            {
                var state = LoadFile(file);

                // The name of the file is what the account of a model is found by.
                if (!string.Equals(Path.GetFileName(file), Path.GetFileName(GetFilePath(state.Model)),
                        StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The file has been renamed or copied.");

                states.Add(state);
            }
            catch (Exception e)
            {
                problems.Add($"The account in \"{Path.GetFullPath(file)}\" could not be loaded " +
                             $"and is left alone: {e.Message}");
            }

        return new ModelAccountsLoadResult(states, problems);
    }

    /// <summary>
    /// Loads the account in the given file; throws if it can't be read.
    /// </summary>
    private ModelAccountState LoadFile(string path)
    {
        ModelAccountState state = null;
        Try(() => state = DataContractSerializationUtils.LoadFromFile<ModelAccountState>(path));

        if (state?.Account != null)
            TradeSimState.Upgrade(state.Account, UtcNow());

        return ModelAccountState.Validate(state) is { } problem ? throw new InvalidDataException(problem) : state;
    }

    /// <inheritdoc/>
    public void Save(ModelAccountState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        Try(() => DataContractSerializationUtils.SaveToFile(GetFilePath(state.Model), state));
    }

    /// <summary>
    /// Reads or writes a file. It is tried again if another program uses the file at that moment: a second instance
    /// of this one reads the accounts regularly, and a file can't be replaced while somebody reads it.
    /// </summary>
    private void Try(Action access)
    {
        for (var attempt = 1;; attempt++)
            try
            {
                access();
                return;
            }
            catch (Exception e) when (attempt < Attempts && e is (IOException or UnauthorizedAccessException))
            {
                Pause();
            }
    }

    /// <inheritdoc/>
    public void Archive(ModelAccountState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var name = $"{Path.GetFileNameWithoutExtension(GetFilePath(state.Model))}-{UtcNow():yyyyMMdd-HHmmss}";
        var path = GetPath(name);

        for (var i = 2; File.Exists(path); i++)
            path = GetPath($"{name}-{i}");

        Try(() => DataContractSerializationUtils.SaveToFile(path, state));

        string GetPath(string file) => Path.Combine(Folder, ArchiveFolder, file + Extension);
    }
}
