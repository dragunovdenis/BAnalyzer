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

using System.Globalization;
using BAnalyzerCore.Backtest;
using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;
using BAnalyzerCore.TradeSim;

namespace BAnalyzerCore.Bots;

/// <summary>
/// What to start a bot with.
/// </summary>
/// <param name="Definition">What the bot is.</param>
/// <param name="Exchange">The name of the exchange, e.g. "Binance".</param>
/// <param name="Symbol">The symbol, e.g. "BTCUSDT".</param>
/// <param name="Granularity">The size of the candles the bot decides on.</param>
/// <param name="Capital">The money (USDT) the bot gets.</param>
/// <param name="FeeRate">The fee of its trades (a fraction).</param>
public sealed record BotStartRequest(BotDefinition Definition, string Exchange, string Symbol,
    TimeGranularity Granularity, decimal Capital, decimal FeeRate);

/// <summary>
/// Runs the bots of the Trade Simulator: decides when each of them has to decide, and on what.
/// </summary>
/// <remarks>
/// <para>
/// A bot that decides on candles gets the candles it asks for shortly after a candle has closed, and trades at
/// the price of that moment. A bot on the price is shown the price again and again and trades when it reaches
/// a level. Both only look at the market as it is now: what they would have done while nobody was running
/// them is not made up afterwards, and the journal of the bot says how long that was.
/// </para>
/// <para>
/// The runner has no thread and no clock of its own: <see cref="TickAsync"/> has to be called every few seconds.
/// It has to be used from one thread (or synchronization context) only, the one the results are shown on;
/// what takes time is done elsewhere.
/// </para>
/// </remarks>
public sealed class BotRunner
{
    /// <summary>
    /// The largest number of bots that trade at the same time.
    /// </summary>
    public const int MaxRunning = 10;

    /// <summary>
    /// The least money a bot can be given.
    /// </summary>
    public const decimal MinCapital = 10m;

    /// <summary>
    /// How long to wait after the close of a candle before asking for it.
    /// </summary>
    public static readonly TimeSpan CloseDelay = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long after its close a candle is taken for final although the exchange does not show the
    /// next one yet. The clock of this computer may be ahead of that of the exchange: a candle that seems
    /// to be closed but is not followed by another one may still be forming. Usually the next one is there
    /// within seconds, so a long wait costs nothing.
    /// </summary>
    public static readonly TimeSpan FinalDelay = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long to wait after a failure.
    /// </summary>
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(15);

    /// <summary>
    /// How long to wait before trying again to make a bot that could not be made (e.g. without its network).
    /// </summary>
    public static readonly TimeSpan PrepareRetryDelay = TimeSpan.FromMinutes(1);

    /// <summary>
    /// For how long a bot on the price can be without a price until that is recorded as a gap.
    /// </summary>
    public static readonly TimeSpan GapTolerance = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How often a bot on the price that does not trade is saved, to remember when it was last running.
    /// </summary>
    public static readonly TimeSpan SavePeriod = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long the exchange has to answer.
    /// </summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The age (in milliseconds) up to which a price is taken from the cache.
    /// </summary>
    private const int PriceStalenessMs = 2000;

    /// <summary>
    /// The number of candles that are loaded in addition to those a bot asks for: a gap in the trading
    /// is bridged with the last price before it. If that is not enough, more of them are loaded.
    /// </summary>
    private const int ExtraCandles = 48;

    /// <summary>
    /// The largest number of candles that are loaded in addition to find the last price before a gap.
    /// </summary>
    private const int MaxExtraCandles = 20_000;

    /// <summary>
    /// A bot and what is needed to run it.
    /// </summary>
    private sealed class Entry(RunningBot bot)
    {
        /// <summary>
        /// The bot.
        /// </summary>
        public RunningBot Bot { get; } = bot;

        /// <summary>
        /// The bot as its preset has made it, or "null" if that has not been done yet.
        /// </summary>
        public PreparedBot Prepared { get; set; }

        /// <summary>
        /// What <see cref="Prepared"/> was made in.
        /// </summary>
        public BotContext Context { get; set; }

        /// <summary>
        /// "True" while the bot is being taken care of.
        /// </summary>
        public bool IsBusy { get; set; }

