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

using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;

namespace BAnalyzerCore.Ollama;

/// <summary>
/// What a round of scoring has done.
/// </summary>
/// <param name="Scored">The number of outlooks that were scored.</param>
/// <param name="Unscorable">The number of outlooks that turned out not to be scorable at all.</param>
/// <param name="Waiting">The number of outlooks whose horizon has passed and whose prices could not be
/// fetched, or were not asked for because the exchange could not be reached; they are tried again next
/// time.</param>
/// <param name="Problem">Why prices could not be fetched or the journal could not be saved, or "null".</param>
public sealed record VerdictScoringOutcome(int Scored, int Unscorable, int Waiting, string Problem);

/// <summary>
/// Records the outlooks of a model with the prices of the moment, and scores the recorded outlooks whose
/// horizon has passed against what the price has done.
/// </summary>
/// <remarks>
/// <para>
/// The price an outlook starts from is the price of the exchange when it is recorded. The price at the end
/// of its horizon is the closing price of the last candle of the smallest size that had closed by then. If
/// the coin was not traded in the hour before, its last price since the outlook was stated is taken
/// instead: that of a coin whose trading was halted, or has ended. It is looked for among the hourly
/// candles of all that time, and at last among the minutes of the hour the outlook was stated in. A price
/// from before the outlook is never its end price. An outlook whose price could not be fetched when it
/// was stated gets the last price of the hours before it.
/// </para>
/// <para>
/// What could not be fetched is told apart from what is not there. An outlook waits and is tried again
/// only as long as something could not be fetched; one whose prices do not exist can't be scored, and
/// is not tried again.
/// </para>
/// <para>
/// "Sideways" needs a measure of what is little for a coin: two percent are much for Bitcoin within an hour
/// and little for a small coin within a month. The measure is the coin's own usual move, which is the median
/// size of its changes over times as long as the horizon, in the history before the outlook was stated.
/// </para>
/// </remarks>
public static class VerdictScorer
{
    /// <summary>
    /// How old a price from the cache of the exchange client can be when an outlook is recorded, in
    /// milliseconds.
    /// </summary>
    private const int PriceStalenessMs = 10_000;

    /// <summary>
    /// The number of candles before a moment among which its price is looked for, first of the smallest
    /// size, then of hours: trading can have been halted, or have ended.
    /// </summary>
    internal const int PriceCandles = 60;

    /// <summary>
    /// The number of hourly candles that are asked for at once when the end price of an outlook is looked
    /// for further back. It is what the exchange gives in one request, with a margin: of a longer time the
    /// exchange client fetches the latest part first, and if the coin was not traded in that part, it
    /// reports that there is nothing, which would be taken for the whole time.
    /// </summary>
    internal const int HourlyCandlesPerPart = 900;

    /// <summary>
    /// The number of outlooks in a row whose prices could not be fetched after which the scoring stops:
    /// the exchange can't be reached, and the other outlooks would only wait for it as well.
    /// </summary>
    internal const int MaxFailuresInARow = 3;

    /// <summary>
    /// The most candles a horizon is made of when the usual move is measured; a longer horizon is measured
    /// with larger candles, so that the candles that are fetched cover many horizons.
    /// </summary>
    private const int MaxCandlesPerHorizon = 32;

    /// <summary>
    /// The number of horizons of history the usual move is taken from, and the most candles that are
    /// fetched for it.
    /// </summary>
    private const int UsualMoveHorizons = 30, MaxUsualMoveCandles = 1000;

    /// <summary>
    /// The fewest changes a usual move is taken from.
    /// </summary>
    public const int MinUsualMoveSamples = 20;

    /// <summary>
    /// Records what the given reading of an answer says of an outlook, with the current prices of the
    /// coins as far as they can be fetched, and saves the journal. Returns the new records of the verdicts.
    /// Throws if the journal can't be saved.
    /// </summary>
    /// <param name="journal">The journal.</param>
    /// <param name="client">The exchange the prices are fetched from.</param>
    /// <param name="model">The model that gave the answer.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    /// <param name="question">The question the answer was given to.</param>
    /// <param name="reading">The verdict lines of the answer.</param>
    /// <param name="regularDay">The day of the regular run that has asked the question, or "null".</param>
    public static async Task<IReadOnlyList<VerdictRecord>> RecordAsync(VerdictJournal journal, IClientCached client,
        string model, DateTime utcNow, string question, VerdictReading reading, DateTime? regularDay = null)
    {
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(reading);

        if (reading.Lines.Count == 0)
            return [];

        var prices = new Dictionary<string, double>();

        foreach (var symbol in reading.Verdicts.Select(x => x.Symbol).Distinct())
            try
            {
                if (await client.GetPriceAsync(symbol, PriceStalenessMs).ConfigureAwait(false) is { Price: > 0 } data)
                    prices[symbol] = data.Price;
            }
            catch (Exception)
            {
                // The price is taken from the candles when the outlook is scored.
            }

        var records = journal.Add(model, utcNow, question, reading, prices, regularDay);
        journal.Save();
        return records;
    }

