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
using System.Security.Cryptography;
using System.Text;
using BAnalyzerCore.Utils;

namespace BAnalyzerCore.Ollama;

/// <summary>
/// How an outlook has turned out.
/// </summary>
public enum VerdictResult
{
    /// <summary>
    /// Its horizon has not passed yet, or the prices could not be fetched so far.
    /// </summary>
    Pending,

    /// <summary>
    /// The price did what the outlook said.
    /// </summary>
    Right,

    /// <summary>
    /// The price did not do what the outlook said.
    /// </summary>
    Wrong,

    /// <summary>
    /// The prices are known, but whether "sideways" was right can't be said: there is too little history to
    /// tell what the coin usually does in such a time.
    /// </summary>
    Unjudged,

    /// <summary>
    /// It can't be scored at all, for the reason the record gives.
    /// </summary>
    Unscorable,
}

/// <summary>
/// An outlook a model has stated, with what is needed to score it and, later, what the price did.
/// </summary>
[DataContract(Namespace = VerdictJournal.XmlNamespace)]
public sealed record VerdictRecord
{
    /// <summary>
    /// The share of the usual move of a coin below which the price has gone "sideways".
    /// </summary>
    public const double SidewaysShare = 0.5;

    /// <summary>
    /// Identifier of the record.
    /// </summary>
    [DataMember(Order = 0)]
    public Guid Id { get; init; }

    /// <summary>
    /// The model that stated the outlook.
    /// </summary>
    [DataMember(Order = 1)]
    public string Model { get; init; }

    /// <summary>
    /// When the outlook was stated (UTC).
    /// </summary>
    [DataMember(Order = 2)]
    public DateTime MadeUtc { get; init; }

    /// <summary>
    /// The beginning of the question the outlook was the answer to.
    /// </summary>
    [DataMember(Order = 3)]
    public string Question { get; init; }

    /// <summary>
    /// The trading pair the outlook is for.
    /// </summary>
    [DataMember(Order = 4)]
    public string Symbol { get; init; }

    /// <summary>
    /// Where the price was expected to go.
    /// </summary>
    [DataMember(Order = 5)]
    public VerdictDirection Direction { get; init; }

    /// <summary>
    /// How sure the model was, from -1 to +1 (see <see cref="Verdict.Confidence"/>).
    /// </summary>
    [DataMember(Order = 6)]
    public double Confidence { get; init; }

    /// <summary>
    /// The length of time the outlook was for.
    /// </summary>
    [DataMember(Order = 7)]
    public TimeSpan Horizon { get; init; }

    /// <summary>
    /// The horizon in words, e.g. "7 days".
    /// </summary>
    [DataMember(Order = 8)]
    public string HorizonText { get; init; }

    /// <summary>
    /// The price when the outlook was stated; "null" until it is known.
    /// </summary>
    [DataMember(Order = 9)]
    public double? Price { get; init; }

    /// <summary>
    /// The price at the end of the horizon; "null" until it is known.
    /// </summary>
    [DataMember(Order = 10)]
    public double? PriceAtEnd { get; init; }

    /// <summary>
    /// How far the price of the coin usually moves in a time as long as the horizon (the median size of
    /// its changes before the outlook was stated, a fraction). It is looked up for a "sideways", which is
    /// judged by it; "null" otherwise, and if there was too little history to say.
    /// </summary>
    [DataMember(Order = 11)]
    public double? UsualMove { get; init; }

    /// <summary>
    /// Why the outlook can't be scored, or "null" if it can.
    /// </summary>
    [DataMember(Order = 12)]
    public string Problem { get; init; }

    /// <summary>
    /// The day (local time) of the regular run that asked for the outlook (see <see cref="OutlookRunner"/>),
    /// which can have begun the day before the outlook was stated; "null" if the user has asked for it.
    /// </summary>
    [DataMember(Order = 13)]
    public DateTime? RegularDay { get; init; }

    /// <summary>
    /// "True" if the regular run has asked for the outlook, which asks every model the same.
    /// </summary>
    public bool IsRegular => RegularDay != null;

    /// <summary>
    /// The end of the horizon (UTC).
    /// </summary>
    public DateTime DueUtc => MadeUtc + Horizon;

    /// <summary>
    /// "True" if the horizon has passed at the given moment (UTC) and the outlook is not scored yet.
    /// </summary>
    public bool IsDue(DateTime utcNow) => DueUtc <= utcNow && Result == VerdictResult.Pending;

    /// <summary>
    /// The change of the price over the horizon (a fraction), or "null" until both prices are known.
    /// </summary>
    public double? Return => Price is > 0 && PriceAtEnd is { } end ? end / Price.Value - 1 : null;