        /// <summary>
        /// "True" once the bot does not belong to the runner any more.
        /// </summary>
        public bool IsRemoved { get; set; }

        /// <summary>
        /// The moment (UTC) before which there is nothing to do.
        /// </summary>
        public DateTime NextUtc { get; set; } = DateTime.MinValue;

        /// <summary>
        /// The moment (UTC) the bot was last saved at.
        /// </summary>
        public DateTime SavedUtc { get; set; } = DateTime.MinValue;

        /// <summary>
        /// The price the bot has decided on last.
        /// </summary>
        public decimal? DecidedPrice { get; set; }

        /// <summary>
        /// "True" while the bot waits for the price to sell what it holds before it is stopped.
        /// </summary>
        public bool IsStopping { get; set; }

        /// <summary>
        /// "True" if the bot is to go on with what it is doing: it may have been
        /// paused, stopped or removed while it was waiting for the exchange.
        /// </summary>
        public bool IsActive => !IsRemoved && !IsStopping && Bot.Status == BotRunStatus.Running;

        /// <summary>
        /// Releases what the bot was made of; it is made again when it is needed.
        /// </summary>
        public void Release()
        {
            Prepared?.Dispose();
            Context?.Dispose();
            (Prepared, Context) = (null, null);
        }
    }

    /// <summary>
    /// Returns the client of the exchange with the given name, or "null".
    /// </summary>
    private readonly Func<string, IClientCached> _getClient;

    /// <summary>
    /// The storage of the candles.
    /// </summary>
    private readonly HistoryStore _history;

    /// <summary>
    /// The storage of the bots.
    /// </summary>
    private readonly IRunningBotStore _store;

    /// <summary>
    /// The folder of the networks of RnnPredictor.
    /// </summary>
    private readonly string _modelsFolder;

    /// <summary>
    /// The clock.
    /// </summary>
    private readonly TimeProvider _time;

    /// <summary>
    /// The bots, the oldest first.
    /// </summary>
    private readonly List<Entry> _entries = new();

    /// <summary>
    /// The requests for a price that are under way, by exchange and symbol: the bots of a coin share them.
    /// </summary>
    private readonly Dictionary<(string Exchange, string Symbol), Task<decimal?>> _priceRequests = new();

    /// <summary>
    /// Constructor; loads the bots.
    /// </summary>
    /// <param name="getClient">Returns the client of the exchange with the given name, or "null".</param>
    /// <param name="history">The storage of the candles, which should not be shared with long downloads.</param>
    /// <param name="store">The storage of the bots.</param>
    /// <param name="modelsFolder">The folder of the networks of RnnPredictor.</param>
    /// <param name="time">The clock.</param>
    public BotRunner(Func<string, IClientCached> getClient, HistoryStore history, IRunningBotStore store,
        string modelsFolder, TimeProvider time)
    {
        _getClient = getClient ?? throw new ArgumentNullException(nameof(getClient));
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _modelsFolder = modelsFolder;

        var loaded = store.Load();
        LoadProblems = loaded.Problems;
        _entries.AddRange(loaded.States.Select(x => new Entry(new RunningBot(x)) { SavedUtc = UtcNow }));
    }

    /// <summary>
    /// What is wrong with the stored bots that could not be loaded.
    /// </summary>
    public IReadOnlyList<string> LoadProblems { get; }

    /// <summary>
    /// The bots, the oldest first.
    /// </summary>
    public IReadOnlyList<RunningBot> Bots => _entries.Select(x => x.Bot).ToArray();

    /// <summary>
    /// The number of bots that trade.
    /// </summary>
    public int RunningCount => _entries.Count(x => x.Bot.Status == BotRunStatus.Running);

    /// <summary>
    /// Raised after a bot has been added or removed.
    /// </summary>
    public event EventHandler ListChanged;

    /// <summary>
    /// The current time (UTC).
    /// </summary>
    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    #region Commands

