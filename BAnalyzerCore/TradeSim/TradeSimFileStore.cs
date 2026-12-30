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

using BAnalyzerCore.Utils;

namespace BAnalyzerCore.TradeSim;

/// <summary>
/// The outcome of loading the simulator state.
/// </summary>
/// <param name="State">The loaded (or a fresh) state; never "null".</param>
/// <param name="Warning">Explanation of why a fresh state had to be used instead of the stored one or "null".</param>
public sealed record TradeSimLoadResult(TradeSimState State, string Warning);

/// <summary>
/// Persistence of the trade simulator state.
/// </summary>
public interface ITradeSimStore
{
    /// <summary>
    /// Loads the state; never throws.
    /// </summary>
    TradeSimLoadResult Load();

    /// <summary>
    /// Saves the given state.
    /// </summary>
    void Save(TradeSimState state);
}

/// <summary>
/// Stores the simulator state in an XML file.
/// </summary>
public sealed class TradeSimFileStore : ITradeSimStore
{
    /// <summary>
    /// Path to the file.
    /// </summary>
    public string FilePath { get; }

    /// <summary>
    /// The clock; the tests replace it.
    /// </summary>
    internal Func<DateTime> UtcNow { get; init; } = () => DateTime.UtcNow;

    /// <summary>
    /// Constructor.
    /// </summary>
    public TradeSimFileStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = filePath;
    }

    /// <inheritdoc/>
    public TradeSimLoadResult Load()
    {
        if (!File.Exists(FilePath))
            return new TradeSimLoadResult(new TradeSimState(), null);

        string problem;

        try
        {
            var state = DataContractSerializationUtils.LoadFromFile<TradeSimState>(FilePath);
            var storedVersion = state?.Version ?? 0;
            var upgraded = TradeSimState.Upgrade(state, UtcNow());
            problem = TradeSimulator.Validate(state);

            if (problem == null)
            {
                // The upgrade fixes the moment the measurement of the performance starts at,
                // so it is stored at once: otherwise that moment would move with every start
                // of the application until the first change of the simulation.
                if (upgraded)
                {
                    TryKeepCopyOfOldFile(storedVersion);
                    TrySave(state);
                }

                return new TradeSimLoadResult(state, null);
            }
        }
        catch (Exception e)
        {
            problem = e.Message;
        }

        var warning = $"The Trade Simulator data in \"{Path.GetFullPath(FilePath)}\" could not be loaded: {problem}" +
                      Environment.NewLine + "A new simulation has been started. " +
                      FileSystemUtils.SetUnreadableFileAside(FilePath);

        return new TradeSimLoadResult(new TradeSimState(), warning);
    }

    /// <inheritdoc/>
    public void Save(TradeSimState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        DataContractSerializationUtils.SaveToFile(FilePath, state);
    }

    /// <summary>
    /// Returns the path the file of the given older format version is copied to before it is upgraded.
    /// </summary>
    public string GetOldVersionCopyPath(int version) => Path.Combine(
        Path.GetDirectoryName(Path.GetFullPath(FilePath)) ?? string.Empty,
        $"{Path.GetFileNameWithoutExtension(FilePath)}.v{version}{Path.GetExtension(FilePath)}");

    /// <summary>
    /// Copies the file, which is about to be replaced by its upgraded version, aside: an older version
    /// of the application can't read the upgraded one. An existing copy is kept; a failure is ignored.
    /// </summary>
    /// <param name="version">The format version of the file.</param>
    private void TryKeepCopyOfOldFile(int version)
    {
        try
        {
            var copy = GetOldVersionCopyPath(version);

            if (!File.Exists(copy))
                File.Copy(FilePath, copy);
        }
        catch (Exception)
        {
            // The copy is a convenience, the upgrade does not depend on it.
        }
    }

    /// <summary>
    /// Saves the given state; a failure is ignored (the next change of the simulation saves it again).
    /// </summary>
    private void TrySave(TradeSimState state)
    {
        try
        {
            Save(state);
        }
        catch (Exception)
        {
            // Nothing is lost: the file of the old version is still there.
        }
    }
}
