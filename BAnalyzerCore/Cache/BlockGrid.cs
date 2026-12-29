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

using BAnalyzerCore.DataConversionUtils;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Utils;
using static BAnalyzerCore.Cache.ProgressReportDelegates;

namespace BAnalyzerCore.Cache;

/// <summary>
/// Read-only interface for <see cref="BlockGrid"/>.
/// </summary>
public interface IBlockGridReadOnly
{
    /// <summary>
    /// Granularity of the grid.
    /// </summary>
    TimeGranularity Granularity { get; }

    /// <summary>
    /// Returns a collection of "k-lines" that covers the given time interval
    /// or null if the data in the grid do not (fully) cover the interval.
    /// In the latter case <paramref name="gapIndicator"/> indicates the part
    /// of the requested interval which is missing in the grid.
    /// </summary>
    IList<KLine> Retrieve(DateTime timeBegin, DateTime timeEnd, out TimeInterval gapIndicator);
}

/// <summary>
/// A collection of blocks aligned along certain time-grid.
/// </summary>
public class BlockGrid : IBlockGridReadOnly
{
    private readonly TimeGranularity _granularity;

    /// <summary>
    /// Granularity of the grid.
    /// </summary>
    public TimeGranularity Granularity => _granularity;

    /// <summary>
    /// Constructor.
    /// </summary>
    public BlockGrid(TimeGranularity granularity) => _granularity = granularity;

    /// <summary>
    /// Constructor.
    /// </summary>
    public BlockGrid(TimeGranularity granularity, IList<KLineBlock> blocks) :
        this(granularity) => _blocks = blocks.ToList();

    private readonly List<KLineBlock> _blocks = new();

    /// <summary>
    /// Approximate size of the current instance in bytes.
    /// </summary>
    public int SizeInBytes => _blocks.Sum(x => x.SizeInBytes);

    /// <summary>
    /// Returns "begin" time of the "earliest" block in the
    /// grid or the "max-time" if the grid has no blocks in it.
    /// </summary>
    public DateTime Begin => _blocks.IsNullOrEmpty() ? DateTime.MaxValue : _blocks.First().Begin;

    /// <summary>
    /// Returns "end" time of the "latest" block in the
    /// grid or the "min-time" if the grid has no blocks in it.
    /// </summary>
    public DateTime End => _blocks.IsNullOrEmpty() ? DateTime.MinValue : _blocks.Last().End;

    /// <summary>
    /// Collection of blocks.
    /// </summary>
    public IReadOnlyList<IKLineBlockReadOnly> Blocks => _blocks;

    /// <summary>
    /// Returns "true" if there are no chronological "gaps" in-between blocks in the grid.
    /// Otherwise, "false" is returned.
    /// </summary>
    public bool CheckChronologicalIntegrity()
    {
        for (var blockId = 1; blockId < _blocks.Count; blockId++)
            if (_blocks[blockId].Begin != _blocks[blockId - 1].End)
                return false;

        return true;
    }

    /// <summary>
    /// Returns index of the first block whose "end time"
    /// is not less than the given <param name="time"/>.
    /// In case there is no such a block "-1" is returned.
    /// </summary>
    private int LowerBound(DateTime time) => Blocks.LowerBoundTime(b => b.End, time);

    /// <summary>
    /// Returns index of a block covering a time interval
    /// containing the given <param name="endTime"/> point,
    /// or "-1" if such a block is not present.
    /// NB: by design, the block whose index is returned can't have
    /// its "begin" time be equal to <param name="endTime"/>
    /// </summary>
    private int FindEndBlock(DateTime endTime)
    {
        var candidateId = LowerBound(endTime);

        if (candidateId == Blocks.Count || Blocks[candidateId].Begin >= endTime)
            return -1;

        return candidateId;
    }

    /// <summary>
    /// Returns index of the block containing the given <param name="beginTime"/>
    /// or "-1" of there is no such a block.
    /// NB: by design, the block whose index is returned can't have
    /// its "end" time be equal to <param name="beginTime"/>.
    /// </summary>
    private int FindBeginBlock(DateTime beginTime)
    {
        var guess = Blocks.UpperBoundTime(x => x.Begin, beginTime) - 1;

        if (guess >= 0 && Blocks[guess].End > beginTime)
            return guess;

        return -1;
    }