    /// <summary>
    /// Returns what is wrong with the given request as far as that can be said without the exchange, or "null".
    /// </summary>
    public string GetProblem(BotStartRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var preset = BotCatalog.Find(request.Definition);

        if (preset == null)
            return "This kind of bot is not known to this version of the program.";

        if (preset.GetProblem(request.Definition) is { } problem)
            return problem;

        if (!TradeSimulator.TryGetAsset(request.Symbol, out _))
            return $"A bot can only trade coins against {TradeSimulator.QuoteAsset}.";

        if (!BacktestRunner.IsSupported(request.Granularity))
            return "A bot can't run on candles of this size: select a size of a day or less.";

        if (_getClient(request.Exchange) == null)
            return $"{request.Exchange} is not available.";

        if (request.Capital < MinCapital || request.Capital > TradeSimulator.MaxDeposit)
            return FormattableString.Invariant($"The capital must be from {MinCapital:N0} to ") +
                   FormattableString.Invariant($"{TradeSimulator.MaxDeposit:N0} {TradeSimulator.QuoteAsset}.");

        if (request.FeeRate < 0 || request.FeeRate > TradeSimulator.MaxFeeRate)
            return FormattableString.Invariant($"The fee must be from 0 to {TradeSimulator.MaxFeeRate * 100:0.##} %.");

        return RunningCount >= MaxRunning
            ? $"No more than {MaxRunning} bots can run at the same time: pause or stop one of them first."
            : null;
    }

    /// <summary>
    /// Starts a bot. Returns the bot, or "null" and the reason.
    /// </summary>
    public async Task<(RunningBot Bot, string Problem)> StartAsync(BotStartRequest request)
    {
        if (GetProblem(request) is { } problem)
            return (null, problem);

        // A bot whose network can't be loaded should not get as far as having an account.
        var context = CreateContext(request.Exchange, request.Symbol, request.Granularity);
        var definition = request.Definition.Clone();
        var prepared = await Task.Run(() => BotCatalog.Find(definition).Prepare(definition, context));

        void Release()
        {
            prepared.Dispose();
            context.Dispose();
        }

        if (prepared.Problem != null)
        {
            Release();
            return (null, prepared.Problem);
        }

        var price = await GetPriceAsync(request.Exchange, request.Symbol);

        // Another bot may have been started while this one was waiting.
        problem = price == null ? $"There is no price of {request.Symbol} on {request.Exchange} at the moment."
            : GetProblem(request);

        if (problem != null)
        {
            Release();
            return (null, problem);
        }

        RunningBot bot;

        try
        {
            bot = RunningBot.Create(definition, request.Exchange, request.Symbol, request.Granularity,
                request.Capital, request.FeeRate, price.Value, UtcNow);
        }
        catch (ArgumentException e)
        {
            Release();
            return (null, e.Message);
        }

        bot.SetPrice(price.Value);
        bot.TradesAtLevel = prepared.TradesAtLevel;
        var entry = new Entry(bot) { Prepared = prepared, Context = context };
        _entries.Add(entry);
        Save(entry);
        ListChanged?.Invoke(this, EventArgs.Empty);
        return (bot, null);
    }

    /// <summary>
    /// Pauses the given bot, which must be running.
    /// </summary>
    public void Pause(RunningBot bot)
    {
        var entry = GetEntry(bot);
        bot.Pause(UtcNow);
        Save(entry);
        bot.OnChanged();
    }

    /// <summary>
    /// Resumes the given bot, which must be paused. Returns the reason if that is not possible, or "null".
    /// </summary>
    public string Resume(RunningBot bot)
    {
        var entry = GetEntry(bot);

        if (RunningCount >= MaxRunning)
            return $"No more than {MaxRunning} bots can run at the same time: pause or stop one of them first.";

        bot.Resume(UtcNow);
        (entry.NextUtc, entry.DecidedPrice) = (DateTime.MinValue, null);
        Save(entry);
        bot.OnChanged();
        return null;
    }