    /// <summary>
    /// Scores the outlooks of the given journal whose horizon has passed and saves the journal if anything
    /// has changed. Never throws, except for a cancellation. If the journal is being scored already, this
    /// waits until that is done and scores what is left.
    /// </summary>
    /// <param name="journal">The journal.</param>
    /// <param name="client">The exchange the prices are fetched from.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    /// <param name="progress">Is told what is going on, or "null".</param>
    /// <param name="cancellationToken">Cancels the scoring; what was scored by then is kept.</param>
    public static async Task<VerdictScoringOutcome> ScoreAsync(VerdictJournal journal, IClientCached client,
        DateTime utcNow, IProgress<string> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(client);

        // Two rounds at once would ask for the same prices twice, and one that could not fetch a price would
        // undo what the other one has scored.
        await journal.ScoringGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await ScoreDueAsync(journal, client, utcNow, progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            journal.ScoringGate.Release();
        }
    }

    /// <summary>
    /// Does what <see cref="ScoreAsync(VerdictJournal, IClientCached, DateTime, IProgress{string},
    /// CancellationToken)"/> says, with the journal to itself.
    /// </summary>
    private static async Task<VerdictScoringOutcome> ScoreDueAsync(VerdictJournal journal, IClientCached client,
        DateTime utcNow, IProgress<string> progress, CancellationToken cancellationToken)
    {
        var due = journal.Records.Where(x => x.IsDue(utcNow)).ToArray();
        var (scored, unscorable, waiting, problem) = (0, 0, 0, (string)null);
        var (isChanged, failuresInARow) = (false, 0);
        HashSet<string> listed = null;

        try
        {
            for (var i = 0; i < due.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (failuresInARow >= MaxFailuresInARow)
                {
                    waiting += due.Length - i;
                    break;
                }

                progress?.Report($"Scoring the outlooks: {i + 1} of {due.Length}…");
                var record = due[i];
                var isFailure = false;

                try
                {
                    var result = await ScoreAsync(record, client).ConfigureAwait(false);

                    if (result.Problem != null)
                        unscorable++;
                    else if (result.Return != null)
                        scored++;
                    else
                    {
                        // Something could not be fetched: for a coin that is not traded there at all it
                        // never will be.
                        listed ??= await GetSymbolsAsync(client).ConfigureAwait(false);

                        if (listed.Count > 0 && !listed.Contains(record.Symbol))
                        {
                            result = record with { Problem = $"{record.Symbol} is not traded on the exchange." };
                            unscorable++;
                        }
                        else
                            isFailure = true;
                    }

                    if (result != record)
                        isChanged |= journal.Update(result);
                }
                catch (Exception e) when (e is not OperationCanceledException ||
                                          !cancellationToken.IsCancellationRequested)
                {
                    // A request that was given up by the exchange client is a failure like any other.
                    isFailure = true;
                    problem = e.Message;
                }

                if (!isFailure)
                {
                    failuresInARow = 0;
                    continue;
                }

                waiting++;

                // A failure says that the exchange can't be reached only if the coin is known to be traded
                // there: it had a price when the outlook was recorded, or it is on the list of the
                // exchange. Something else that a model took for a coin fails for a reason of its own.
                listed ??= await GetSymbolsAsync(client).ConfigureAwait(false);

                if (record.Price != null || listed.Contains(record.Symbol))
                    failuresInARow++;
            }
        }
        finally
        {
            if (isChanged)
                try
                {
                    journal.Save();
                }
                catch (Exception e)
                {
                    problem = $"The journal could not be saved: {e.Message}";
                }
        }

        if (waiting > 0)
            problem ??= "The prices could not be fetched.";

        return new VerdictScoringOutcome(scored, unscorable, waiting, problem);
    }

