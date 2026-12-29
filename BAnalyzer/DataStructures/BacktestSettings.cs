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
    /// The probability of "up" last entered, above which a network holds the coin.
    /// </summary>
    [DataMember]
    public decimal ModelThreshold { get; set; } = (decimal)BAnalyzerCore.Backtest.BacktestRunner.DefaultModelThreshold;
}