    /// <summary>
    /// Ends the given bot for good. Returns the reason if that is not possible, or "null".
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="sell">"True" to sell what the bot holds at the current price, "false" to keep it.</param>
    public async Task<string> StopAsync(RunningBot bot, bool sell)
    {
        var entry = GetEntry(bot);
        decimal? price = null;

        // Without anything to sell the bot is stopped at once; otherwise it must not trade any more
        // while it waits for the price.
        if (sell && bot.Status != BotRunStatus.Stopped && bot.Slots.Any(x => x.InCoin))
        {
            entry.IsStopping = true;

            try
            {
                price = await GetPriceAsync(bot.Exchange, bot.Symbol);
            }
            finally
            {
                entry.IsStopping = false;
            }

            if (price == null)
                return $"There is no price of {bot.Symbol} on {bot.Exchange} at the moment, so nothing can be sold.";
        }

        if (entry.IsRemoved || bot.Status == BotRunStatus.Stopped)
            return "The bot has been stopped already.";

        bot.Stop(price, UtcNow);

        if (!entry.IsBusy)
            entry.Release();

        Save(entry);
        bot.OnChanged();
        return null;
    }

    /// <summary>
    /// Removes the given bot with its account. Returns the reason if that is not possible, or "null".
    /// </summary>
    public string Delete(RunningBot bot)
    {
        var entry = GetEntry(bot);

        try
        {
            _store.Delete(bot.Id);
        }
        catch (Exception e)
        {
            return $"The bot could not be deleted: {e.Message}";
        }

        entry.IsRemoved = true;
        _entries.Remove(entry);

        if (!entry.IsBusy)
            entry.Release();

        ListChanged?.Invoke(this, EventArgs.Empty);
        return null;
    }

    /// <summary>
    /// Saves the bots that are running, so that they know how long they were not, and releases what they
    /// have loaded; to be called before the application ends.
    /// </summary>
    public void Shutdown()
    {
        foreach (var entry in _entries)
        {
            if (entry.Bot.Status == BotRunStatus.Running || entry.Bot.SaveError != null)
                Save(entry);

            entry.IsRemoved = true;

            if (!entry.IsBusy)
                entry.Release();
        }

        _entries.Clear();
    }

    /// <summary>
    /// Returns the entry of the given bot.
    /// </summary>
    private Entry GetEntry(RunningBot bot) => _entries.FirstOrDefault(x => x.Bot == bot) ??
                                              throw new ArgumentException("The bot does not belong to this runner.",
                                                  nameof(bot));

    /// <summary>
    /// Saves the given bot; a failure is remembered and the bot is saved again later.
    /// </summary>
    private void Save(Entry entry)
    {
        try
        {
            _store.Save(entry.Bot.Snapshot());
            entry.Bot.SaveError = null;
            entry.SavedUtc = UtcNow;
        }
        catch (Exception e)
        {
            entry.Bot.SaveError = e.Message;
        }
    }

    #endregion

    #region Running

    /// <summary>
    /// Takes care of every bot something is due for. The task completes when all of that is done; the method
    /// may be called again before: a bot that is still waiting for the exchange is left alone.
    /// </summary>
    public Task TickAsync() => Task.WhenAll(_entries.ToArray().Select(UpdateAsync));

    /// <summary>
    /// Updates the prices all the bots are valued at, those that do not trade included.
    /// </summary>
    public async Task RefreshPricesAsync()
    {
        foreach (var market in _entries.Select(x => x.Bot).GroupBy(x => (x.Exchange, x.Symbol)).ToArray())
        {
            if (await GetPriceAsync(market.Key.Exchange, market.Key.Symbol) is not { } price)
                continue;

            foreach (var bot in market)
            {
                bot.SetPrice(price);
                bot.OnChanged();
            }
        }
    }

    /// <summary>
    /// Takes care of the given bot if something is due.
    /// </summary>
    private async Task UpdateAsync(Entry entry)
    {
        var bot = entry.Bot;

        if (entry.IsBusy)
            return;

        if (bot.SaveError != null)
        {
            Save(entry);

            if (bot.SaveError == null)
                bot.OnChanged();
        }

        // Nothing is ever put off for longer than a candle, unless the clock was ahead and has been corrected.
        if (entry.NextUtc > UtcNow + bot.Granularity.Span + PrepareRetryDelay)
            entry.NextUtc = DateTime.MinValue;

        if (!entry.IsActive || UtcNow < entry.NextUtc)
            return;

        entry.IsBusy = true;

        try
        {
            string problem;

            try
            {
                problem = await PrepareAsync(entry) ?? (entry.Prepared.TradesAtLevel
                    ? await FollowPriceAsync(entry)
                    : await FollowCandlesAsync(entry));
            }
            catch (OperationCanceledException)
            {
                problem = $"{bot.Exchange} does not answer.";
                entry.NextUtc = UtcNow + RetryDelay;
            }
            catch (Exception e)
            {
                problem = $"The bot could not decide: {e.Message}";
                entry.NextUtc = UtcNow + RetryDelay;
            }

            if (entry.IsActive)
                bot.SetProblem(problem);
        }
        finally
        {
            entry.IsBusy = false;

            if (entry.IsRemoved || bot.Status == BotRunStatus.Stopped)
                entry.Release();
        }

        if (!entry.IsRemoved)
            bot.OnChanged();
    }

