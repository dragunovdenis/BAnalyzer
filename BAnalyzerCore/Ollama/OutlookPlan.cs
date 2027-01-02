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

namespace BAnalyzerCore.Ollama;

/// <summary>
/// What the user has chosen for the regular run of outlooks.
/// </summary>
[DataContract]
public sealed class OutlookRunSettings
{
    /// <summary>
    /// The coins that are asked about until the user chooses others.
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultCoins = ["BTCUSDT", "ETHUSDT", "SOLUSDT"];

    /// <summary>
    /// The horizons that are asked about until the user chooses others.
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultHorizons = ["24 hours", "7 days"];

    /// <summary>
    /// The hour from which on the daily run starts until the user chooses another one.
    /// </summary>
    public const int DefaultHour = 9;

    /// <summary>
    /// The models that are asked; "null" if the user has not chosen any yet.
    /// </summary>
    [DataMember]
    public List<string> Models { get; set; }

    /// <summary>
    /// The trading pairs the models are asked about.
    /// </summary>
    [DataMember]
    public List<string> Coins { get; set; } = [.. DefaultCoins];

    /// <summary>
    /// The horizons the models are asked about, in words.
    /// </summary>
    [DataMember]
    public List<string> Horizons { get; set; } = [.. DefaultHorizons];

    /// <summary>
    /// "True" if the run starts by itself once a day.
    /// </summary>
    [DataMember]
    public bool IsDaily { get; set; }

    /// <summary>
    /// The hour of the day (local time) from which on the daily run starts.
    /// </summary>
    [DataMember]
    public int DailyHour { get; set; } = DefaultHour;

    /// <summary>
    /// The last day (local time) the daily run is done with, because it was finished or the user has stopped
    /// it; "null" if there is none.
    /// </summary>
    [DataMember]
    public DateTime? LastDailyRun { get; set; }
}

/// <summary>
/// A horizon the regular run asks about.
/// </summary>
/// <param name="Length">The length of time.</param>
/// <param name="Text">The horizon in words, e.g. "7 days".</param>
public sealed record OutlookHorizon(TimeSpan Length, string Text)
{
    /// <summary>
    /// The share of a horizon another one can differ by and still be the same. It makes twelve months, which
    /// count for 360 days, and a year one horizon: models use either word for the other.
    /// </summary>
    private const double Tolerance = 0.02;

    /// <summary>
    /// Returns "true" if the given length of time is that of the horizon.
    /// </summary>
    public bool Matches(TimeSpan length) => (length - Length).Duration() <= Length * Tolerance;

    /// <summary>
    /// Returns the horizon in words, which is how a list shows it.
    /// </summary>
    public override string ToString() => Text;
}

/// <summary>
/// A question of the regular run.
/// </summary>
/// <param name="Model">The model that is asked.</param>
/// <param name="Symbol">The trading pair it is asked about.</param>
/// <param name="Horizons">The horizons it is asked about.</param>
public sealed record OutlookQuestion(string Model, string Symbol, IReadOnlyList<OutlookHorizon> Horizons)
{
    /// <summary>
    /// The question as the model gets it.
    /// </summary>
    public string Text
    {
        get
        {
            var parts = Horizons.Select(x => $"over the next {x.Text}").ToArray();

            return $"What is your outlook for {Symbol} " + (parts.Length == 1
                ? parts[0] : string.Join(", ", parts[..^1]) + " and " + parts[^1]) + "?";
        }
    }
}

