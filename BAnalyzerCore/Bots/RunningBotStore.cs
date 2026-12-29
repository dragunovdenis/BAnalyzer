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

using BAnalyzerCore.TradeSim;
using BAnalyzerCore.Utils;

namespace BAnalyzerCore.Bots;

/// <summary>
/// The outcome of loading the bots of the Trade Simulator.
/// </summary>
/// <param name="States">The bots that could be loaded, the oldest first.</param>
/// <param name="Problems">What is wrong with the files that could not be, one text per file.</param>
public sealed record RunningBotsLoadResult(IReadOnlyList<RunningBotState> States, IReadOnlyList<string> Problems);

/// <summary>
/// Persistence of the bots of the Trade Simulator.
/// </summary>
public interface IRunningBotStore
{
    /// <summary>
    /// Loads all the bots; never throws.
    /// </summary>
    RunningBotsLoadResult Load();

    /// <summary>
    /// Saves the given bot.
    /// </summary>
    void Save(RunningBotState state);

    /// <summary>
    /// Deletes the bot with the given identifier.
    /// </summary>
    void Delete(string id);
}

/// <summary>
/// Stores each bot in an XML file of its own.
/// </summary>
/// <remarks>
/// A file that can't be read, e.g. one written by a newer version of the program, is reported and left alone:
/// no bot is ever given the name of an existing file, so it is not overwritten.
/// </remarks>
public sealed class RunningBotFileStore : IRunningBotStore
{
    /// <summary>
    /// The extension of the files.
    /// </summary>
    private const string Extension = ".xml";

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
    public RunningBotFileStore(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        Folder = folder;
    }

    /// <summary>
    /// Returns the path to the file of the bot with the given identifier.
    /// </summary>
    public string GetFilePath(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return Path.Combine(Folder, Path.GetFileName(id) + Extension);
    }

    /// <inheritdoc/>
    public RunningBotsLoadResult Load()
    {
        var states = new List<RunningBotState>();
        var problems = new List<string>();
        string[] files;

        try
        {
            files = Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*" + Extension) : [];
        }
        catch (Exception e)
        {
            return new RunningBotsLoadResult([], [$"The folder of the bots could not be read: {e.Message}"]);
        }

        foreach (var file in files)
        {
            string problem;

            try
            {
                var state = DataContractSerializationUtils.LoadFromFile<RunningBotState>(file);

                if (state?.Account != null)
                    TradeSimState.Upgrade(state.Account, UtcNow());

                problem = RunningBotState.Validate(state);

                // The name of the file is what the bot is saved to and deleted by.
                if (problem == null && !string.Equals(Path.GetFileNameWithoutExtension(file), state.Id,
                        StringComparison.OrdinalIgnoreCase))
                    problem = "The file has been renamed or copied.";

                if (problem == null)
                    states.Add(state);
            }
            catch (Exception e)
            {
                problem = e.Message;
            }

            if (problem != null)
                problems.Add($"The bot in \"{Path.GetFullPath(file)}\" could not be loaded " +
                             $"and is left alone: {problem}");
        }

        return new RunningBotsLoadResult(states.OrderBy(x => x.CreatedUtc).ToArray(), problems);
    }

    /// <inheritdoc/>
    public void Save(RunningBotState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var xml = DataContractSerializationUtils.Serialize(state);
        FileSystemUtils.WriteAtomically(GetFilePath(state.Id), tempPath => File.WriteAllText(tempPath, xml));
    }

    /// <inheritdoc/>
    public void Delete(string id) => File.Delete(GetFilePath(id));
}
