//Copyright (c) 2025 Denys Dragunov, dragunovdenis@gmail.com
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

using BAnalyzerCore.Utils;
using static BAnalyzerCore.Cache.ProgressReportDelegates;

namespace BAnalyzerCore.Cache;

/// <summary>
/// Read-only interface for <see cref="Cache"/>
/// </summary>
public interface ICacheReadOnly
{
    /// <summary>
    /// Returns read-only instance of "asset time view" associated with the given <paramref name="symbol"/>.
    /// Returns null if the given <paramref name="symbol"/> has no "asset time view" associated with it.
    /// </summary>
    IAssetTimeViewReadOnly Get(string symbol);

    /// <summary>
    /// Collection of all the symbols present in teh cache.
    /// </summary>
    public IReadOnlyCollection<string> CachedSymbols { get; }
}

/// <summary>
/// Functionality allowing to cache "k-line" series.
/// </summary>
public class Cache : ICacheReadOnly
{
    private readonly Dictionary<string, AssetTimeView> _data = new();

    /// <summary>
    /// Guards the file containing name of the exchange.
    /// </summary>
    private readonly object _exchangeFileLock = new();

    /// <summary>
    /// Name of the file (in the root of the cache folder) containing name of the exchange.
    /// </summary>
    private const string ExchangeFileName = "exchange.txt";

    /// <summary>
    /// Name of the exchange the data comes from; "null" if it is unknown. Data of different exchanges
    /// must be kept in different caches, since the symbols of the exchanges coincide.
    /// </summary>
    public string Exchange { get; set; }

    /// <summary>
    /// Saves name of the exchange (if it is known) to the given folder.
    /// </summary>
    private void SaveExchange(string folderPath)
    {
        if (!string.IsNullOrEmpty(Exchange))
            FileSystemUtils.WriteAtomically(Path.Combine(folderPath, ExchangeFileName),
                tempPath => File.WriteAllText(tempPath, Exchange));
    }

    /// <summary>
    /// Returns name of the exchange saved in the given folder or "null" if there is no such information.
    /// </summary>
    public static string LoadExchange(string folderPath)
    {
        var filePath = Path.Combine(folderPath, ExchangeFileName);

        if (!File.Exists(filePath))
            return null;

        var result = File.ReadAllText(filePath).Trim();

        return result.Length > 0 ? result : null;
    }

    /// <inheritdoc/>
    public IAssetTimeViewReadOnly Get(string symbol) => _data.GetValueOrDefault(symbol);

    /// <summary>
    /// Returns an existing asset-view object associated with the given pair of keys
    /// or a newly created one (if such an object does not exist yet).
    /// </summary>
    private AssetTimeView this[string symbol]
    {
        get
        {
            if (_data.TryGetValue(symbol, out var view))
                return view;

            return _data[symbol] = new AssetTimeView();
        }

        set => _data[symbol] = value;
    }

    /// <inheritdoc/>
    public IReadOnlyCollection<string> CachedSymbols => _data.Keys;

    /// <summary>
    /// Returns instance of asset-view associated with the given <paramref name="symbol"/>.
    /// </summary>
    public AssetTimeView GetAssetViewThreadSafe(string symbol)
    {
        lock (this) { return this[symbol]; }
    }

    /// <summary>
    /// "True" if there is nothing to save in the cache.
    /// </summary>
    public bool IsEmpty
    {
        get
        {
            AssetTimeView[] views;

            lock (this) { views = [.. _data.Values]; }

            return views.All(x => { lock (x) { return x.IsEmpty; } });
        }
    }

    /// <summary>
    /// Returns "true" if there is a saved cache in the given folder.
    /// </summary>
    public static bool ExistsIn(string folderPath) =>
        Directory.Exists(folderPath) && EnumerateSymbolFolders(folderPath).Any();