    /// <summary>
    /// Returns "true" if all the blocks are ordered in ascending order (chronologically).
    /// </summary>
    private bool BlocksAreOrdered()
    {
        for (var blockId = 1; blockId < Blocks.Count; blockId++)
            if (Blocks[blockId - 1].End > Blocks[blockId].Begin) return false;

        return true;
    }

    /// <summary>
    /// Returns "true" if the block grid contains data to fill the interval represented
    /// with <param name="timeBegin"/> and <param name="timeEnd"/> end-points in which case
    /// the output parameters <param name="blockIdBegin"/> and <param name="blockIdEnd"/>
    /// will be assigned indices of the blocks that cover points <param name="timeBegin"/>
    /// and <param name="timeEnd"/> respectively.
    /// In case "false" is returned, the data in the requested time interval can't be
    /// retrieved to the full extent. However, in the latter case values of the output
    /// parameters <param name="blockIdBegin"/> and <param name="blockIdEnd"/> (if non-negative)
    /// are equal to the blocks that are adjacent to the "gap" of missing data,
    /// from the left and from the right respectively.
    /// </summary>
    private bool CanRetrieveData(DateTime timeBegin, DateTime timeEnd, out int blockIdBegin, out int blockIdEnd)
    {
        blockIdBegin = -1;
        blockIdEnd = -1;

        if (timeBegin >= timeEnd) return false;

        blockIdBegin = FindBeginBlock(timeBegin);

        if (blockIdBegin >= 0)
        {
            blockIdEnd = blockIdBegin;

            while (blockIdEnd + 1 < Blocks.Count &&
                   Blocks[blockIdEnd].IsAdjacentAndPrecedingTo(Blocks[blockIdEnd + 1]) &&
                   Blocks[blockIdEnd].End < timeEnd)
            {
                blockIdEnd++;
            }

            if (Blocks[blockIdEnd].End >= timeEnd)
                return true;

            blockIdBegin = blockIdEnd;
            blockIdEnd = -1;
        }

        blockIdEnd = FindEndBlock(timeEnd);

        if (blockIdEnd < 0) return false;

        while (blockIdEnd - 1 >= 0 && Blocks[blockIdEnd - 1].IsAdjacentAndPrecedingTo(Blocks[blockIdEnd]))
            blockIdEnd--;

        return false;
    }

    /// <summary>
    /// Returns a collection of "k-lines" that cover the given time <param name="interval"/>
    /// or null if the data in the grid does not fully cover the interval.
    /// </summary>
    public IList<KLine> Retrieve(TimeInterval interval, out TimeInterval gapIndicator) =>
        Retrieve(interval.Begin, interval.End, out gapIndicator);

    private DateTime _zeroTime = DateTime.MinValue;

    /// <summary>
    /// The "history begin time" (see <see cref="SetZeroTimePointThreadSafe"/>).
    /// </summary>
    public DateTime ZeroTime
    {
        get
        {
            _lock.EnterReadLock();
            try { return _zeroTime; }
            finally { _lock.ExitReadLock(); }
        }
    }

