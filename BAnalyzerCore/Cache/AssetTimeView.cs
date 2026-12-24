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
    /// Saves the "view" into the given folder.
    /// </summary>
    public void Save(string folderPath, BlockProgressReportingDelegate progressReporter) =>
        Save(folderPath, progressReporter, (grid, path, reporter) => grid.SaveThreadSafe(path, reporter));

    /// <summary>
    /// Saves each grid into the corresponding subfolder of the given folder using the given <paramref name="gridSaver"/>.
    /// </summary>
    private void Save(string folderPath, BlockProgressReportingDelegate progressReporter,
        Action<BlockGrid, string, BlockProgressReportingDelegate> gridSaver)
    {
        var totalBytesSaved = 0L;
        var totalBlocksSaved = 0L;

        foreach (var (_, grid) in _grid)
        {
            var subDir = Directory.CreateDirectory(Path.Combine(folderPath, grid.Granularity.Encode()));
            gridSaver(grid, subDir.FullName, (blocksSaved, bytesSaved) =>
                progressReporter?.Invoke(totalBlocksSaved + blocksSaved, totalBytesSaved + bytesSaved));

            totalBlocksSaved += grid.Blocks.Count;
            totalBytesSaved += grid.SizeInBytes;
        }
    }

    /// <summary>
    /// Brings content of the given folder in line with the "asset-view" writing only
    /// the data that has changed (see <see cref="BlockGrid.SaveChangesThreadSafe"/>).
    /// </summary>
    public void SaveChanges(string folderPath, BlockProgressReportingDelegate progressReporter) =>
        Save(folderPath, progressReporter, (grid, path, reporter) => grid.SaveChangesThreadSafe(path, reporter));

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

        foreach (var dir in Directory.EnumerateDirectories(folderPath))
        {
            var granularity = TimeGranularity.Decode(Path.GetFileName(dir));

            if (!granularity.IsValid)
                continue;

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