    /// <summary>
    /// Returns subfolders of the given folder containing data of symbols. Anything
    /// else is skipped, since a cache can be saved to a folder with other content.
    /// </summary>
    private static IEnumerable<string> EnumerateSymbolFolders(string folderPath) =>
        Directory.EnumerateDirectories(folderPath).Where(x => AssetTimeView.EnumerateGridFolders(x).Any());

    /// <summary>
    /// Saves the cache into the given folder. Everything else in the folder is left alone, including the
    /// saved data that is not in the cache. Throws <see cref="InvalidOperationException"/>
    /// if the folder contains data of another exchange.
    /// </summary>
    public void Save(string folderPath, GeneralProgressReportingDelegate progressReporter)
    {
        if (LoadExchange(folderPath) is { } savedExchange && savedExchange != Exchange)
            throw new InvalidOperationException($"The folder \"{folderPath}\" contains data of {savedExchange}. " +
                $"Data of {Exchange ?? "an unknown exchange"} has to be saved to another folder.");

        string[] symbols;

        lock (this) { symbols = [.. _data.Keys]; }

        foreach (var symbol in symbols)
            SaveSymbol(folderPath, symbol, (blocksSaved, bytesSaved) =>
                progressReporter?.Invoke(symbol, blocksSaved, bytesSaved));
    }

    /// <summary>
    /// Loads an instance of cache from the data in the given
    /// folder (which was previously saved there by <see cref="Save"/>)
    /// </summary>
    public static Cache Load(string folderPath, GeneralProgressReportingDelegate progressReporter)
    {
        var result = new Cache { Exchange = LoadExchange(folderPath) };

        foreach (var dir in EnumerateSymbolFolders(folderPath))
        {
            var symbol = Path.GetFileName(dir).ToUpper();
            result[symbol] = AssetTimeView.Load(dir, (blocksLoaded, bytesLoaded) =>
                                 progressReporter?.Invoke(symbol, blocksLoaded, bytesLoaded)) ??
                             throw new InvalidOperationException("Failed to load asset view data");
        }

        return result;
    }

    /// <summary>
    /// Saves data of the given <paramref name="symbol"/> into the corresponding subfolder of the
    /// given <paramref name="folderPath"/>. Only the data that has changed since it was loaded from
    /// (or saved to) the same folder gets written; the previous version of the data is deleted last.
    /// Saved data that is not in the cache is kept (see <see cref="BlockGrid.SaveThreadSafe"/>).
    /// Does nothing if the cache contains no data for the given <paramref name="symbol"/>.
    /// </summary>
    public void SaveSymbol(string folderPath, string symbol, BlockProgressReportingDelegate progressReporter = null)
    {
        AssetTimeView view;

        lock (this)
        {
            if (!_data.TryGetValue(symbol, out view))
                return;
        }

        // The asset view uses itself as a lock object when adding new grids.
        lock (view)
        {
            if (view.IsEmpty)
                return;

            var subDir = Directory.CreateDirectory(Path.Combine(folderPath, symbol));

            // Symbols can be saved at the same time, but share this file.
            lock (_exchangeFileLock)
            {
                if (LoadExchange(folderPath) != Exchange)
                    SaveExchange(folderPath);
            }

            view.Save(subDir.FullName, progressReporter);
        }
    }

    /// <summary>
    /// Loads data of the given <paramref name="symbol"/> saved previously by <see cref="SaveSymbol"/>
    /// (or <see cref="Save"/>) into the given <paramref name="folderPath"/>, replacing the data of the
    /// symbol currently present in the cache. Returns "false" if there is no data to load.
    /// </summary>
    public bool LoadSymbol(string folderPath, string symbol, BlockProgressReportingDelegate progressReporter = null)
    {
        var subDir = Path.Combine(folderPath, symbol);

        if (!Directory.Exists(subDir))
            return false;

        var view = AssetTimeView.Load(subDir, progressReporter) ??
                   throw new InvalidOperationException("Failed to load asset view data");

        lock (this) { this[symbol] = view; }

        return true;
    }
}