    /// <summary>
    /// Returns the given outlook with what could be found out about it: scored, with the reason why it
    /// can't be scored, or, if something could not be fetched, as it is or with its first price only.
    /// </summary>
    private static async Task<VerdictRecord> ScoreAsync(VerdictRecord record, IClientCached client)
    {
        // The reader refuses such a horizon, but earlier versions of it did not, and the journal keeps them.
        if (record.Horizon < VerdictFormat.MinHorizon)
            return record with
            {
                Problem = $"A time of less than {VerdictFormat.MinHorizon.TotalMinutes:0} minutes is too short " +
                          "to be scored with the prices of whole minutes.",
            };

        var price = record.Price;

        if (price == null)
        {
            var (isKnown, found) = await GetPriceAtAsync(client, record.Symbol, record.MadeUtc).ConfigureAwait(false);

            if (!isKnown)
                return record;

            if (found == null)
                return record with
                {
                    Problem = $"{record.Symbol} had no price when the outlook was stated: it was not traded in " +
                              "the days before.",
                };

            price = found;
        }

        var priced = record with { Price = price };
        var (isEndKnown, priceAtEnd) =
            await GetPriceAtAsync(client, record.Symbol, record.DueUtc, record.MadeUtc).ConfigureAwait(false);

        if (!isEndKnown)
            return priced;

        if (priceAtEnd == null)
            return priced with
            {
                Problem = $"{record.Symbol} was not traded between the outlook and the end of its time.",
            };

        // Only "sideways" is judged by the usual move. It is not scored without it: a move that could not
        // be fetched is not a move that can't be told, and the outlook would stay unjudged for good.
        if (record.Direction != VerdictDirection.Sideways)
            return priced with { PriceAtEnd = priceAtEnd };

        var (isMoveKnown, usualMove) = await GetUsualMoveAsync(client, record.Symbol, record.MadeUtc,
            record.Horizon).ConfigureAwait(false);

        return isMoveKnown ? priced with { PriceAtEnd = priceAtEnd, UsualMove = usualMove } : priced;
    }