    /// <summary>
    /// The outlook as the model stated it.
    /// </summary>
    public Verdict Verdict => new(Symbol, Direction, Confidence, Horizon, HorizonText);

    /// <summary>
    /// How the outlook has turned out. "Up" is right if the price is higher at the end of the horizon than
    /// it was, "down" if it is lower, and "sideways" if it has moved by less than
    /// <see cref="SidewaysShare"/> of what the coin usually moves in such a time, or not at all.
    /// </summary>
    public VerdictResult Result
    {
        get
        {
            if (Problem != null)
                return VerdictResult.Unscorable;

            if (Return is not { } change)
                return VerdictResult.Pending;

            return Direction switch
            {
                VerdictDirection.Up => change > 0 ? VerdictResult.Right : VerdictResult.Wrong,
                VerdictDirection.Down => change < 0 ? VerdictResult.Right : VerdictResult.Wrong,
                // A price that has not moved has gone sideways by any measure, also by that of a coin
                // that never moves and by one that is not known.
                _ => change == 0 ? VerdictResult.Right
                    : UsualMove is not { } usual ? VerdictResult.Unjudged
                    : Math.Abs(change) < SidewaysShare * usual ? VerdictResult.Right : VerdictResult.Wrong,
            };
        }
    }
}

/// <summary>
/// A line of an answer that was meant to be a verdict and could not be used.
/// </summary>
/// <param name="Model">The model that wrote the line.</param>
/// <param name="MadeUtc">When it was written (UTC).</param>
/// <param name="Line">The line.</param>
/// <param name="Problem">Why it could not be used.</param>
[DataContract(Namespace = VerdictJournal.XmlNamespace)]
public sealed record RefusedVerdict(
    [property: DataMember(Order = 0)] string Model,
    [property: DataMember(Order = 1)] DateTime MadeUtc,
    [property: DataMember(Order = 2)] string Line,
    [property: DataMember(Order = 3)] string Problem)
{
    /// <summary>
    /// The day of the regular run whose question the line answers (see <see cref="VerdictRecord.RegularDay"/>),
    /// or "null".
    /// </summary>
    [DataMember(Order = 4)]
    public DateTime? RegularDay { get; init; }

    /// <summary>
    /// "True" if the line answers a question of the regular run.
    /// </summary>
    public bool IsRegular => RegularDay != null;
}

/// <summary>
/// The journal of the outlooks the models have stated: every verdict is recorded when it is made and
/// scored when its horizon has passed (see <see cref="VerdictScorer"/>), so that it can be seen what the
/// outlooks of a model are worth.
/// </summary>
/// <remarks>
/// The journal is kept in one file. All its members can be called from any thread. The application can have been
/// started twice from the same folder; what the other instance has written is taken over before the file is
/// replaced, so neither of them loses what the other one has recorded.
/// </remarks>
public sealed class VerdictJournal
{
    /// <summary>
    /// The XML namespace of the stored journal.
    /// </summary>
    public const string XmlNamespace = "BAnalyzer.Verdicts";

    /// <summary>
    /// The version of the format of the file.
    /// </summary>
    private const int FormatVersion = 1;

    /// <summary>
    /// The number of characters of a question that are kept.
    /// </summary>
    public const int MaxQuestionLength = 300;

    /// <summary>
    /// What the file holds.
    /// </summary>
    [DataContract(Namespace = XmlNamespace, Name = "VerdictJournal")]
    private sealed class Data
    {
        [DataMember(Order = 0)] public int Version { get; set; }
        [DataMember(Order = 1)] public List<VerdictRecord> Records { get; set; }
        [DataMember(Order = 2)] public List<RefusedVerdict> Refused { get; set; }
    }

    private readonly object _lock = new();

    /// <summary>
    /// Held while the file is written: two writers would use the same temporary file.
    /// </summary>
    private readonly object _saveLock = new();

    /// <summary>
    /// How long it is waited for another instance of the application that writes the file.
    /// </summary>
    private static readonly TimeSpan WriterTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// What the file looked like when it was last read or written here; "null" if there was none.
    /// </summary>
    private (DateTime WrittenUtc, long Length)? _stamp;

    /// <summary>
    /// Counts the changes of the journal, and the changes it had when it was last saved.
    /// </summary>
    private int _version, _savedVersion;

    private readonly List<VerdictRecord> _records;
    private readonly List<RefusedVerdict> _refused;

    /// <summary>
    /// Path to the file of the journal.
    /// </summary>
    public string FilePath { get; }

    /// <summary>
    /// Lets one round of scoring at a time work on the journal (see <see cref="VerdictScorer"/>).
    /// </summary>
    internal SemaphoreSlim ScoringGate { get; } = new(1, 1);

