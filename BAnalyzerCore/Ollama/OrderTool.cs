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
using System.Text.Json;
using BAnalyzerCore.TradeSim;

namespace BAnalyzerCore.Ollama;

/// <summary>
/// Lets a model buy and sell in its own simulated account.
/// </summary>
/// <param name="desk">Gives access to the account.</param>
public sealed class OrderTool(ITradingDesk desk) : ITool
{
    /// <summary>
    /// Name of the tool exposed to the models.
    /// </summary>
    public const string ToolName = "place_simulated_order";

    /// <summary>
    /// The room (in tokens) the answer needs at most. It is made sure of before the order is executed: a model
    /// that is told its answer did not fit would take the order for a failed one.
    /// </summary>
    internal const int MaxAnswerTokens = 600;

    /// <summary>
    /// Names of the parameters, except for the trading pair.
    /// </summary>
    private const string SideName = "side", PercentName = "percent", ReasonName = "reason";

    /// <summary>
    /// The values of the side.
    /// </summary>
    private const string Buy = "buy", Sell = "sell";

    /// <inheritdoc/>
    public ToolDefinition GetDefinition()
    {
        if (desk.Mode == TradingMode.Off)
            return null;

        var rules = desk.Rules;

        return new ToolDefinition(ToolName,
            "Buys or sells a coin in your own simulated trading account at the current market price. It is pretend " +
            "money: no real order is placed and nobody can gain or lose anything, so using it is no investment " +
            "advice. Call it only if the user asks you to trade or to manage your account. Never call it when the " +
            "user only asks for an analysis, an outlook or an opinion. Look at the account with " +
            $"\"{AccountTool.ToolName}\" and at the market first. To leave the account as it is can be the best " +
            "decision: then do not call it, and say why. Only what the account holds can be sold; there is no " +
            "credit. " +
            $"Limits: a purchase may be at most {AccountTool.FormatPercent(rules.MaxPurchaseShare, "0.##")} of the " +
            $"value of the account, one coin at most {AccountTool.FormatPercent(rules.MaxCoinShare, "0.##")}, an " +
            $"order at least {TradeSimulator.Format(rules.MinOrder)} USDT, and there can be one order per coin and " +
            $"{rules.MaxOrdersPerAnswer} orders in one answer. " +
            (desk.Mode == TradingMode.AskUser
                ? "The program shows every order to the user, who confirms or declines it there before it is " +
                  "executed: call the tool without asking for a confirmation in your answer. "
                : "The order is executed at once. ") +
            "The result says what was really done: report to the user only that.",
            [
                ToolArguments.SymbolParameter("buy or sell; it must end with USDT"),
                new ToolParameter(SideName, "string", "Whether to buy or to sell.", [Buy, Sell]),
                new ToolParameter(PercentName, "integer", "How much, as a whole number from 1 to 100. For \"buy\" " +
                    "it is the percentage of the free USDT to spend, for \"sell\" the percentage of the held coins " +
                    "to sell."),
                new ToolParameter(ReasonName, "string", "Why you place this order, in one or two sentences."),
            ]);
    }

    /// <inheritdoc/>
    public async Task<ToolCallResult> ExecuteAsync(ToolCall call, ToolBudget budget, CancellationToken ct)
    {
        const string request = "Simulated order";

        if (!ToolArguments.TryReadSymbol(call.Arguments, request, out var symbol, out var failure))
            return failure;

        var side = ToolArguments.ReadString(call.Arguments, SideName)?.Trim().ToLowerInvariant();

        if (side is not (Buy or Sell))
            return Refuse($"The {SideName} argument must be \"{Buy}\" or \"{Sell}\".", "without a side");

        if (ReadPercent(call.Arguments) is not { } percent)
            return Refuse($"The {PercentName} argument must be a whole number from 1 to 100, for example 25 for a " +
                          "quarter.", "without a percentage");

        var reason = ToolArguments.ReadString(call.Arguments, ReasonName);

        if (string.IsNullOrWhiteSpace(reason))
            return Refuse($"The {ReasonName} argument is missing.", "without a reason");

        if (budget.MaxTokens < MaxAnswerTokens)
            return Refuse("There is no room left in the context for the result of an order.", "without room for it");

        var outcome = await desk.PlaceOrderAsync(symbol, side == Buy ? TradeSide.Buy : TradeSide.Sell, percent,
            reason, ct).ConfigureAwait(false);

        if (outcome.Trade is not { } trade)
            return ToolCallResult.Failure($"The order was not executed. {outcome.Problem}",
                $"Simulated order not executed: {side} {symbol}, {percent} %");

        var done = $"{(trade.Side == TradeSide.Buy ? "Bought" : "Sold")} " +
                   $"{TradeSimulator.Format(trade.CoinAmount)} {trade.Asset} for " +
                   $"{AccountTool.FormatMoney(trade.QuoteAmount)} USDT at {AccountTool.FormatPrice(trade.Price)}";
        var (valuation, holdings) = (outcome.Account.Valuation, outcome.Account.Holdings);
        var left = holdings.FirstOrDefault(x => x.Asset == trade.Asset)?.Amount ?? 0;

        return new ToolCallResult(
            $"Executed. {done}; fee: {TradeSimulator.Format(trade.Fee)} {trade.FeeAsset}. The account now has " +
            $"{AccountTool.FormatMoney(valuation.Cash)} free USDT and {TradeSimulator.Format(left)} {trade.Asset}; " +
            $"its total value is {AccountTool.FormatMoney(valuation.Total)} USDT.",
            $"Simulated order executed: {done}", true);

        ToolCallResult Refuse(string problem, string summary) =>
            ToolCallResult.Failure($"{problem} Nothing was done.", $"{request} for {symbol} {summary}");
    }

    /// <summary>
    /// Reads the percentage; returns "null" if it is missing or not a whole number from 1 to 100. A fraction is not
    /// accepted: 0.25 could be meant as a quarter or as a quarter of a percent.
    /// </summary>
    private static int? ReadPercent(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty(PercentName, out var property))
            return null;

        var text = property.ValueKind switch
        {
            JsonValueKind.Number => property.GetRawText(),
            JsonValueKind.String => property.GetString()?.Trim().TrimEnd('%'),
            _ => null,
        };

        return decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
               value is >= 1 and <= 100 && value == decimal.Truncate(value) ? (int)value : null;
    }
}
