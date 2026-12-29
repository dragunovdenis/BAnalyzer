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

using System.Diagnostics;
using BAnalyzerCore;
using BAnalyzerCore.Cache;
using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Utils;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of incremental saving of the cache.
/// </summary>
[TestClass]
public class CachePersistenceTest
{
    private const string Symbol = "BTCUSDT";

    private static readonly TimeGranularity Hourly = FakeKLineExchange.Hourly;

    private static readonly DateTime Listing = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly FakeKLineExchange _exchange = new(Listing, Listing.AddHours(9000).AddMinutes(30));

    private string _root;

    [TestInitialize]
    public void Initialize() => _root = Directory.CreateTempSubdirectory("CachePersistenceTest").FullName;

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_root, recursive: true);

    private string GridFolder => Path.Combine(_root, Symbol, Hourly.Encode());

    private static BlockGrid Grid(Cache cache) => cache.GetAssetViewThreadSafe(Symbol).GetGridThreadSafe(Hourly);

    private static IList<KLine> Data(Cache cache) => Grid(cache).RetrieveContiguousThreadSafe(DateTime.MinValue, DateTime.MaxValue);

    /// <summary>
    /// Returns the given number of k-lines following the given number of skipped ones.
    /// </summary>
    private KLine[] KLines(int skip, int count) =>
        Enumerable.Range(skip, count).Select(x => _exchange.Make(Listing.AddHours(x))).ToArray();

    private Cache CreateCache(int kLineCount, string exchange = null)
    {
        var result = new Cache { Exchange = exchange };
        Grid(result).Append(KLines(0, kLineCount));
        return result;
    }

    private Cache Reload()
    {
        var result = new Cache();
        Assert.IsTrue(result.LoadSymbol(_root, Symbol));
        return result;
    }

    /// <summary>
    /// Makes all the saved files look old and returns their names.
    /// </summary>
    private HashSet<string> AgeFiles()
    {
        var files = Directory.GetFiles(GridFolder);

        foreach (var file in files)
            File.SetLastWriteTimeUtc(file, Listing);

        return files.Select(Path.GetFileName).ToHashSet();
    }

    private string[] GetFilesWrittenSinceAging() => Directory.GetFiles(GridFolder).
        Where(x => File.GetLastWriteTimeUtc(x) != Listing).Select(Path.GetFileName).ToArray();

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void OnlyChangedBlocksAreWritten(bool reload)
    {
        // Arrange
        var cache = CreateCache(9000);
        cache.SaveSymbol(_root, Symbol);

        if (reload)
            cache = Reload();

        var files = AgeFiles();
        Assert.IsGreaterThan(2, files.Count);

        // Act
        Grid(cache).Append(KLines(8999, 2));
        cache.SaveSymbol(_root, Symbol);

        // Assert
        Assert.HasCount(1, GetFilesWrittenSinceAging());
        Assert.HasCount(files.Count, Directory.GetFiles(GridFolder), "The obsolete file must be deleted");
        CollectionAssert.AreEqual(KLines(0, 9001), Data(Reload()).ToArray());
    }

    [TestMethod]
    public void NothingIsWrittenIfTheDataHasNotChanged()
    {
        // Arrange
        var cache = CreateCache(5000);
        cache.SaveSymbol(_root, Symbol);
        AgeFiles();

        // Act: the last k-line is re-downloaded on each update.
        Grid(cache).Append(KLines(4999, 1));
        cache.SaveSymbol(_root, Symbol);

        // Assert
        Assert.IsEmpty(GetFilesWrittenSinceAging());
    }

    [TestMethod]
    public void ChangedKLineIsWritten()
    {
        // Arrange
        var cache = CreateCache(100);
        cache.SaveSymbol(_root, Symbol);
        var changed = KLines(99, 1)[0] with { ClosePrice = 12345 };

        // Act
        Grid(cache).Append([changed]);
        cache.SaveSymbol(_root, Symbol);

        // Assert
        Assert.AreEqual(changed, Data(Reload())[^1]);
    }

    [TestMethod]
    public void FilesDeletedExternallyAreWrittenAgain()
    {
        // Arrange
        var cache = CreateCache(5000);
        cache.SaveSymbol(_root, Symbol);
        Directory.Delete(Path.Combine(_root, Symbol), recursive: true);

        // Act
        cache.SaveSymbol(_root, Symbol);

        // Assert
        CollectionAssert.AreEqual(KLines(0, 5000), Data(Reload()).ToArray());
    }

    [TestMethod]
    public void InterruptedSavingDoesNotLoseData()
    {
        // Arrange: the obsolete files have not been deleted, one of the new files has not been completed.
        var cache = CreateCache(4500);
        var stale = Data(cache)[^1] with { ClosePrice = 1 };
        Grid(cache).Append([stale]);
        cache.SaveSymbol(_root, Symbol);
        AgeFiles();
        var oldFiles = Directory.GetFiles(GridFolder).ToDictionary(x => x, File.ReadAllBytes);

        Grid(cache).Append(KLines(4499, 10));
        cache.SaveSymbol(_root, Symbol);

        foreach (var (path, content) in oldFiles.Where(x => !File.Exists(x.Key)))
        {
            File.WriteAllBytes(path, content);
            File.SetLastWriteTimeUtc(path, Listing);
        }

        File.WriteAllText(Path.Combine(GridFolder, "0123.tmp"), "incomplete");

        // Act
        var reloaded = Reload();

        // Assert
        CollectionAssert.AreEqual(KLines(0, 4509), Data(reloaded).ToArray(), "The later version must have priority");

        // Act: the next saving cleans the folder up.
        reloaded.SaveSymbol(_root, Symbol);

        // Assert
        Assert.HasCount(Grid(reloaded).Blocks.Count, Directory.GetFiles(GridFolder));
        CollectionAssert.AreEqual(KLines(0, 4509), Data(Reload()).ToArray());
    }

    [TestMethod]
    public void ExchangeIsSavedWithTheCache()
    {
        // Arrange
        var folder = Path.Combine(_root, "Full");

        // Act
        CreateCache(10, "ByBit").Save(folder, null);
        CreateCache(10, "Binance").SaveSymbol(_root, Symbol);

        // Assert
        Assert.AreEqual("ByBit", Cache.Load(folder, null).Exchange);
        Assert.AreEqual("Binance", File.ReadAllText(Path.Combine(_root, "exchange.txt")));

        File.Delete(Path.Combine(folder, "exchange.txt"));
        Assert.IsNull(Cache.Load(folder, null).Exchange, "Folders of the previous versions have no such information");
    }

    [TestMethod]
    public void SavingKeepsEverythingElseInTheFolder()
    {
        // Arrange
        string[] others =
        [
            Path.Combine(_root, "letter.txt"),
            Path.Combine(_root, "Photos", "2025", "photo.jpg"),
            Path.Combine(_root, "ETHUSDT", Hourly.Encode(), "a block of another coin"),
            Path.Combine(_root, Symbol, "notes.txt"),
            Path.Combine(GridFolder, "readme.txt"),
        ];

        foreach (var file in others)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "mine");
        }

        // Act
        var cache = CreateCache(5000, "Binance");
        cache.Save(_root, null);
        Grid(cache).Append(KLines(4999, 2));
        cache.Save(_root, null);

        // Assert
        foreach (var file in others)
            Assert.AreEqual("mine", File.ReadAllText(file));

        CollectionAssert.AreEqual(KLines(0, 5001), Data(Reload()).ToArray());
        Assert.HasCount(Grid(cache).Blocks.Count + 1, Directory.GetFiles(GridFolder));
    }

    [TestMethod]
    [DataRow(0, 4000, DisplayName = "The latest candles have not been downloaded")]
    [DataRow(5500, 3500, DisplayName = "The earliest candles have not been downloaded")]
    [DataRow(2500, 3100, DisplayName = "Both")]
    public void SavingIncompleteDataKeepsTheSavedCandles(int skip, int count)
    {
        // Arrange
        CreateCache(9000, "Binance").Save(_root, null);
        AgeFiles();
        var incomplete = new Cache { Exchange = "Binance" };
        var newVersion = KLines(skip, count).Select(x => x with { ClosePrice = 7 }).ToArray();
        Grid(incomplete).Append(newVersion);

        // Act
        incomplete.Save(_root, null);

        // Assert
        var expected = KLines(0, 9000);
        newVersion.CopyTo(expected, skip);

        // The last candle might have been unfinished, unlike the saved one, which is followed by others.
        if (skip + count < expected.Length)
            expected[skip + count - 1] = KLines(skip + count - 1, 1)[0];

        CollectionAssert.AreEqual(expected, Data(Reload()).ToArray());
        CollectionAssert.AreEqual(expected, Data(Cache.Load(_root, null)).ToArray());
    }

    [TestMethod]
    public void SavingKeepsTheSavedCandlesInAGapOfTheCache()
    {
        // Arrange
        CreateCache(9000, "Binance").Save(_root, null);
        AgeFiles();
        var cache = new Cache { Exchange = "Binance" };
        Grid(cache).Append(KLines(0, 3000));
        Grid(cache).Append(KLines(7000, 2000));

        // Act
        cache.Save(_root, null);

        // Assert
        CollectionAssert.AreEqual(KLines(0, 9000), Data(Reload()).ToArray());
    }

    [TestMethod]
    public void NothingIsSavedOrDeletedIfDownloadingHasFailed()
    {
        // Arrange
        CreateCache(3000, "Binance").Save(_root, null);
        var files = Directory.GetFiles(_root, "*", SearchOption.AllDirectories);
        var cache = new Cache { Exchange = "Binance" };
        // These calls create an empty grid and an empty view.
        Assert.IsEmpty(Grid(cache).Blocks);
        cache.GetAssetViewThreadSafe("ETHUSDT");

        // Act
        cache.Save(_root, null);

        // Assert
        Assert.IsTrue(cache.IsEmpty);
        CollectionAssert.AreEquivalent(files, Directory.GetFiles(_root, "*", SearchOption.AllDirectories));
        Assert.IsFalse(Directory.Exists(Path.Combine(_root, "ETHUSDT")));
        CollectionAssert.AreEqual(KLines(0, 3000), Data(Reload()).ToArray());
    }

    [TestMethod]
    public void DataOfDifferentExchangesIsNotMixed()
    {
        // Arrange
        CreateCache(10, "ByBit").Save(_root, null);
        var files = Directory.GetFiles(_root, "*", SearchOption.AllDirectories).ToDictionary(x => x, File.ReadAllText);

        // Act
        var exception = Assert.ThrowsExactly<InvalidOperationException>(
            () => CreateCache(20, "Binance").Save(_root, null));
        Assert.ThrowsExactly<InvalidOperationException>(() => CreateCache(20).Save(_root, null));

        // Assert
        StringAssert.Contains(exception.Message, "ByBit");
        CollectionAssert.AreEquivalent(files, Directory.GetFiles(_root, "*", SearchOption.AllDirectories)
            .ToDictionary(x => x, File.ReadAllText));
    }

    private static Task<bool> DownloadAsync(FakeKLineExchange exchange, Cache cache) =>
        ExchangeClient<ClientBinance>.CacheHistoryAsync(exchange, Symbol, Hourly, Listing, exchange.Now, cache,
            null, CancellationToken.None);

    /// <summary>
    /// Two programs have loaded the same folder and one of them, which is behind, saves last.
    /// </summary>
    /// <param name="count">Number of candles in the beginning (longer histories are split at 4000).</param>
    /// <param name="newCount">Number of candles added by the other program.</param>
    [TestMethod]
    [DataRow(2500, 10)]
    [DataRow(2500, 1)]
    [DataRow(4000, 10)]
    [DataRow(4001, 10)]
    [DataRow(1, 10)]
    public async Task UnfinishedCandleDoesNotGetIntoTheMiddleOfTheHistory(int count, int newCount)
    {
        // Arrange: the last candle is still being formed.
        var exchange = new FakeKLineExchange(Listing, Listing.AddHours(count).AddMinutes(-30));
        var initial = new Cache();
        Assert.IsTrue(await DownloadAsync(exchange, initial));
        initial.SaveSymbol(_root, Symbol);
        var behind = Reload();
        var ahead = Reload();

        exchange.Now = exchange.Now.AddHours(newCount);
        Assert.IsTrue(await DownloadAsync(exchange, ahead));
        ahead.SaveSymbol(_root, Symbol);
        AgeFiles();

        // Act
        behind.SaveSymbol(_root, Symbol);
        behind.SaveSymbol(_root, Symbol);

        // Assert
        CollectionAssert.AreEqual(exchange.Expected(Listing).ToArray(), Data(Reload()).ToArray());

        // Act: the one that is behind catches up.
        exchange.Now = exchange.Now.AddHours(5);
        Assert.IsTrue(await DownloadAsync(exchange, behind));
        behind.SaveSymbol(_root, Symbol);

        // Assert
        CollectionAssert.AreEqual(exchange.Expected(Listing).ToArray(), Data(Reload()).ToArray());
        Assert.HasCount(Grid(behind).Blocks.Count, Directory.GetFiles(GridFolder));
    }

    [TestMethod]
    public void UnfinishedCandleBeforeAGapDoesNotReplaceTheSavedOne()
    {
        // Arrange: the other program has already filled the gap.
        CreateCache(3000).Save(_root, null);
        AgeFiles();
        var behind = new Cache();
        var old = KLines(0, 500);
        old[^1] = old[^1] with { ClosePrice = old[^1].OpenPrice };
        Grid(behind).Append(old);
        Grid(behind).Append(KLines(2000, 1000));

        // Act
        behind.Save(_root, null);

        // Assert
        CollectionAssert.AreEqual(KLines(0, 3000), Data(Reload()).ToArray());
    }

    [TestMethod]
    public void LastCandleIsSavedIfTheSavedDataStartsAfterIt()
    {
        // Arrange
        var saved = new Cache();
        Grid(saved).Append(KLines(10, 10));
        saved.Save(_root, null);

        // Act
        CreateCache(10).Save(_root, null);

        // Assert
        CollectionAssert.AreEqual(KLines(0, 20), Data(Reload()).ToArray());
    }

    [TestMethod]
    public void BlocksWithOtherBoundariesAreReplaced()
    {
        // Arrange
        CreateCache(9000).Save(_root, null);
        var files = AgeFiles();
        var cache = CreateCache(9000);
        Grid(cache).Refine(700);

        // Act
        cache.Save(_root, null);

        // Assert
        var newFiles = Directory.GetFiles(GridFolder).Select(Path.GetFileName).ToArray();
        Assert.IsGreaterThan(files.Count, newFiles.Length);
        Assert.HasCount(Grid(cache).Blocks.Count, newFiles);
        CollectionAssert.AreEqual(KLines(0, 9000), Data(Reload()).ToArray());
    }

    [TestMethod]
    public void EmptyGridsAreNotSaved()
    {
        // Arrange: only one of the granularities has been downloaded.
        var cache = CreateCache(10);
        cache.GetAssetViewThreadSafe(Symbol).GetGridThreadSafe(FakeKLineExchange.Weekly);

        // Act
        cache.Save(_root, null);

        // Assert
        Assert.IsFalse(cache.IsEmpty);
        CollectionAssert.AreEqual(new[] { Path.GetDirectoryName(Directory.GetFiles(GridFolder)[0]) },
            Directory.GetDirectories(Path.Combine(_root, Symbol)));
    }

    [TestMethod]
    public void FoldersThatDoNotBelongToTheCacheDoNotPreventLoading()
    {
        // Arrange
        Directory.CreateDirectory(Path.Combine(_root, "Photos", "2025"));
        var locked = Directory.CreateDirectory(Path.Combine(_root, "Private")).FullName;
        ChangeAccess(locked, $"/deny \"{Environment.UserName}\":(RD)");

        try
        {
            Assert.ThrowsExactly<UnauthorizedAccessException>(() => Directory.GetFiles(locked));
            Assert.IsFalse(Cache.ExistsIn(_root));

            // Act
            CreateCache(10).Save(_root, null);

            // Assert
            Assert.IsTrue(Cache.ExistsIn(_root));
            var loaded = Cache.Load(_root, null);
            CollectionAssert.AreEqual(new[] { Symbol }, loaded.CachedSymbols.ToArray());
            CollectionAssert.AreEqual(KLines(0, 10), Data(loaded).ToArray());
        }
        finally
        {
            ChangeAccess(locked, $"/remove:d \"{Environment.UserName}\"");
        }
    }

    /// <summary>
    /// Changes permissions of the given folder with the tool of Windows.
    /// </summary>
    private static void ChangeAccess(string folder, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("icacls", $"\"{folder}\" {arguments}")
            { CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        process.WaitForExit();
        Assert.AreEqual(0, process.ExitCode);
    }

    [TestMethod]
    public void FolderOfACacheIsRecognized()
    {
        Assert.IsFalse(Cache.ExistsIn(Path.Combine(_root, "missing")));
        Directory.CreateDirectory(Path.Combine(_root, "Photos", "2025"));
        Assert.IsFalse(Cache.ExistsIn(_root));

        CreateCache(10).Save(_root, null);
        Assert.IsTrue(Cache.ExistsIn(_root));
        Assert.IsNull(Cache.LoadExchange(_root));
    }

    [TestMethod]
    public void FailedAtomicWriteLeavesNoTemporaryFileAndCanBeRetried()
    {
        // Arrange
        var path = Path.Combine(_root, "file.bin");
        File.WriteAllText(path, "old");
        File.WriteAllText(path + ".tmp", "remains of a terminated process");

        // Act
        Assert.ThrowsExactly<IOException>(() => FileSystemUtils.WriteAtomically(path, tempPath =>
        {
            Assert.IsFalse(File.Exists(tempPath));
            File.WriteAllText(tempPath, "partial");
            throw new IOException("Disk is full");
        }));

        // Assert
        Assert.IsFalse(File.Exists(path + ".tmp"));
        Assert.AreEqual("old", File.ReadAllText(path));

        FileSystemUtils.WriteAtomically(path, tempPath => File.WriteAllText(tempPath, "new"));
        Assert.AreEqual("new", File.ReadAllText(path));
    }
}