    /// <summary>
    /// Constructor.
    /// </summary>
    private VerdictJournal(string filePath, IEnumerable<VerdictRecord> records, IEnumerable<RefusedVerdict> refused)
    {
        FilePath = filePath;
        _records = records.ToList();
        _refused = refused.ToList();
    }

    /// <summary>
    /// Loads the journal from the given file; never throws. A file that does not exist gives an empty
    /// journal. One that can't be read is set aside and gives an empty journal and a warning.
    /// </summary>
    /// <param name="filePath">Path to the file.</param>
    /// <param name="warning">Gets what has happened to a file that could not be read, or "null".</param>
    public static VerdictJournal Load(string filePath, out string warning)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        warning = null;

        if (!File.Exists(filePath))
            return new VerdictJournal(filePath, [], []);

        string problem;

        try
        {
            return InTurn(filePath, _ =>
            {
                // Taken first: if the file is replaced while it is read, it is read again before it is written.
                var stamp = GetStamp(filePath);
                var data = Read(filePath);
                return new VerdictJournal(filePath, data.Records, data.Refused) { _stamp = stamp };
            });
        }
        catch (Exception e)
        {
            problem = e.Message;
        }

        warning = $"The journal of verdicts in \"{Path.GetFullPath(filePath)}\" could not be loaded: {problem}" +
                  Environment.NewLine + "A new journal has been started. " +
                  FileSystemUtils.SetUnreadableFileAside(filePath);