    /// <summary>
    /// Returns a context for the bots of the given market.
    /// </summary>
    private BotContext CreateContext(string exchange, string symbol, TimeGranularity granularity) =>
        new(exchange, symbol, granularity, _modelsFolder);

    /// <summary>
    /// Makes the bot of its definition if that has not been done yet. Returns the reason if it can't be made.
    /// </summary>
    private async Task<string> PrepareAsync(Entry entry)
    {
        if (entry.Prepared != null)
            return null;

        var bot = entry.Bot;
        entry.Context = CreateContext(bot.Exchange, bot.Symbol, bot.Granularity);
        entry.Prepared = await Task.Run(() => BotCatalog.Find(bot.Definition)?.Prepare(bot.Definition, entry.Context) ??
            new UnusableBot("This kind of bot is not known to this version of the program."));

        if (entry.Prepared.Problem is not { } problem)
        {
            bot.TradesAtLevel = entry.Prepared.TradesAtLevel;
            return null;
        }

        entry.Release();
        entry.NextUtc = UtcNow + PrepareRetryDelay;
        return problem;
    }

    /// <summary>
    /// Shows the current price to a bot that has orders waiting at levels of the price.
    /// Returns what keeps it from deciding, or "null".
    /// </summary>
    private async Task<string> FollowPriceAsync(Entry entry)
    {
        var bot = entry.Bot;

        if (await GetPriceAsync(bot.Exchange, bot.Symbol) is not { } price)
            return $"There is no price of {bot.Symbol} on {bot.Exchange} at the moment.";

        if (!entry.IsActive)
            return null;

        var now = UtcNow;
        var isChanged = false;

        if (bot.HasDecided && now - bot.LastSeenUtc > GapTolerance)
        {
            bot.RecordGap($"Did not follow the price from {FormatTime(bot.LastSeenUtc)} to {FormatTime(now)} (UTC). " +
                          "What the levels would have traded meanwhile is not made up for.", now);
            isChanged = true;
        }

        // A price that stands still at a level must not make a step buy and sell again and again.
        if (entry.DecidedPrice != price)
        {
            var setup = entry.Prepared.CreateSetup([], null);
            isChanged |= !bot.HasDecided;
            isChanged |= bot.Decide(setup, (double)price, price, now);
            entry.DecidedPrice = price;
        }

        bot.MarkSeen(now);

        if (isChanged || now - entry.SavedUtc >= SavePeriod)
            Save(entry);

        return null;
    }

