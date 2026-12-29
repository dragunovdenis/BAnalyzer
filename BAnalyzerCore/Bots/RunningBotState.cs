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
using BAnalyzerCore.Backtest;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.TradeSim;

namespace BAnalyzerCore.Bots;

/// <summary>
/// Whether a bot trades.
/// </summary>
[DataContract(Namespace = RunningBotState.XmlNamespace)]
public enum BotRunStatus
{
    /// <summary>
    /// The bot trades while the application is running.
    /// </summary>
    [EnumMember] Running = 0,

    /// <summary>
    /// The bot does not trade until it is resumed.
    /// </summary>
    [EnumMember] Paused = 1,

    /// <summary>
    /// The bot has been ended for good; its account stays to be looked at.
    /// </summary>
    [EnumMember] Stopped = 2,
}

/// <summary>
/// The kind of a record in the journal of a bot.
/// </summary>
[DataContract(Namespace = RunningBotState.XmlNamespace)]
public enum BotJournalKind
{
    /// <summary>
    /// The bot was started.
    /// </summary>
    [EnumMember] Started = 0,

    /// <summary>
    /// The bot was paused.
    /// </summary>
    [EnumMember] Paused = 1,

    /// <summary>
    /// The bot was resumed.
    /// </summary>
    [EnumMember] Resumed = 2,

    /// <summary>
    /// The bot was ended for good.
    /// </summary>
    [EnumMember] Stopped = 3,

    /// <summary>
    /// A step bought the coin.
    /// </summary>
    [EnumMember] Bought = 4,

    /// <summary>
    /// A step sold the coin.
    /// </summary>
    [EnumMember] Sold = 5,

    /// <summary>
    /// The account has refused an order of the bot.
    /// </summary>
    [EnumMember] Refused = 6,

    /// <summary>
    /// The bot did not follow the market for a while.
    /// </summary>
    [EnumMember] Gap = 7,
}

/// <summary>
/// A record in the journal of a bot.
/// </summary>
[DataContract(Namespace = RunningBotState.XmlNamespace)]
public sealed class BotJournalEntry
{
    /// <summary>
    /// The time (UTC) of the event.
    /// </summary>
    [DataMember]
    public DateTime TimeUtc { get; init; }

    /// <summary>
    /// The kind of the event.
    /// </summary>
    [DataMember]
    public BotJournalKind Kind { get; init; }

    /// <summary>
    /// What happened, and why.
    /// </summary>
    [DataMember]
    public string Text { get; init; }
}

/// <summary>
/// The money of one step of a running bot. The slots of a bot together are what its account holds.
/// </summary>
[DataContract(Namespace = RunningBotState.XmlNamespace)]
public sealed class BotSlot
{
    /// <summary>
    /// "True" if the slot is in the coin.
    /// </summary>
    [DataMember]
    public bool InCoin { get; set; }

    /// <summary>
    /// The USDT of the slot.
    /// </summary>
    [DataMember]
    public decimal Money { get; set; }

    /// <summary>
    /// The coins of the slot.
    /// </summary>
    [DataMember]
    public decimal Coins { get; set; }
}

/// <summary>
/// Everything there is to know about a bot in the Trade Simulator: what it is, where it trades, what it holds
/// and what it has done. It is stored as one file, so that the slots of the steps and the account can never
/// be of different moments.
/// </summary>
[DataContract(Namespace = XmlNamespace)]
public sealed class RunningBotState
{
    /// <summary>
    /// XML namespace of the stored data.
    /// </summary>
    public const string XmlNamespace = "BAnalyzer.Bots";

    /// <summary>
    /// The version of the format this version of the program writes.
    /// </summary>
    public const int CurrentVersion = 1;

    /// <summary>
    /// The version of the format.
    /// </summary>
    [DataMember]
    public int Version { get; set; } = CurrentVersion;

    /// <summary>
    /// The identifier of the bot, which is also the name of its file.
    /// </summary>
    [DataMember]
    public string Id { get; set; }

    /// <summary>
    /// What the bot is. It does not change while the bot exists: to change a parameter, another bot is started.
    /// </summary>
    [DataMember]
    public BotDefinition Definition { get; set; }

    /// <summary>
    /// The name of the exchange the bot trades on, e.g. "Binance".
    /// </summary>
    [DataMember]
    public string Exchange { get; set; }

