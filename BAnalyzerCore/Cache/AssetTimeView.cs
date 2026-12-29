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

using BAnalyzerCore.DataStructures;
using static BAnalyzerCore.Cache.ProgressReportDelegates;

namespace BAnalyzerCore.Cache;

/// <summary>
/// Read-only interface for <see cref="AssetTimeView"/>.
/// </summary>
public interface IAssetTimeViewReadOnly
{
    /// <summary>
    /// Collection of all the time granularities present in the view.
    /// </summary>
    IEnumerable<TimeGranularity> Granularities { get; }

    /// <summary>
    /// Returns a read-only instance of block-grid for the given <paramref name="granularity"/>.
    /// Returns null if there is no grid associated with the given <paramref name="granularity"/>.
    /// </summary>
    IBlockGridReadOnly GetGrid(TimeGranularity granularity);
}

/// <summary>
/// Binance exchange data of a certain granularity related to a certain asset.
/// </summary>
public class AssetTimeView : IAssetTimeViewReadOnly
{
    /// <summary>
    /// Grid data.
    /// </summary>
    private readonly Dictionary<int, BlockGrid> _grid = new();

    /// <summary>
    /// Collection of all the time granularities present in the view.
    /// </summary>
    public IEnumerable<TimeGranularity> Granularities => _grid.Values.Select(x =>x.Granularity);

    /// <inheritdoc/>
    public IBlockGridReadOnly GetGrid(TimeGranularity granularity) => _grid.GetValueOrDefault(granularity.Seconds);

    /// <summary>
    /// Subscript operator.
    /// </summary>
    private BlockGrid this[TimeGranularity granularity]
    {
        get
        {
            if (_grid.TryGetValue(granularity.Seconds, out var block))
                return block;

            return _grid[granularity.Seconds] = new BlockGrid(granularity);
        }

        set => _grid[granularity.Seconds] = value;
    }

    /// <summary>
    /// Returns an instance of block-grid for the given <paramref name="granularity"/>.
    /// </summary>
    public BlockGrid GetGridThreadSafe(TimeGranularity granularity)
    {
        lock(this) { return this[granularity]; }
    }

    /// <summary>
    /// "True" if there is nothing to save in the view, e.g. because downloading has failed.
    /// </summary>
    public bool IsEmpty => _grid.Values.All(x => x.Blocks.Count == 0);

    /// <summary>
    /// Saves each non-empty grid into the corresponding subfolder of the
    /// given folder (see <see cref="BlockGrid.SaveThreadSafe"/>).
    /// </summary>
    public void Save(string folderPath, BlockProgressReportingDelegate progressReporter)
    {
        var totalBytesSaved = 0L;
        var totalBlocksSaved = 0L;

        foreach (var grid in _grid.Values.Where(x => x.Blocks.Count > 0))
        {
            var subDir = Directory.CreateDirectory(Path.Combine(folderPath, grid.Granularity.Encode()));
            grid.SaveThreadSafe(subDir.FullName, (blocksSaved, bytesSaved) =>
                progressReporter?.Invoke(totalBlocksSaved + blocksSaved, totalBytesSaved + bytesSaved));

            totalBlocksSaved += grid.Blocks.Count;
            totalBytesSaved += grid.SizeInBytes;
        }
    }

    /// <summary>
    /// Returns subfolders of the given folder containing saved grids. Anything else is
    /// skipped, including what can't be accessed (then the given folder is not one of a "view").
    /// </summary>
    public static IEnumerable<(TimeGranularity Granularity, string Path)> EnumerateGridFolders(string folderPath) =>
        Directory.EnumerateDirectories(folderPath, "*", new EnumerationOptions { AttributesToSkip = 0 })
            .Select(x => (Granularity: TimeGranularity.Decode(Path.GetFileName(x)), Path: x))
            .Where(x => x.Granularity.IsValid);

    /// <summary>
    /// Loads an instance of "asset-view" from the
    /// data in the given <paramref name="folderPath"/>
    /// which was previously saved there by <see cref="Save"/>.
    /// </summary>
    public static AssetTimeView Load(string folderPath, BlockProgressReportingDelegate progressReporter)
    {
        var result = new AssetTimeView();

        var totalBytesLoaded = 0L;
        var totalBlocksLoaded = 0L;

        foreach (var (granularity, dir) in EnumerateGridFolders(folderPath))
        {
            result[granularity] = BlockGrid.Load(granularity, dir,
                (blocksLoaded, bytesLoaded) =>
                    progressReporter?.Invoke(totalBlocksLoaded + blocksLoaded,
                        totalBytesLoaded + bytesLoaded));

            totalBlocksLoaded += result[granularity].Blocks.Count;
            totalBytesLoaded += result[granularity].SizeInBytes;
        }

        return result;
    }
}