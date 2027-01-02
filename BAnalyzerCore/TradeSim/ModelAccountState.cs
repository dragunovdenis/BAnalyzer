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
using System.Runtime.Serialization;

namespace BAnalyzerCore.TradeSim;

/// <summary>
/// What a model is allowed to do with its simulated account.
/// </summary>
/// <remarks>
/// The rules are enforced by the program: a model can ignore what it is told. They keep a single answer from
/// putting everything into one coin; they do not make the trading good.
/// </remarks>
public sealed record TradingRules
{
    /// <summary>
    /// The money (USDT) a new account gets.
    /// </summary>
    public decimal Capital { get; init; } = 10_000m;

    /// <summary>
    /// The largest purchase, as a fraction of the value of the account.
    /// </summary>
    public decimal MaxPurchaseShare { get; init; } = 0.25m;

    /// <summary>
    /// The largest share of one coin a purchase may lead to, as a fraction of the value of the account.
    /// </summary>
    public decimal MaxCoinShare { get; init; } = 0.5m;

    /// <summary>
    /// The smallest value (USDT) of an order. Selling everything there is of a coin is always allowed.
    /// </summary>
    public decimal MinOrder { get; init; } = 10m;

    /// <summary>
    /// The largest number of orders in one answer.
    /// </summary>
    public int MaxOrdersPerAnswer { get; init; } = 5;

    /// <summary>
    /// The smallest and the largest <see cref="Capital"/> that can be chosen.
    /// </summary>
    public const decimal LowestCapital = 100m, HighestCapital = 1_000_000_000m;

    /// <summary>
    /// The largest <see cref="MaxOrdersPerAnswer"/> that can be chosen.
    /// </summary>
    public const int HighestMaxOrders = 20;

    /// <summary>
    /// Returns what is wrong with the given rules, or "null".
    /// </summary>
    public static string Validate(TradingRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);

        if (rules.Capital is < LowestCapital or > HighestCapital)
            return string.Create(CultureInfo.InvariantCulture,
                $"The capital must be from {LowestCapital:N0} to {HighestCapital:N0} USDT.");

        if (rules.MaxPurchaseShare is < 0.01m or > 1m)
            return "The largest purchase must be from 1 to 100 %.";

        if (rules.MaxCoinShare is < 0.01m or > 1m)
            return "The largest share of one coin must be from 1 to 100 %.";

        if (rules.MinOrder < 1m)
            return "The smallest order must be at least 1 USDT.";

        if (rules.MinOrder > rules.Capital * Math.Min(rules.MaxPurchaseShare, rules.MaxCoinShare))
            return "The smallest order is larger than the largest purchase a new account allows, so nothing could " +
                   "ever be bought.";

        return rules.MaxOrdersPerAnswer is < 1 or > HighestMaxOrders
            ? $"The number of orders per answer must be from 1 to {HighestMaxOrders}." : null;
    }
}

/// <summary>
/// The kind of a record in the journal of a <see cref="ModelAccount"/>.
/// </summary>
[DataContract(Namespace = ModelAccountState.XmlNamespace)]
public enum ModelAccountEventKind
{
    /// <summary>
    /// The account was opened.
    /// </summary>
    [EnumMember] Opened = 0,

    /// <summary>
    /// The model has bought a coin.
    /// </summary>
    [EnumMember] Bought = 1,

    /// <summary>
    /// The model has sold a coin.
    /// </summary>
    [EnumMember] Sold = 2,

    /// <summary>
    /// The user has not confirmed an order.
    /// </summary>
    [EnumMember] Declined = 3,

    /// <summary>
    /// An order was against the rules or could not be executed.
    /// </summary>
    [EnumMember] Refused = 4,
}

/// <summary>
/// A record in the journal of a <see cref="ModelAccount"/>.
/// </summary>
[DataContract(Namespace = ModelAccountState.XmlNamespace)]
public sealed record ModelAccountEvent
{
    /// <summary>
    /// The time (UTC) of the event.
    /// </summary>
    [DataMember(Order = 0)]
    public DateTime TimeUtc { get; init; }

    /// <summary>
    /// The kind of the event.
    /// </summary>
    [DataMember(Order = 1)]
    public ModelAccountEventKind Kind { get; init; }

    /// <summary>
    /// What happened.
    /// </summary>
    [DataMember(Order = 2)]
    public string Text { get; init; }

    /// <summary>
    /// Why the model wanted it, in its own words; "null" if it was not about an order.
    /// </summary>
    [DataMember(Order = 3)]
    public string Reason { get; init; }

    /// <summary>
    /// The question of the user the model was answering (its beginning); "null" if there was none.
    /// </summary>
    [DataMember(Order = 4)]
    public string Question { get; init; }

    /// <summary>
    /// The identifier of the trade in the account, or "null" if there was none.
    /// </summary>
    [DataMember(Order = 5)]
    public long? TradeId { get; init; }

    /// <summary>
    /// "True" if the user has confirmed the trade, so that it is not the decision of the model alone.
    /// </summary>
    [DataMember(Order = 6)]
    public bool IsConfirmed { get; init; }
}

/// <summary>
/// The stored state of a <see cref="ModelAccount"/>.
/// </summary>
[DataContract(Name = "ModelAccount", Namespace = XmlNamespace)]
public sealed class ModelAccountState
{
    /// <summary>
    /// XML namespace of the stored data.
    /// </summary>
    public const string XmlNamespace = "BAnalyzer.ModelAccounts";

    /// <summary>
    /// The version of the format this version of the program writes.
    /// </summary>
    public const int CurrentVersion = 1;

    /// <summary>
    /// The version of the format.
    /// </summary>
    [DataMember(Order = 0)]
    public int Version { get; set; } = CurrentVersion;

    /// <summary>
    /// The model the account belongs to, as the Ollama service calls it.
    /// </summary>
    [DataMember(Order = 1)]
    public string Model { get; set; }

    /// <summary>
    /// The moment (UTC) the account was opened at.
    /// </summary>
    [DataMember(Order = 2)]
    public DateTime CreatedUtc { get; set; }

    /// <summary>
    /// The money (USDT) the account was opened with.
    /// </summary>
    [DataMember(Order = 3)]
    public decimal Capital { get; set; }

    /// <summary>
    /// What has happened, the oldest first.
    /// </summary>
    [DataMember(Order = 4)]
    public List<ModelAccountEvent> Journal { get; set; } = new();

    /// <summary>
    /// The simulated account.
    /// </summary>
    [DataMember(Order = 5)]
    public TradeSimState Account { get; set; } = new();

    /// <summary>
    /// How many times the model was started over, so how many accounts it had before this one.
    /// </summary>
    [DataMember(Order = 6)]
    public int Restarts { get; set; }

    /// <summary>
    /// Returns a description of the first problem found in the given state, or "null" if the state is valid.
    /// </summary>
    public static string Validate(ModelAccountState state)
    {
        if (state == null)
            return "The state is missing.";

        if (state.Version > CurrentVersion)
            return $"It was written by a newer version of the application (format version {state.Version}).";

        if (state.Version < 1)
            return $"Unknown format version {state.Version}.";

        if (string.IsNullOrWhiteSpace(state.Model))
            return "It does not say which model it belongs to.";

        if (state.Capital <= 0)
            return "The money at the start is not valid.";

        if (state.Restarts < 0)
            return "The number of earlier accounts is not valid.";

        if (state.Journal == null || state.Journal.Any(x => x == null || !Enum.IsDefined(x.Kind)))
            return "The journal is not valid.";

        return TradeSimulator.Validate(state.Account);
    }
}