    /// <summary>
    /// The symbol the bot trades, e.g. "BTCUSDT".
    /// </summary>
    [DataMember]
    public string Symbol { get; set; }

    /// <summary>
    /// The size of the candles the bot decides on.
    /// </summary>
    [DataMember]
    public TimeGranularity Granularity { get; set; }

    /// <summary>
    /// The money (USDT) the bot was given.
    /// </summary>
    [DataMember]
    public decimal Capital { get; set; }

    /// <summary>
    /// The moment (UTC) the bot was started at.
    /// </summary>
    [DataMember]
    public DateTime CreatedUtc { get; set; }

    /// <summary>
    /// The price at the moment the bot was started: what holding the coin instead is measured from.
    /// </summary>
    [DataMember]
    public decimal CreatedPrice { get; set; }

    /// <summary>
    /// The price at which the bot was stopped without holding coins, so that its result is final;
    /// "null" for any other bot.
    /// </summary>
    [DataMember]
    public decimal? EndPrice { get; set; }

    /// <summary>
    /// Whether the bot trades.
    /// </summary>
    [DataMember]
    public BotRunStatus Status { get; set; }

    /// <summary>
    /// The price at the first decision of the bot, which levels in percent refer to;
    /// "null" until the bot has made it.
    /// </summary>
    [DataMember]
    public double? StartPrice { get; set; }

    /// <summary>
    /// The open time (UTC) of the last candle the bot is done with. For a bot that has not decided yet
    /// it is the last candle that had closed when the bot was started.
    /// </summary>
    [DataMember]
    public DateTime LastCandleUtc { get; set; }

    /// <summary>
    /// The moment (UTC) a bot on the price has last seen a price at.
    /// </summary>
    [DataMember]
    public DateTime LastSeenUtc { get; set; }

    /// <summary>
    /// The money of the steps; empty until the first decision.
    /// </summary>
    [DataMember]
    public List<BotSlot> Slots { get; set; } = new();

    /// <summary>
    /// What the bot has done, the oldest first.
    /// </summary>
    [DataMember]
    public List<BotJournalEntry> Journal { get; set; } = new();

    /// <summary>
    /// The simulated account of the bot.
    /// </summary>
    [DataMember]
    public TradeSimState Account { get; set; } = new();

    /// <summary>
    /// Returns a description of the first problem found in the given state, or "null" if the state is valid.
    /// </summary>
    public static string Validate(RunningBotState state)
    {
        if (state == null)
            return "The state is missing.";

        if (state.Version > CurrentVersion)
            return $"It was written by a newer version of the application (format version {state.Version}).";

        if (state.Version < 1)
            return $"Unknown format version {state.Version}.";

        if (string.IsNullOrWhiteSpace(state.Id) || state.Definition == null || string.IsNullOrEmpty(state.Exchange))
            return "It does not say what the bot is.";

        if (!TradeSimulator.TryGetAsset(state.Symbol, out var asset))
            return $"\"{state.Symbol}\" is not a {TradeSimulator.QuoteAsset}-quoted symbol.";

        if (!BacktestRunner.IsSupported(state.Granularity))
            return "The size of the candles is not valid.";

        if (!Enum.IsDefined(state.Status))
            return "The status is not known.";

        if (state.Capital <= 0 || state.CreatedPrice <= 0 || state.EndPrice <= 0)
            return "The money or the price at the start is not valid.";

        if (state.Slots == null || state.Slots.Any(x => x == null || x.Money < 0 || x.Coins < 0) ||
            state.Journal == null || state.Journal.Any(x => x == null))
            return "The steps or the journal are not valid.";

        if (state.StartPrice is { } price && !(double.IsFinite(price) && price > 0))
            return "The price of the first decision is not valid.";

        if (state.StartPrice != null != state.Slots.Count > 0)
            return "The steps do not match the first decision.";

        if (TradeSimulator.Validate(state.Account) is { } problem)
            return problem;

        // The steps own exactly what the account holds: neither may have been changed without the other.
        var account = state.Account.Balances;

        return state.Slots.Count > 0 &&
               (state.Slots.Sum(x => x.Money) != account.GetValueOrDefault(TradeSimulator.QuoteAsset) ||
                state.Slots.Sum(x => x.Coins) != account.GetValueOrDefault(asset))
            ? "The money of the steps does not add up to the account."
            : null;
    }
}
