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

using System.Runtime.Serialization;
using System.Xml;
using BAnalyzerCore.Utils;

namespace BAnalyzerCore.Prediction.Search;

/// <summary>
/// Stores hyper-parameter searches, one file per search.
/// </summary>
public sealed class SearchStore
{
    /// <summary>Extension of the files.</summary>
    public const string Extension = ".rnnsearch";

    /// <summary>Number of attempts to replace a file that is in use.</summary>
    private const int SaveAttempts = 20;

    /// <summary>Pause between the attempts.</summary>
    private static readonly TimeSpan SavePause = TimeSpan.FromMilliseconds(250);

    private static readonly DataContractSerializer Serializer = new(typeof(SearchState));

    /// <summary>
    /// Folder of the files.
    /// </summary>
    public string Folder { get; }

    /// <summary>
    /// Constructor.
    /// </summary>
    public SearchStore(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        Folder = folder;
    }

    /// <summary>
    /// Returns path to the file of the given search.
    /// </summary>
    public string GetPath(SearchState state) =>
        Path.Combine(Folder, $"{state.CreatedUtc:yyyyMMdd-HHmmss}_{state.Id:N}{Extension}");

    /// <summary>
    /// Saves the given search (replaces its previous version). If the file is in use (e.g. by a virus scanner), waits
    /// for several seconds: a search of many hours must not end because of that.
    /// </summary>
    public void Save(SearchState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                FileSystemUtils.WriteAtomically(GetPath(state), path =>
                {
                    using var writer = XmlWriter.Create(path, new XmlWriterSettings { Indent = true });
                    Serializer.WriteObject(writer, state);
                });
                return;
            }
            catch (Exception e) when (attempt < SaveAttempts && e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(SavePause);
            }
        }
    }

    /// <summary>
    /// Loads a search. Throws <see cref="InvalidDataException"/> if the file is not valid.
    /// </summary>
    public static SearchState Load(string filePath)
    {
        try
        {
            // The search may be running in another process.
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var state = (SearchState)Serializer.ReadObject(stream);

            if (!IsConsistent(state))
                throw new InvalidDataException($"\"{filePath}\" is incomplete");

            return state;
        }
        catch (Exception e) when (e is SerializationException or XmlException or ArgumentException)
        {
            throw new InvalidDataException($"\"{filePath}\" is not a valid search file: {e.Message}", e);
        }
    }

    /// <summary>
    /// Returns "true" if nothing that the search and its presentation rely on is missing. Throws
    /// <see cref="ArgumentException"/> if some values are not valid.
    /// </summary>
    private static bool IsConsistent(SearchState state)
    {
        if (state is not { Options: not null, Space: not null, Trials: not null, Target: { Exchange: not null, Symbol: not null, GranularityCode: not null },
                Candidates.Length: > 0 } || !state.Target.Granularity.IsValid ||
            state.InitialCandidateCount < 1 || state.InitialCandidateCount > state.Candidates.Length ||
            state.Candidates.Any(x => x?.Training?.HiddenLayers == null) ||
            state.Trials.Any(x => x == null || x.Candidate < 0 || x.Candidate >= state.Candidates.Length))
            return false;

        state.Options.Validate();
        state.Space.Validate();

        foreach (var candidate in state.Candidates)
            candidate.Validate();

        return state.Final is not { } final || final.Winner >= 0 && final.Winner < state.Candidates.Length &&
            final.WinnerResults is { Length: > 0 } && final.BaselineResults is { Length: > 0 };
    }

    /// <summary>
    /// Returns how many of the other stored searches have already looked at (a part of) the given holdout period of the same
    /// coin and granularity: each look makes the next verdict weaker.
    /// </summary>
    public int CountHoldoutUses(SearchState state, DateTime holdoutBegin, DateTime holdoutEnd) =>
        List().Count(x => x.Id != state.Id && x.Final != null && x.Target.IsSameSeries(state.Target) &&
                          x.Final.HoldoutBegin <= holdoutEnd && x.Final.HoldoutEnd >= holdoutBegin);

    /// <summary>
    /// Returns all the readable searches (newest first); unreadable files are skipped.
    /// </summary>
    public IReadOnlyList<SearchState> List()
    {
        if (!Directory.Exists(Folder))
            return [];

        var result = new List<SearchState>();

        foreach (var path in Directory.EnumerateFiles(Folder, "*" + Extension))
        {
            try
            {
                result.Add(Load(path));
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // Skip unreadable files.
            }
        }

        return result.OrderByDescending(x => x.CreatedUtc).ToArray();
    }
}