    /// <summary>
    /// Returns the trading pairs of the given exchange; none if they can't be fetched.
    /// </summary>
    private static async Task<HashSet<string>> GetSymbolsAsync(IClientCached client)
    {
        try
        {
            return new HashSet<string>(await client.GetSymbolsAsync().ConfigureAwait(false) ?? [],
                StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>
    /// Returns the valid candles of the given size that the exchange has for the given time, the oldest
    /// first; "null" if they could not be fetched, which is not the same as none.
    /// </summary>
    /// <remarks>
    /// The exchange client tells the two apart: a request that failed is reported as one, and for a time
    /// the exchange has nothing for, such as one after the trading of a coin has ended, it reports success
    /// without any candles.
    /// </remarks>
    private static async Task<KLine[]> GetCandlesAsync(IClientCached client, string symbol,
        TimeGranularity granularity, DateTime from, DateTime to)
    {
        var (candles, isFetched) = await client.GetKLinesAsync(symbol, granularity, from, to,
            ensureLatestData: true).ConfigureAwait(false);

        return isFetched
            ? (candles ?? []).Where(x => x != null && !x.IsInvalid() && x.ClosePrice > 0).OrderBy(x => x.OpenTime)
                .ToArray()
            : null;
    }

    /// <summary>
    /// Returns the sizes of candles the given exchange has, the smallest first. Months are left out: they
    /// are not equally long.
    /// </summary>
    private static TimeGranularity[] GetGranularities(IClientCached client)
    {
        var granularities = client.Granularities.Where(x => x.IsValid && !x.IsMonth).OrderBy(x => x.Seconds).ToArray();

        return granularities.Length > 0 ? granularities
            : throw new InvalidOperationException("The exchange has no candles.");
    }

    /// <summary>
    /// Returns the price of the given coin at the given moment: the closing price of the last candle that
    /// had closed by then. It is looked for among the smallest candles of the time just before the moment
    /// and then among the hourly ones, for a coin whose trading was halted or has ended.
    /// </summary>
    /// <param name="client">The exchange.</param>
    /// <param name="symbol">The trading pair.</param>
    /// <param name="timeUtc">The moment (UTC).</param>
    /// <param name="notBeforeUtc">
    /// The moment no candle that counts began before, which is that of the outlook when its end price is
    /// looked for: all the time since then is searched. "Null" for the hours before the moment.
    /// </param>
    /// <returns>
    /// Whether the candles could be fetched, and the price; no price with candles that could be fetched
    /// means that the coin was not traded in all that time.
    /// </returns>
    /// <remarks>
    /// Larger candles than hourly ones are not used: the last one of a coin that was taken off the exchange
    /// is cut short, and the exchange client leaves it out, so that the close of the day before would be
    /// taken for the last price.
    /// </remarks>
    internal static async Task<(bool IsKnown, double? Price)> GetPriceAtAsync(IClientCached client, string symbol,
        DateTime timeUtc, DateTime? notBeforeUtc = null)
    {
        var granularities = GetGranularities(client);
        var smallest = granularities[0];
        var hourly = granularities.Where(x => x.Seconds >= 3600).DefaultIfEmpty(granularities[^1]).First();
        var earliest = notBeforeUtc ?? DateTime.MinValue;

        foreach (var (granularity, from, to) in GetPriceSteps(smallest, hourly, timeUtc, notBeforeUtc))
        {
            var candles = await GetCandlesAsync(client, symbol, granularity, from, to).ConfigureAwait(false);

            if (candles == null)
                return (false, null);

            if (candles.LastOrDefault(x => x.OpenTime >= earliest && x.OpenTime + granularity.Span <= timeUtc)
                is { } candle)
                return (true, candle.ClosePrice);
        }

        return (true, null);
    }

    /// <summary>
    /// Returns the times in which the price of a moment is looked for, and the sizes of the candles, in the
    /// order in which they are asked for: what comes first holds the later price.
    /// </summary>
    private static IEnumerable<(TimeGranularity Granularity, DateTime From, DateTime To)> GetPriceSteps(
        TimeGranularity smallest, TimeGranularity hourly, DateTime timeUtc, DateTime? notBeforeUtc)
    {
        var earliest = notBeforeUtc ?? DateTime.MinValue;
        DateTime Bound(DateTime time) => time < earliest ? earliest : time;

        // The smallest candles of the time just before the moment.
        var latest = Bound(timeUtc - smallest.Span * PriceCandles);

        if (latest < timeUtc)
            yield return (smallest, latest, timeUtc);

        if (notBeforeUtc == null)
        {
            // An hourly candle that is still forming at the moment is left out, and what was traded within
            // it is found by the step before, which reaches back that far.
            yield return (hourly, timeUtc - hourly.Span * PriceCandles, timeUtc);
            yield break;
        }

        // All the time since the outlook, the latest part first, and each part small enough for the
        // exchange to give it in one request (see HourlyCandlesPerPart). A time that the step before
        // has searched to its beginning has no hourly candle that could count.
        for (var to = timeUtc; to > earliest && latest > earliest; to -= hourly.Span * HourlyCandlesPerPart)
            yield return (hourly, Bound(to - hourly.Span * HourlyCandlesPerPart), to);

        // An hourly candle that was forming when the outlook was stated does not count, because it can
        // hold a price from before the outlook. What was traded in the rest of that hour is found here.
        var firstHourEnd = earliest + hourly.Span;

        if (latest > earliest)
            yield return (smallest, earliest, firstHourEnd < timeUtc ? firstHourEnd : timeUtc);
    }

    /// <summary>
    /// Returns how far the price of the given coin usually moved in a time as long as the given horizon,
    /// before the given moment: the median size of its changes over that many candles, among the last
    /// candles that had closed by then.
    /// </summary>
    /// <returns>
    /// Whether the candles could be fetched, and the usual move; no move with candles that could be fetched
    /// means that the history gives fewer than <see cref="MinUsualMoveSamples"/> changes.
    /// </returns>
    internal static async Task<(bool IsKnown, double? Move)> GetUsualMoveAsync(IClientCached client, string symbol,
        DateTime beforeUtc, TimeSpan horizon)
    {
        // The smallest candles of which the horizon is not too many, or else the largest ones.
        var granularities = GetGranularities(client);
        var granularity = granularities.Where(x => horizon / x.Span <= MaxCandlesPerHorizon)
            .DefaultIfEmpty(granularities[^1]).First();

        var perHorizon = Math.Max(1, (int)Math.Round(horizon / granularity.Span));
        var count = Math.Min(MaxUsualMoveCandles, perHorizon * (UsualMoveHorizons + 1));

        // The last candles that had closed by the moment, and a fixed number of them: whether the exchange
        // also gives the candle in which the time that is asked for begins is up to the exchange. So one
        // candle more is asked for, and the number is cut to size.
        var candles = await GetCandlesAsync(client, symbol, granularity,
            beforeUtc - granularity.Span * (count + 1), beforeUtc).ConfigureAwait(false);

        if (candles == null)
            return (false, null);

        var closes = candles.Where(x => x.OpenTime + granularity.Span <= beforeUtc).Select(x => x.ClosePrice)
            .TakeLast(count).ToArray();

        var changes = Enumerable.Range(0, Math.Max(0, closes.Length - perHorizon))
            .Select(x => Math.Abs(closes[x + perHorizon] / closes[x] - 1)).OrderBy(x => x).ToArray();

        return (true, changes.Length < MinUsualMoveSamples ? null
            : changes.Length % 2 == 1 ? changes[changes.Length / 2]
            : (changes[changes.Length / 2 - 1] + changes[changes.Length / 2]) / 2);
    }
}

/// <summary>
/// What the outlooks of a model have been worth so far.
/// </summary>
/// <param name="Model">The model; "null" for all of them together.</param>
/// <param name="Verdicts">The number of outlooks that were recorded.</param>
/// <param name="Pending">Those that are not scored yet.</param>
/// <param name="Unscorable">Those that can't be scored.</param>
/// <param name="Committed">The scored ones that said "up" or "down".</param>
/// <param name="CommittedRight">Those of them that were right.</param>
/// <param name="AlwaysUpRight">The number of them after which the price was higher: what saying "up" every
/// time would have got right.</param>
/// <param name="Sideways">The scored ones that said "sideways".</param>
/// <param name="SidewaysJudged">Those of them that could be judged.</param>
/// <param name="SidewaysRight">Those of them that were right.</param>
/// <param name="Weak">The committed ones with a confidence of <see cref="StrongConfidence"/> at most.</param>
/// <param name="WeakRight">Those of them that were right.</param>
/// <param name="Strong">The committed ones with a higher confidence.</param>
/// <param name="StrongRight">Those of them that were right.</param>
/// <param name="MeanFollowedReturn">The mean change of the price in the direction the committed outlooks
/// named (a fraction), or "null" without any.</param>
/// <param name="MeanReturn">The mean change of the price after the committed outlooks (a fraction), or
/// "null" without any.</param>
/// <param name="Refused">The number of verdict lines that could not be used.</param>
public sealed record VerdictTrackRecord(string Model, int Verdicts, int Pending, int Unscorable, int Committed,
    int CommittedRight, int AlwaysUpRight, int Sideways, int SidewaysJudged, int SidewaysRight, int Weak,
    int WeakRight, int Strong, int StrongRight, double? MeanFollowedReturn, double? MeanReturn, int Refused)
{
    /// <summary>
    /// The size of a confidence above which an outlook counts as a strong one.
    /// </summary>
    public const double StrongConfidence = 0.3;

    /// <summary>
    /// Returns the track record of all the given outlooks together, followed by that of each model, in the
    /// order of their names.
    /// </summary>
    /// <param name="records">The recorded outlooks.</param>
    /// <param name="refused">The verdict lines that could not be used.</param>
    public static IReadOnlyList<VerdictTrackRecord> Create(IReadOnlyList<VerdictRecord> records,
        IReadOnlyList<RefusedVerdict> refused)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(refused);

        var models = records.Select(x => x.Model).Concat(refused.Select(x => x.Model)).Distinct()
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase);

        return models.Select(x => Create(x, records.Where(y => y.Model == x).ToArray(),
            refused.Count(y => y.Model == x))).Prepend(Create(null, records, refused.Count)).ToArray();
    }

    /// <summary>
    /// Returns the track record of the given outlooks.
    /// </summary>
    private static VerdictTrackRecord Create(string model, IReadOnlyList<VerdictRecord> records, int refused)
    {
        static bool IsRight(VerdictRecord x) => x.Result == VerdictResult.Right;
        static bool IsStrong(VerdictRecord x) => Math.Abs(x.Confidence) > StrongConfidence;

        var scored = records.Where(x => x.Return != null && x.Problem == null).ToArray();
        var committed = scored.Where(x => x.Direction != VerdictDirection.Sideways).ToArray();
        var sideways = scored.Where(x => x.Direction == VerdictDirection.Sideways).ToArray();

        return new VerdictTrackRecord(model, records.Count, records.Count(x => x.Result == VerdictResult.Pending),
            records.Count(x => x.Result == VerdictResult.Unscorable), committed.Length, committed.Count(IsRight),
            committed.Count(x => x.Return > 0), sideways.Length,
            sideways.Count(x => x.Result != VerdictResult.Unjudged), sideways.Count(IsRight),
            committed.Count(x => !IsStrong(x)), committed.Count(x => !IsStrong(x) && IsRight(x)),
            committed.Count(IsStrong), committed.Count(x => IsStrong(x) && IsRight(x)),
            committed.Length > 0
                ? committed.Average(x => (x.Direction == VerdictDirection.Up ? 1 : -1) * x.Return.Value) : null,
            committed.Length > 0 ? committed.Average(x => x.Return.Value) : null, refused);
    }
}
