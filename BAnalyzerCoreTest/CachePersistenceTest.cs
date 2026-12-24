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

using BAnalyzerCore.Cache;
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
