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
/// Persistence of the accounts of the models.
/// </summary>
public interface IModelAccountStore
{
    /// <summary>
    /// Loads the account of the given model; returns "null" if it has none, and throws if it can't be read.
    /// </summary>
    ModelAccountState Load(string model);

    /// <summary>
    /// Saves the given account.
    /// </summary>
    void Save(ModelAccountState state);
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
    /// The folder of the files.
    /// </summary>
    public string Folder { get; }

    /// <summary>
    /// The clock; the tests replace it.
    /// </summary>
    internal Func<DateTime> UtcNow { get; init; } = () => DateTime.UtcNow;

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

        return Path.Combine(Folder, $"{(name.Length > 80 ? name[..80] : name)}-{hash}.xml");
    }

    /// <inheritdoc/>
    public ModelAccountState Load(string model)
    {
        var path = GetFilePath(model);

        if (!File.Exists(path))
            return null;

        var state = DataContractSerializationUtils.LoadFromFile<ModelAccountState>(path);

        if (state?.Account != null)
            TradeSimState.Upgrade(state.Account, UtcNow());

        if ((ModelAccountState.Validate(state) ?? (state.Model == model ? null : "It belongs to another model."))
            is { } problem)
            throw new InvalidDataException(problem);

        return state;
    }

    /// <inheritdoc/>
    public void Save(ModelAccountState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        DataContractSerializationUtils.SaveToFile(GetFilePath(state.Model), state);
    }
}