/// <summary>
/// What the regular run asks: every model about every coin over every horizon.
/// </summary>
/// <param name="Models">The models.</param>
/// <param name="Symbols">The trading pairs.</param>
/// <param name="Horizons">The horizons.</param>
public sealed record OutlookPlan(IReadOnlyList<string> Models, IReadOnlyList<string> Symbols,
    IReadOnlyList<OutlookHorizon> Horizons)
{
    /// <summary>
    /// The most coins and the most horizons a run can ask about.
    /// </summary>
    public const int MaxSymbols = 20, MaxHorizons = 4;

    /// <summary>
    /// The characters the entries of a list are separated by.
    /// </summary>
    private static readonly char[] Separators = [',', ';', '\n', '\r'];

    /// <summary>
    /// Creates the plan for the given choices, or returns "null" and what is wrong with them.
    /// </summary>
    /// <param name="models">The models.</param>
    /// <param name="coins">The coins, separated by commas: trading pairs, or coins that are traded for USDT.</param>
    /// <param name="horizons">The horizons, separated by commas.</param>
    /// <param name="listed">The trading pairs of the exchange; "null" if the coins are known to be pairs.</param>
    /// <param name="problem">Gets what is wrong, or "null".</param>
    public static OutlookPlan TryCreate(IEnumerable<string> models, string coins, string horizons,
        IReadOnlyCollection<string> listed, out string problem)
    {
        var chosenModels = (models ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToArray();

        if (chosenModels.Length == 0)
            return Fail("Choose at least one model.", out problem);

        var symbols = new List<string>();

        foreach (var coin in Split(coins))
        {
            var symbol = coin.ToUpperInvariant();

            if (listed != null && !listed.Contains(symbol))
            {
                if (!listed.Contains(symbol + "USDT"))
                    return Fail($"\"{coin}\" is not traded on Binance.", out problem);

                symbol += "USDT";
            }

            if (!symbols.Contains(symbol))
                symbols.Add(symbol);
        }

        if (symbols.Count is 0 or > MaxSymbols)
            return Fail(symbols.Count == 0 ? "Enter at least one coin." : $"Enter {MaxSymbols} coins at most.",
                out problem);

        var lengths = new List<OutlookHorizon>();

        foreach (var horizon in Split(horizons))
        {
            if (!VerdictFormat.TryParseHorizon(horizon, out var length, out var text))
                return Fail($"\"{horizon}\" is not a horizon from 5 minutes to a year, such as 30 minutes, " +
                            "24 hours, 7 days or 1 month.", out problem);

            if (!lengths.Any(x => x.Matches(length)))
                lengths.Add(new OutlookHorizon(length, text));
        }

        if (lengths.Count is 0 or > MaxHorizons)
            return Fail(lengths.Count == 0 ? "Enter at least one horizon." : $"Enter {MaxHorizons} horizons at most.",
                out problem);

        problem = null;
        return new OutlookPlan(chosenModels, symbols, lengths);
    }

    /// <summary>
    /// Creates the plan for the given settings, or returns "null" and what is wrong with them.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="problem">Gets what is wrong, or "null".</param>
    public static OutlookPlan TryCreate(OutlookRunSettings settings, out string problem)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return TryCreate(settings.Models, string.Join(",", settings.Coins ?? []),
            string.Join(",", settings.Horizons ?? []), null, out problem);
    }

    /// <summary>
    /// Returns the questions of the plan that the run of the given day has not asked yet: a model is asked
    /// about a coin over a horizon once a day. So a run that was interrupted goes on where it stopped, and
    /// the models are compared by equally many outlooks, however often the run is started.
    /// </summary>
    /// <param name="records">The recorded outlooks.</param>
    /// <param name="day">The day (local time).</param>
    /// <returns>The questions, those of a model one after the other, so that it is loaded once.</returns>
    public IReadOnlyList<OutlookQuestion> GetOpenQuestions(IReadOnlyList<VerdictRecord> records, DateTime day)
    {
        ArgumentNullException.ThrowIfNull(records);

        var answered = records.Where(x => x.RegularDay?.Date == day.Date)
            .ToLookup(x => (x.Model, x.Symbol), x => x.Horizon);

        return (from model in Models
            from symbol in Symbols
            let open = Horizons.Where(x => !answered[(model, symbol)].Any(x.Matches)).ToArray()
            where open.Length > 0
            select new OutlookQuestion(model, symbol, open)).ToArray();
    }

    /// <summary>
    /// Returns the entries of the given list.
    /// </summary>
    private static string[] Split(string list) => (list ?? string.Empty).Split(Separators,
        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// Returns "null" with the given problem.
    /// </summary>
    private static OutlookPlan Fail(string text, out string problem)
    {
        problem = text;
        return null;
    }
}
