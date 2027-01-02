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
using System.Text;
using BAnalyzerCore.TradeSim;

namespace BAnalyzerCore.Ollama;

/// <summary>
/// Shows a model its own simulated account.
/// </summary>
/// <param name="desk">Gives access to the account.</param>
public sealed class AccountTool(ITradingDesk desk) : ITool
{
    /// <summary>
    /// Name of the tool exposed to the models.
    /// </summary>
    public const string ToolName = "get_simulated_account";

    /// <inheritdoc/>
    public ToolDefinition GetDefinition() => desk.Mode == TradingMode.Off ? null : new ToolDefinition(ToolName,
        "Returns your own simulated trading account: the free USDT, every coin it holds with its current value and " +
        "what it has cost, the total value, the return since the account was opened, your latest trades and how much " +
        "can be bought now. The money is pretend money. It is your account, not that of the user. Call it before " +
        $"you place an order with \"{OrderTool.ToolName}\", and when the user asks how your account is doing.", []);

    /// <inheritdoc/>
    public async Task<ToolCallResult> ExecuteAsync(ToolCall call, ToolBudget budget, CancellationToken ct)
    {
        var (account, problem) = await desk.GetAccountAsync(ct).ConfigureAwait(false);

        if (account == null)
            return ToolCallResult.Failure(problem, "Simulated account: not available");

        // The trades are what can be left out if there is no room for everything.
        var content = Render(account, desk.Rules, account.Trades.Count);

        var trades = account.Trades.Count;

        while (trades > 0 && !budget.Fits(content))
            content = Render(account, desk.Rules, --trades);

        return new ToolCallResult(content, "Simulated account of the model", true, trades < account.Trades.Count);
    }

    /// <summary>
    /// Renders the given account with the given number of its latest trades.
    /// </summary>
    private static string Render(ModelAccountView account, TradingRules rules, int tradeCount)
    {
        var builder = new StringBuilder();
        var valuation = account.Valuation;

        builder.AppendLine($"Your simulated account (pretend money), opened on {FormatTime(account.CreatedUtc)} UTC " +
                           $"with {FormatMoney(account.Capital)} USDT.");
        builder.AppendLine($"Free USDT: {FormatMoney(valuation.Cash)}");
        builder.AppendLine($"Total value, USDT: {FormatMoney(valuation.Total)}" +
                           (valuation.IsComplete ? string.Empty
                               : " (without the coins that have no price at the moment)"));

        if (account.Return is { } result)
            builder.AppendLine($"Return since it was opened: {FormatPercent(result, "+0.00;-0.00;0.00")}");

        if (account.Holdings.Count == 0)
            builder.AppendLine("Coins: none");
        else
        {
            builder.AppendLine("Coins (coin | amount | average purchase price | current price | value, USDT | " +
                               "share of the account | most that can be added, % of the free USDT):");

            foreach (var holding in account.Holdings)
                builder.AppendLine(string.Join(" | ", holding.Asset, TradeSimulator.Format(holding.Amount),
                    FormatPrice(holding.AveragePrice), FormatPrice(holding.Price),
                    holding.Value is { } value ? FormatMoney(value) : "unknown",
                    holding.Value is { } part && valuation.Total > 0
                        ? FormatPercent(part / valuation.Total) : "unknown",
                    holding.Value != null
                        ? ModelAccount.GetMaxPurchase(holding.Asset, valuation, rules).Percent : "unknown"));
        }

        var (percent, rule) = ModelAccount.GetMaxPurchase(null, valuation, rules);
        builder.AppendLine(percent > 0
            ? $"A coin you do not hold yet can be bought for at most {percent} % of the free USDT now."
            : $"No other coin can be bought now, because {rule}.");

        if (account.TradeCount == 0)
            builder.AppendLine("Trades: none yet");
        else
        {
            builder.AppendLine($"Trades so far: {account.TradeCount}. The latest {tradeCount}, the newest first " +
                               "(time, UTC | side | coin | amount | price | USDT):");

            foreach (var trade in account.Trades.Take(tradeCount))
                builder.AppendLine(string.Join(" | ", FormatTime(trade.TimeUtc),
                    trade.Side == TradeSide.Buy ? "buy" : "sell", trade.Asset, TradeSimulator.Format(trade.CoinAmount),
                    FormatPrice(trade.Price), FormatMoney(trade.QuoteAmount)));
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>
    /// Formats the given amount of USDT.
    /// </summary>
    internal static string FormatMoney(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>
    /// Formats the given price: eight significant digits are enough for an average.
    /// </summary>
    internal static string FormatPrice(decimal? price) =>
        price is { } value ? Utils.NumberFormatter.FormatSignificant((double)value, 8) : "unknown";

    /// <summary>
    /// Formats the given fraction as a percentage.
    /// </summary>
    internal static string FormatPercent(decimal fraction, string format = "0.0") =>
        (fraction * 100).ToString(format, CultureInfo.InvariantCulture) + " %";

    /// <summary>
    /// Formats the given time.
    /// </summary>
    private static string FormatTime(DateTime time) =>
        time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