        return new VerdictJournal(filePath, [], []);
    }

    /// <summary>
    /// Reads the given file; throws if it can't be read or is not a journal. What can't be used is left out.
    /// </summary>
    private static Data Read(string filePath)
    {
        var data = DataContractSerializationUtils.LoadFromFile<Data>(filePath);

        if (data is not { Version: >= 1 })
            throw new InvalidDataException("it is not a journal of verdicts");

        data.Records = (data.Records ?? []).Where(x => x is { Symbol.Length: > 0, Model: not null }).ToList();
        data.Refused = (data.Refused ?? []).Where(x => x != null).ToList();
        return data;
    }

    /// <summary>
    /// Returns what tells whether the given file has been written since, or "null" if it does not exist.
    /// </summary>
    private static (DateTime WrittenUtc, long Length)? GetStamp(string filePath)
    {
        var file = new FileInfo(filePath);
        return file.Exists ? (file.LastWriteTimeUtc, file.Length) : null;
    }

    /// <summary>
    /// "True" if the journal has been changed since it was loaded or saved.
    /// </summary>
    public bool HasUnsavedChanges
    {
        get
        {
            lock (_lock)
                return _version != _savedVersion;
        }
    }

    /// <summary>
    /// The recorded outlooks, the oldest first.
    /// </summary>
    public IReadOnlyList<VerdictRecord> Records
    {
        get
        {
            lock (_lock)
                return _records.OrderBy(x => x.MadeUtc).ToArray();
        }
    }

    /// <summary>
    /// The lines that were meant to be verdicts and could not be used, the oldest first.
    /// </summary>
    public IReadOnlyList<RefusedVerdict> Refused
    {
        get
        {
            lock (_lock)
                return _refused.OrderBy(x => x.MadeUtc).ToArray();
        }
    }

    /// <summary>
    /// Records what the given reading of an answer says of an outlook: its verdicts, each with the price
    /// of its coin if it is among the given ones, and the lines that could not be used. Returns the new
    /// records of the verdicts. The journal is not saved.
    /// </summary>
    /// <param name="model">The model that gave the answer.</param>
    /// <param name="madeUtc">When the answer was given (UTC).</param>
    /// <param name="question">The question the answer was given to.</param>
    /// <param name="reading">The verdict lines of the answer.</param>
    /// <param name="prices">The prices of coins at that moment, by trading pair; can be "null".</param>
    /// <param name="regularDay">The day of the regular run that has asked the question, or "null".</param>
    public IReadOnlyList<VerdictRecord> Add(string model, DateTime madeUtc, string question, VerdictReading reading,
        IReadOnlyDictionary<string, double> prices, DateTime? regularDay = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentNullException.ThrowIfNull(reading);

        var text = question?.Trim() ?? string.Empty;
        var kept = text.Length > MaxQuestionLength ? text[..MaxQuestionLength] + "…" : text;

        var records = reading.Verdicts.Select(x => new VerdictRecord
        {
            Id = Guid.NewGuid(), Model = model, MadeUtc = madeUtc, Question = kept, Symbol = x.Symbol,
            Direction = x.Direction, Confidence = x.Confidence, Horizon = x.Horizon, HorizonText = x.HorizonText,
            Price = prices != null && prices.TryGetValue(x.Symbol, out var price) && price > 0 ? price : null,
            RegularDay = regularDay,
        }).ToArray();

        var refused = reading.Lines.Where(x => x.Verdict == null)
            .Select(x => new RefusedVerdict(model, madeUtc, x.Text, x.Problem) { RegularDay = regularDay }).ToArray();

        lock (_lock)
        {
            _records.AddRange(records);
            _refused.AddRange(refused);
            _version++;
        }

        return records;
    }

    /// <summary>
    /// Replaces the record that has the identifier of the given one by the given one. Returns "false" if
    /// there is no such record, or if it has a result and the given one has none. The journal is not saved.
    /// </summary>
    public bool Update(VerdictRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        lock (_lock)
        {
            var index = _records.FindIndex(x => x.Id == record.Id);

            if (index < 0 || IsBetter(_records[index], record))
                return false;

            _records[index] = record;
            _version++;
            return true;
        }
    }

    /// <summary>
    /// "True" if the first one of two versions of a record has a result and the second one does not.
    /// </summary>
    private static bool IsBetter(VerdictRecord first, VerdictRecord second) =>
        first.Result != VerdictResult.Pending && second.Result == VerdictResult.Pending;

    /// <summary>
    /// Saves the journal to its file, which is replaced in one step; throws if that fails. What another instance
    /// of the application has written to the file in the meantime is taken over first.
    /// </summary>
    public void Save() => Access(() =>
    {
        TakeOver();
        Write();
    });

    /// <summary>
    /// Takes over what another instance of the application has written to the file since it was last read or
    /// written here; throws if the file can't be accessed. The journal is not saved.
    /// </summary>
    public void Refresh() => Access(TakeOver);

    /// <summary>
    /// Does the given while nobody else reads or writes the file; throws if its turn does not come.
    /// </summary>
    private void Access(Action action)
    {
        lock (_saveLock)
            InTurn(FilePath, isOurTurn =>
            {
                if (!isOurTurn)
                    throw new IOException($"\"{FilePath}\" is being used by another instance of the application.");

                action();
                return true;
            });
    }

    /// <summary>
    /// Waits until no other instance of the application uses the given file, does the given, and lets the others go
    /// on. The given action gets "false" if another one was still at it after <see cref="WriterTimeout"/>.
    /// </summary>
    private static T InTurn<T>(string filePath, Func<bool, T> action)
    {
        // The name is the same in all instances that use the file.
        using var turn = new Mutex(false, "BAnalyzer.Verdicts." + Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(Path.GetFullPath(filePath).ToUpperInvariant()))));
        bool isOurTurn;

        try
        {
            isOurTurn = turn.WaitOne(WriterTimeout);
        }
        catch (AbandonedMutexException)
        {
            // The other instance has ended while it was writing; the file is replaced in one step, so it is whole.
            isOurTurn = true;
        }

        try
        {
            return action(isOurTurn);
        }
        finally
        {
            if (isOurTurn)
                turn.ReleaseMutex();
        }
    }

    /// <summary>
    /// Adds what the file holds and the journal does not, if the file has been written by someone else. An
    /// outlook that is scored in one of them only is scored afterwards. Throws if the file can't be accessed; one
    /// that makes no sense is set aside.
    /// </summary>
    private void TakeOver()
    {
        var stamp = GetStamp(FilePath);

        if (stamp == null || stamp == _stamp)
            return;

        Data data;

        try
        {
            data = Read(FilePath);
        }
        catch (Exception e) when (e is not (IOException or UnauthorizedAccessException))
        {
            FileSystemUtils.SetUnreadableFileAside(FilePath);
            return;
        }

        _stamp = stamp;

        lock (_lock)
        {
            var indices = new Dictionary<Guid, int>();

            for (var i = 0; i < _records.Count; i++)
                indices.TryAdd(_records[i].Id, i);

            foreach (var record in data.Records)
                if (!indices.TryGetValue(record.Id, out var index))
                    _records.Add(record);
                else if (IsBetter(record, _records[index]))
                    _records[index] = record;

            var refused = _refused.ToHashSet();
            _refused.AddRange(data.Refused.Where(x => !refused.Contains(x)));

            // What has been taken over is in the file already, so it is no change that has to be saved.
            if (_version++ == _savedVersion)
                _savedVersion = _version;
        }
    }

    /// <summary>
    /// Replaces the file by what the journal holds.
    /// </summary>
    private void Write()
    {
        Data data;
        int version;

        // The records are never changed, only replaced, so copies of the lists are all that is taken
        // under the lock of the lists. It is taken inside the other one, so that what is written last
        // is the latest state.
        lock (_lock)
        {
            data = new Data { Version = FormatVersion, Records = [.. _records], Refused = [.. _refused] };
            version = _version;
        }

        DataContractSerializationUtils.SaveToFile(FilePath, data);
        _stamp = GetStamp(FilePath);

        lock (_lock)
            _savedVersion = version;
    }
}