    /// <summary>
    /// Lets a bot that decides on candles decide on the last closed one, unless it has done so already.
    /// Returns what keeps it from deciding, or "null".
    /// </summary>
    private async Task<string> FollowCandlesAsync(Entry entry)
    {
        var bot = entry.Bot;
        var span = bot.Granularity.Span;
        var target = RunningBot.GetLastClosedCandle(bot.Granularity, UtcNow);

        // The clock was ahead when the bot was started and has been corrected: the bot would wait for a time that
        // is far away. A candle the bot has decided on is one the exchange has published, whatever the clock says.
        if (target < bot.LastCandleUtc && !bot.HasDecided)
            bot.FinishCandle(target);

        // The candle that closes next is the one after the last one the bot is done with.
        if (target <= bot.LastCandleUtc)
        {
            entry.NextUtc = bot.LastCandleUtc + 2 * span + CloseDelay;
            return null;
        }

        if (UtcNow < target + span + CloseDelay)
        {
            entry.NextUtc = target + span + CloseDelay;
            return null;
        }

        var needed = entry.Prepared.WarmUp + 1;
        using var cancellation = new CancellationTokenSource(Timeout);
        IReadOnlyList<KLine> candles, auxiliaryCandles = null;

        for (var extra = ExtraCandles;; extra *= 4)
        {
            var from = target - span * (needed + extra);
            (candles, var problem) = await LoadCandlesAsync(bot, bot.Symbol, from, target, cancellation.Token);

            if (problem == null && entry.Prepared.AuxiliarySymbol is { Length: > 0 } auxiliarySymbol)
                (auxiliaryCandles, problem) = await LoadCandlesAsync(bot, auxiliarySymbol, from, target,
                    cancellation.Token);

            if (problem != null)
            {
                entry.NextUtc = UtcNow + RetryDelay;
                return problem;
            }

            // "null" without a problem: the last candle may not be final yet, which only takes a moment.
            if (candles == null || (entry.Prepared.AuxiliarySymbol != null && auxiliaryCandles == null))
            {
                if (UtcNow >= target + span + RetryDelay)
                    entry.NextUtc = UtcNow + RetryDelay;

                return bot.Problem;
            }

            // The candles begin within a time without trading that is too long to decide without knowing
            // the price before it: there are older candles, or this would not be known to be a gap.
            var isCut = candles[0].IsInvalid() && !candles[^1].IsInvalid() &&
                        candles.Count - candles.TakeWhile(x => x.IsInvalid()).Count() < needed;

            if (!isCut || extra * 4 > MaxExtraCandles)
                break;
        }

        if (candles[^1].IsInvalid())
        {
            // Nothing is decided at a candle without trading.
            if (entry.IsActive)
            {
                RecordMissed(bot, target);
                bot.FinishCandle(target);
                entry.NextUtc = target + 2 * span + CloseDelay;
                Save(entry);
            }

            return null;
        }

        candles = candles.SkipWhile(x => x.IsInvalid()).ToArray();

        if (candles.Count < needed)
        {
            entry.NextUtc = target + 2 * span + CloseDelay;
            return FormattableString.Invariant($"The bot needs {needed:N0} candles to decide, and {bot.Symbol} has ") +
                   FormattableString.Invariant($"only {candles.Count:N0} yet.");
        }

        var (setup, value) = await Task.Run(() => Compute(entry.Prepared, candles, auxiliaryCandles, needed));

        if (setup.AvailableFrom > target + span)
        {
            entry.NextUtc = target + 2 * span + CloseDelay;
            return FormattableString.Invariant(
                $"The network may only be used from {setup.AvailableFrom:yyyy-MM-dd} on.");
        }

        if (await GetPriceAsync(bot.Exchange, bot.Symbol) is not { } price)
        {
            entry.NextUtc = UtcNow + RetryDelay;
            return $"There is no price of {bot.Symbol} on {bot.Exchange} at the moment.";
        }

        if (!entry.IsActive)
            return null;

        RecordMissed(bot, target);
        bot.Decide(setup, value, price, UtcNow);
        bot.FinishCandle(target);
        entry.NextUtc = target + 2 * span + CloseDelay;
        Save(entry);
        return null;
    }

    /// <summary>
    /// Records the candles with trading between the last one the given bot is done with and the given one:
    /// those the bot should have decided on and did not.
    /// </summary>
    private void RecordMissed(RunningBot bot, DateTime target)
    {
        var next = bot.LastCandleUtc + bot.Granularity.Span;

        if (!bot.HasDecided || next >= target)
            return;

        // The history has just been brought up to date, so it knows all the candles since then, however many.
        var withoutTrading = _history.GetClosedKLines(bot.Exchange, bot.Symbol, bot.Granularity, next, target,
            DateTime.MaxValue).Count(x => x.IsInvalid());
        var missed = (int)((target - next) / bot.Granularity.Span) - withoutTrading;

        if (missed > 0)
            bot.RecordGap(FormattableString.Invariant($"Did not decide on {missed:N0} ") +
                          $"{(missed == 1 ? "candle" : "candles")} between " +
                          $"{FormatTime(next)} and {FormatTime(target)} (UTC). " +
                          "What the bot would have traded meanwhile is not made up for.", UtcNow);
    }

