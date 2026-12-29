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
using BAnalyzerCore.Bots;

namespace BAnalyzer.DataStructures;

/// <summary>
/// UI preferences of the backtester: the choices the user made last time.
/// </summary>
[DataContract]
public class BacktestSettings
{
    /// <summary>
    /// The default symbol.
    /// </summary>
    public const string DefaultSymbol = "BTCUSDT";

    /// <summary>
    /// The share of the period that is set aside for checking by default, in percent.
    /// </summary>
    public const int DefaultCheckPercent = 30;

    /// <summary>
    /// The exchange last selected.
    /// </summary>
    [DataMember]
    public ExchangeId Exchange { get; set; } = ExchangeId.Binance;

    /// <summary>
    /// The symbol last selected.
    /// </summary>
    [DataMember]
    public string Symbol { get; set; } = DefaultSymbol;

    /// <summary>
    /// The size of the candles last selected, in seconds.
    /// </summary>
    [DataMember]
    public int GranularitySeconds { get; set; } = 24 * 60 * 60;

    /// <summary>
    /// The first day of the period last tested ("yyyy-MM-dd"), or an empty text for the default.
    /// </summary>
    [DataMember]
    public string From { get; set; } = string.Empty;

    /// <summary>
    /// The fee last entered, in percent.
    /// </summary>
    [DataMember]
    public decimal FeePercent { get; set; } = 0.1m;

    /// <summary>
    /// The share of the period last set aside for checking, in percent (0 = the period is not split).
    /// </summary>
    [DataMember]
    public int CheckPercent { get; set; } = DefaultCheckPercent;

    /// <summary>
    /// The bots last tested, in the order of the list; "null" for the default ones.
    /// </summary>
    [DataMember]
    public List<BotDefinition> Bots { get; set; }

    /// <summary>
    /// Gives the members that settings written by an earlier version do not have their default values:
    /// the serializer does not run the initializers above.
    /// </summary>
    [OnDeserializing]
    private void OnDeserializing(StreamingContext context)
    {
        FeePercent = 0.1m;
        CheckPercent = DefaultCheckPercent;
    }
}