    /// <summary>
    /// Updates the "history begin time" with the new value in a thread-safe manner.
    /// </summary>
    public void SetZeroTimePointThreadSafe(DateTime newTime)
    {
        _lock.EnterWriteLock();
        try
        {
            _zeroTime = newTime;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Retrieves the data in the interval whose lover boundary is the maximum
    /// between the given <paramref name="timeBegin"/> and "zero time" (which
    /// can be set by the caller via <see cref="SetZeroTimePointThreadSafe"/>).
    /// Returns the data in requested interval or null if the data can't be retrieved.
    /// In the latter case <paramref name="gapIndicator"/> indicates the part
    /// of the requested interval which is missing in the grid.
    /// </summary>
    public IList<KLine> RetrieveRobustThreadSafe(DateTime timeBegin, DateTime timeEnd, out TimeInterval gapIndicator)
    {
        _lock.EnterReadLock();

        try
        {
            return Retrieve(timeBegin.Max(_zeroTime), timeEnd, out gapIndicator);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    /// <summary>
    /// Returns a collection of "k-lines" that covers the given time interval
    /// or null if the data in the grid do not (fully) cover the interval.
    /// In the latter case <paramref name="gapIndicator"/> indicates the part
    /// of the requested interval which is missing in the grid.
    /// </summary>
    public IList<KLine> Retrieve(DateTime timeBegin, DateTime timeEnd, out TimeInterval gapIndicator)
    {
        gapIndicator = null;
        if (CanRetrieveData(timeBegin, timeEnd, out int blockIdBegin, out int blockIdEnd))
        {
            // All the blocks are there, we need just collect the relevant data.
            var result = new List<KLine>();

            var indexBegin = _blocks[blockIdBegin].FindBeginKLineId(timeBegin);
            var indexEnd = _blocks[blockIdEnd].FindEndKLineId(timeEnd);

            if (blockIdBegin == blockIdEnd)
            {
                var data = Blocks[blockIdBegin].Data;
                result.AddRange(data.Skip(indexBegin).SkipLast(data.Count - indexEnd - 1));
            }
            else
            {
                result.AddRange(Blocks[blockIdBegin].Data.Skip(indexBegin));

                for (var blockId = blockIdBegin + 1; blockId < blockIdEnd; blockId++)
                    result.AddRange(Blocks[blockId].Data);

                result.AddRange(Blocks[blockIdEnd].Data.Take(indexEnd + 1));
            }

            return result;
        }

        gapIndicator = new TimeInterval(blockIdBegin >= 0 ? Blocks[blockIdBegin].End : null,
            blockIdEnd >= 0 ? Blocks[blockIdEnd].Begin : null);

        return null;
    }

    private const int TargetBlockSize = 2000;

    /// <summary>
    /// Returns all the k-lines whose open time belongs to the interval [<paramref name="timeBegin"/>,
    /// <paramref name="timeEnd"/>), in chronological order. Gaps in-between the blocks are filled
    /// with "invalid" k-lines (see <see cref="KLine.Invalid"/>), so the result is contiguous.
    /// Gaps before the first or after the last cached k-line are not filled.
    /// </summary>
    public IList<KLine> RetrieveContiguousThreadSafe(DateTime timeBegin, DateTime timeEnd)
    {
        _lock.EnterReadLock();

        try
        {
            var result = new List<KLine>();

            foreach (var block in _blocks)
            {
                if (block.End <= timeBegin || block.Begin >= timeEnd)
                    continue;

                if (result.Count > 0)
                    result.AddRange(CreateInvalidKLines(result[^1].CloseTime.Add(GapSpan), block.Begin));

                result.AddRange(block.Data.Where(x => x.OpenTime >= timeBegin && x.OpenTime < timeEnd));
            }

            return result;
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    /// <summary>
    /// Time-gap between the close time of a k-line and the open time of the following one.
    /// </summary>
    private static readonly TimeSpan GapSpan = TimeSpan.FromSeconds(BinanceConstants.KLineTimeGapSec);

    /// <summary>
    /// Returns contiguous sequence of "invalid" k-lines (see <see cref="KLine.Invalid"/>) covering
    /// the time interval from <paramref name="begin"/> to <paramref name="end"/>.
    /// </summary>
    private List<KLine> CreateInvalidKLines(DateTime begin, DateTime end)
    {
        var result = new List<KLine>();
        var openTime = begin;

        while (openTime < end)
        {
            var nextOpenTime = _granularity.GetNextOpenTime(openTime);
            result.Add(KLine.Invalid(openTime, nextOpenTime.Subtract(GapSpan)));
            openTime = nextOpenTime;
        }

        return result;
    }

    /// <summary>
    /// Fills all the gaps in-between the blocks with "invalid" k-lines (see <see cref="KLine.Invalid"/>).
    /// A gap that can't be covered with a whole number of k-lines is left as is.
    /// </summary>
    public void FillGapsThreadSafe()
    {
        _lock.EnterWriteLock();

        try
        {
            var gaps = _blocks.Zip(_blocks.Skip(1), (p, n) => (Begin: p.End, End: n.Begin)).
                Where(x => x.Begin < x.End).ToArray();

            foreach (var gap in gaps)
            {
                var kLines = CreateInvalidKLines(gap.Begin, gap.End);

                if (kLines[^1].CloseTime.Add(GapSpan) == gap.End)
                    Append(kLines);
            }
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    private const int MinBlockSizeToSplit = 2 * TargetBlockSize;

    private readonly ReaderWriterLockSlim _lock = new();

    /// <summary>
    /// Thread-safe version of <see cref="Append"/> method.
    /// </summary>
    public void AppendThreadSafe(IReadOnlyList<KLine> collection)
    {
        _lock.EnterWriteLock();

        try
        {
            Append(collection);
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Append the given <param name="collection"/> of "k-lines" to the current "grid".
    /// </summary>
    public void Append(IReadOnlyList<KLine> collection)
    {
        var blockToAppend = new KLineBlock(_granularity, collection);

        if (blockToAppend.IsEmpty())
            return;

        if (IsAlreadyStored(blockToAppend))
            return;

        var beginBlockIndexToCheck = LowerBound(blockToAppend.Begin);
        var endBlockIndexToCheck = LowerBound(blockToAppend.End);

        for (var blockId = Math.Min(endBlockIndexToCheck, Blocks.Count - 1);
             blockId >= beginBlockIndexToCheck; blockId--)
        {
            var block = Blocks[blockId];
            if (blockToAppend.IsAdjacentTo(block) || blockToAppend.Intersects(block))
            {
                blockToAppend.MergePreserve(block);
                _blocks.RemoveAt(blockId);
            }
        }

        if (blockToAppend.Data.Count > MinBlockSizeToSplit)
        {
            var chunks = blockToAppend.Split(TargetBlockSize);

            foreach(var c in chunks)
                _blocks.Insert(beginBlockIndexToCheck++, c);
        } else
            _blocks.Insert(beginBlockIndexToCheck, blockToAppend);

        if (!BlocksAreOrdered())
            throw new InvalidOperationException("Collection of blocks is broken");
    }

    /// <summary>
    /// Returns "true" if one of the blocks of the grid already contains exactly the same k-lines
    /// as the given <paramref name="block"/>, i.e. appending the latter would not change the data.
    /// </summary>
    private bool IsAlreadyStored(KLineBlock block)
    {
        var blockId = FindBeginBlock(block.Begin);

        if (blockId < 0 || !_blocks[blockId].Contains(block))
            return false;

        var data = _blocks[blockId].Data;
        var startId = _blocks[blockId].FindItem(block.Data[0]);

        return startId >= 0 && startId + block.Data.Count <= data.Count &&
               block.Data.Select((x, i) => data[startId + i] == x).All(x => x);
    }

    /// <summary>
    /// Thread-safe version of <see cref="Refine"/> method.
    /// </summary>
    public void RefineThreadSafe(int targetKlineCountInBlock)
    {
        _lock.EnterWriteLock();

        try
        {
            Refine(targetKlineCountInBlock);
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Ensures that the size of blocks in the grid does
    /// not exceed 2*<param name="targetKlineCountInBlock"/>.
    /// </summary>
    public void Refine(int targetKlineCountInBlock)
    {
        var blocksNew = new List<KLineBlock>();

        foreach (var block in Blocks)
            blocksNew.AddRange(block.Split(targetKlineCountInBlock));

        _blocks.Clear();
        _blocks.AddRange(blocksNew);
    }

    /// <summary>
    /// Encodes the time interval of the given <paramref name="block"/>
    /// as a HEX-char string.
    /// </summary>
    private static string EncodeTimeInterval(KLineBlock block) =>
        new [] {block.Begin.ToOADate(), block.End.ToOADate()}.ToHexString();

    /// <summary>
    /// Decodes a time interval from the given <paramref name="hexString"/>.
    /// </summary>
    private static (DateTime Begin, DateTime End) DecodeTimeInterval(string hexString)
    {
        var arr = hexString.HexStringToArray<double>();

        if (arr.Length != 2)
            throw new ArgumentException("Invalid input.");

        return (DateTime.FromOADate(arr[0]), DateTime.FromOADate(arr[1]));
    }

    /// <summary>
    /// Decodes a time interval from the given name of a file; returns "null" if the file does not contain a block.
    /// </summary>
    private static (DateTime Begin, DateTime End)? TryDecodeTimeInterval(string fileName)
    {
        try
        {
            return DecodeTimeInterval(fileName);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Returns "true" if the given ordered <paramref name="blocks"/> cover the given time interval without gaps.
    /// </summary>
    private static bool Cover(IEnumerable<KLineBlock> blocks, DateTime begin, DateTime end)
    {
        var coveredUntil = begin;

        foreach (var block in blocks)
        {
            if (block.End <= coveredUntil)
                continue;

            if (block.Begin > coveredUntil)
                return false;

            coveredUntil = block.End;

            if (coveredUntil >= end)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Returns "true" if the file with the given name is not needed once the given <paramref name="blocks"/> are saved
    /// to its folder: its whole time interval is covered by them or it is what remains of an interrupted saving.
    /// </summary>
    private static bool IsObsolete(string fileName, IEnumerable<KLineBlock> blocks) =>
        fileName.EndsWith(FileSystemUtils.TemporaryExtension, StringComparison.OrdinalIgnoreCase) ||
        TryDecodeTimeInterval(fileName) is { } interval && Cover(blocks, interval.Begin, interval.End);

    /// <summary>
    /// Returns the blocks to be saved to a folder containing the given files: all the blocks of the grid, but without
    /// each k-line that nothing follows in the grid if the files contain it and go on after it.
    /// </summary>
    /// <remarks>
    /// Such a k-line might have been downloaded while it was still being "formed". This is corrected by the next
    /// download, but only as long as nothing follows it: written into the middle of longer saved data, it would
    /// stay wrong forever. The saved version is final, since the data goes on after it.
    /// </remarks>
    private IReadOnlyList<KLineBlock> GetBlocksToSave(IEnumerable<string> existingFiles)
    {
        var savedIntervals = existingFiles.Select(TryDecodeTimeInterval)
            .OfType<(DateTime Begin, DateTime End)>().ToArray();
        var result = new List<KLineBlock>();

        for (var blockId = 0; blockId < _blocks.Count; blockId++)
        {
            var block = _blocks[blockId];
            var isFollowed = blockId + 1 < _blocks.Count && block.IsAdjacentAndPrecedingTo(_blocks[blockId + 1]);

            if (isFollowed || !savedIntervals.Any(x => x.Begin <= block.Data[^1].OpenTime && x.End >= block.End) ||
                !savedIntervals.Any(x => x.Begin <= block.End && x.End > block.End))
                result.Add(block);
            else if (block.KlineCount > 1)
                result.Add(new KLineBlock(_granularity, block.Data.SkipLast(1).ToArray()));
        }

        return result;
    }

    private readonly object _savedBlocksLock = new();

    /// <summary>
    /// Path to the folder <see cref="_savedBlocks"/> refers to.
    /// </summary>
    private string _savedBlocksFolder;

    /// <summary>
    /// Blocks persisted in <see cref="_savedBlocksFolder"/>. Once inserted into the grid a block
    /// never changes (it can only be replaced with another one), so it is enough to compare references.
    /// </summary>
    private HashSet<KLineBlock> _savedBlocks = [];

    /// <summary>
    /// Remembers that the given <paramref name="blocks"/> are persisted in the given folder.
    /// </summary>
    private void MarkAsSaved(string folderPath, IEnumerable<KLineBlock> blocks)
    {
        _savedBlocksFolder = Path.GetFullPath(folderPath);
        _savedBlocks = [.. blocks];
    }

    /// <summary>
    /// Saves the "grid" into the given folder in a thread-safe manner: writes only the blocks that have changed since
    /// the grid was loaded from (or saved to) the same folder and deletes the files whose data has been replaced.
    /// The latter happens after all the new files are written, so no data gets lost if saving is interrupted
    /// (see <see cref="Load"/>). Saved data the grid does not cover (e.g. because a download was incomplete) is kept.
    /// </summary>
    public void SaveThreadSafe(string folderPath, BlockProgressReportingDelegate progressReporter)
    {
        lock (_savedBlocksLock)
        {
            _lock.EnterReadLock();

            try
            {
                var existingFiles = Directory.EnumerateFiles(folderPath).Select(Path.GetFileName).ToHashSet();
                var blocks = GetBlocksToSave(existingFiles);
                var sameFolder = _savedBlocksFolder == Path.GetFullPath(folderPath);
                var totalBlocksSaved = 0L;
                var totalBytesSaved = 0L;

                foreach (var b in blocks)
                {
                    var fileName = EncodeTimeInterval(b);
                    var fileExists = existingFiles.Remove(fileName);

                    if (!fileExists || !sameFolder || !_savedBlocks.Contains(b))
                        DataContractSerializationUtils.SaveToFile(Path.Combine(folderPath, fileName), b);

                    progressReporter?.Invoke(++totalBlocksSaved, totalBytesSaved += b.SizeInBytes);
                }

                foreach (var obsoleteFile in existingFiles.Where(x => IsObsolete(x, blocks)))
                    File.Delete(Path.Combine(folderPath, obsoleteFile));

                MarkAsSaved(folderPath, blocks);
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <summary>
    /// Returns a grid with the data of the given blocks, some of which overlap. This is the case if saving was
    /// interrupted after writing new blocks and before deleting the obsolete ones, or if a block saved
    /// earlier is only partly covered by the later ones. The data of the blocks saved later has priority.
    /// </summary>
    private static BlockGrid MergeOverlappingBlocks(TimeGranularity granularity,
        IEnumerable<(KLineBlock Block, DateTime SaveTime)> blocks, string folderPath)
    {
        var result = new BlockGrid(granularity);

        try
        {
            foreach (var (block, _) in blocks.OrderBy(x => x.SaveTime).ThenBy(x => x.Block.End))
                result.Append(block.Data);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            throw new InvalidOperationException($"Blocks are not chronologically consistent {folderPath}", e);
        }

        if (!result._blocks.All(x => x.IsValid()))
            throw new InvalidOperationException($"Blocks are not chronologically consistent {folderPath}");

        return result;
    }

    /// <summary>
    /// Loads an instance of grid from the data in the given <paramref name="folderPath"/>
    /// which was saved there previously by <see cref="SaveThreadSafe"/>.
    /// </summary>
    public static BlockGrid Load(TimeGranularity granularity, string folderPath,
        BlockProgressReportingDelegate progressReporter)
    {
        var blocks = new List<(KLineBlock Block, DateTime SaveTime)>();
        var totalBytesLoaded = 0L;

        foreach (var f in Directory.EnumerateFiles(folderPath))
        {
            try
            {
                var (begin, end) = DecodeTimeInterval(Path.GetFileName(f));

                var block = DataContractSerializationUtils.LoadFromFile<KLineBlock>(f);

                if (block.Begin != begin || block.End != end || !block.IsValid())
                    throw new InvalidOperationException("Inconsistent data");

                blocks.Add((block, File.GetLastWriteTimeUtc(f)));

                progressReporter?.Invoke(blocks.Count, totalBytesLoaded += block.SizeInBytes);
            } catch { /*ignore*/ }
        }

        var orderedBlocks = blocks.Select(x => x.Block).OrderBy(b => b.Begin.ToOADate()).ToList();

        var chronologicalConsistency = orderedBlocks.
            Zip(orderedBlocks.Skip(1), (p, n) => p.End <= n.Begin).All(x => x);

        if (!chronologicalConsistency)
            return MergeOverlappingBlocks(granularity, blocks, folderPath);

        var result = new BlockGrid(granularity, orderedBlocks);
        result.MarkAsSaved(folderPath, result._blocks);

        return result;
    }
}