    /// <summary>
    /// Returns the bot for the given candles and the value of its indicator at the last of them.
    /// </summary>
    /// <param name="prepared">The bot as its preset has made it.</param>
    /// <param name="candles">The candles, the oldest first; the first and the last are ones with trading.</param>
    /// <param name="auxiliaryCandles">The candles of the second coin, or "null".</param>
    /// <param name="needed">The number of candles the indicator is calculated from, as in a backtest.</param>
    private static (LadderSetup Setup, double Value) Compute(PreparedBot prepared, IReadOnlyList<KLine> candles,
        IReadOnlyList<KLine> auxiliaryCandles, int needed)
    {
        var setup = prepared.CreateSetup(candles, auxiliaryCandles);
        var closes = new double[candles.Count];

        // A candle without trading repeats the price of the one before it.
        for (var i = 0; i < closes.Length; i++)
            closes[i] = candles[i].IsInvalid() ? closes[i - 1] : candles[i].ClosePrice;

        var values = setup.Indicator.Compute(new ArraySegment<double>(closes, closes.Length - needed, needed));
        return (setup, values[^1]);
    }

    /// <summary>
    /// Loads the closed candles of the given symbol up to the given last one. Returns the candles, or the
    /// problem, or neither if the last candle may still be forming.
    /// </summary>
    private async Task<(IReadOnlyList<KLine> Candles, string Problem)> LoadCandlesAsync(RunningBot bot, string symbol,
        DateTime from, DateTime last, CancellationToken token)
    {
        if (_getClient(bot.Exchange) is not { } client)
            return (null, $"{bot.Exchange} is not available.");

        var (success, loaded) = await Task.Run(async () =>
        {
            var isUpdated = await _history.UpdateAsync(client, bot.Exchange, symbol, bot.Granularity, from, null,
                token);
            return (isUpdated, isUpdated ? _history.GetClosedKLines(bot.Exchange, symbol, bot.Granularity, from,
                DateTime.MaxValue, DateTime.MaxValue) : null);
        }, token).WaitAsync(token);

        // What was stored before an update that has failed may have been stored while it was still forming.
        if (!success)
            return (null, $"The candles of {symbol} could not be loaded from {bot.Exchange}.");

        var candles = loaded.Where(x => x.OpenTime <= last).ToArray();

        if (candles.Length == 0 || candles[^1].OpenTime < last)
            return (null, $"{bot.Exchange} has not published the last candle of {symbol} yet.");

        var isFinal = loaded.Any(x => x.OpenTime > last) || UtcNow >= last + bot.Granularity.Span + FinalDelay;
        return (isFinal ? candles : null, null);
    }

    /// <summary>
    /// Returns the current price of the given symbol, or "null" if there is none. Those who ask
    /// while a request is under way get its answer.
    /// </summary>
    private Task<decimal?> GetPriceAsync(string exchange, string symbol)
    {
        lock (_priceRequests)
        {
            if (_priceRequests.TryGetValue((exchange, symbol), out var pending))
                return pending;

            var request = RequestPriceAsync(exchange, symbol);

            // A request that is over has removed itself already.
            if (!request.IsCompleted)
                _priceRequests[(exchange, symbol)] = request;

            return request;
        }
    }

    /// <summary>
    /// Asks the exchange for the current price of the given symbol; returns "null" if there is none.
    /// </summary>
    private async Task<decimal?> RequestPriceAsync(string exchange, string symbol)
    {
        try
        {
            if (_getClient(exchange) is not { } client)
                return null;

            var data = await Task.Run(() => client.GetPriceAsync(symbol, PriceStalenessMs)).WaitAsync(Timeout);
            return data != null && TradeSimulator.TryToDecimalPrice(data.Price, out var price) ? price : null;
        }
        catch (Exception)
        {
            // A failed request means just that there is no price at the moment.
            return null;
        }
        finally
        {
            lock (_priceRequests)
                _priceRequests.Remove((exchange, symbol));
        }
    }

    /// <summary>
    /// Formats the given time for the journal.
    /// </summary>
    private static string FormatTime(DateTime time) => time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    #endregion
}
