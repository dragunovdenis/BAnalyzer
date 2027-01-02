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
using BAnalyzerCore.TradeSim;

namespace BAnalyzerCore.Ollama;

/// <summary>
/// What the user has chosen for the simulated trading of the models.
/// </summary>
[DataContract]
public sealed class TradingSettings
{
    /// <summary>
    /// Constructor.
    /// </summary>
    public TradingSettings() => SetRules(new TradingRules());

    /// <summary>
    /// Whether the models can trade.
    /// </summary>
    [DataMember]
    public TradingMode Mode { get; set; }

    /// <summary>
    /// The money (USDT) a new account gets.
    /// </summary>
    [DataMember]
    private decimal Capital { get; set; }

    /// <summary>
    /// The largest purchase, as a fraction of the value of the account.
    /// </summary>
    [DataMember]
    private decimal MaxPurchaseShare { get; set; }

    /// <summary>
    /// The largest share of one coin, as a fraction of the value of the account.
    /// </summary>
    [DataMember]
    private decimal MaxCoinShare { get; set; }

    /// <summary>
    /// The smallest value (USDT) of an order.
    /// </summary>
    [DataMember]
    private decimal MinOrder { get; set; }

    /// <summary>
    /// The largest number of orders in one answer.
    /// </summary>
    [DataMember]
    private int MaxOrdersPerAnswer { get; set; }

    /// <summary>
    /// Returns what the models are allowed to do; the default rules if the stored ones can't be used.
    /// </summary>
    public TradingRules GetRules()
    {
        var rules = new TradingRules
        {
            Capital = Capital, MaxPurchaseShare = MaxPurchaseShare, MaxCoinShare = MaxCoinShare, MinOrder = MinOrder,
            MaxOrdersPerAnswer = MaxOrdersPerAnswer,
        };

        return TradingRules.Validate(rules) == null ? rules : new TradingRules();
    }

    /// <summary>
    /// Changes what the models are allowed to do.
    /// </summary>
    /// <exception cref="ArgumentException">If the rules are not valid.</exception>
    public void SetRules(TradingRules rules)
    {
        if (TradingRules.Validate(rules) is { } problem)
            throw new ArgumentException(problem, nameof(rules));

        (Capital, MaxPurchaseShare, MaxCoinShare, MinOrder, MaxOrdersPerAnswer) =
            (rules.Capital, rules.MaxPurchaseShare, rules.MaxCoinShare, rules.MinOrder, rules.MaxOrdersPerAnswer);
    }
}
