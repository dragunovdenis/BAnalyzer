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

namespace BAnalyzerCore.Bots;

/// <summary>
/// What a bot is: the preset it was made from and the values of the parameters of that preset.
/// Plain data, so that it can be stored with the settings.
/// </summary>
[DataContract(Name = "BotDefinition", Namespace = XmlNamespace)]
public sealed class BotDefinition
{
    /// <summary>
    /// XML namespace of the stored data.
    /// </summary>
    public const string XmlNamespace = "BAnalyzer.Bots";

    /// <summary>
    /// Identifier of the preset (see <see cref="BotPreset.Id"/>).
    /// </summary>
    [DataMember(Order = 0)]
    public string PresetId { get; set; }

    /// <summary>
    /// The values of the parameters by their keys, written independently of the culture.
    /// A parameter without a value has its default.
    /// </summary>
    [DataMember(Order = 1)]
    public Dictionary<string, string> Values { get; set; } = new();

    /// <summary>
    /// Returns the value of the parameter with the given key, or "null" if it has none.
    /// </summary>
    public string GetValue(string key) => key != null && Values != null && Values.TryGetValue(key, out var value)
        ? value : null;

    /// <summary>
    /// Sets the value of the parameter with the given key.
    /// </summary>
    public void SetValue(string key, string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        Values ??= new Dictionary<string, string>();
        Values[key] = value;
    }

    /// <summary>
    /// Returns an independent copy.
    /// </summary>
    public BotDefinition Clone() => new()
    {
        PresetId = PresetId,
        Values = Values != null ? new Dictionary<string, string>(Values) : new Dictionary<string, string>(),
    };

    /// <summary>
    /// Returns "true" if the given definition is of the same preset and has the same values.
    /// </summary>
    public bool IsSameAs(BotDefinition other) => other != null && PresetId == other.PresetId &&
        Sorted(Values).SequenceEqual(Sorted(other.Values));

    /// <summary>
    /// Returns the given values in the order of their keys.
    /// </summary>
    private static IEnumerable<KeyValuePair<string, string>> Sorted(Dictionary<string, string> values) =>
        (values ?? new Dictionary<string, string>()).OrderBy(x => x.Key, StringComparer.Ordinal);
}

/// <summary>
/// The kind of the value of a parameter of a bot.
/// </summary>
public enum BotParameterKind
{
    /// <summary>
    /// A whole number.
    /// </summary>
    Integer = 0,

    /// <summary>
    /// A number with decimals.
    /// </summary>
    Number = 1,

    /// <summary>
    /// A neural network trained with RnnPredictor; the value is the name of its file.
    /// </summary>
    Network = 2,

    /// <summary>
    /// One of a few given choices; the value is the key of the choice.
    /// </summary>
    Choice = 3,
}

/// <summary>
/// One of the choices of a parameter.
/// </summary>
/// <param name="Key">The value that is stored for the choice; it must never change.</param>
/// <param name="Label">What the choice is called in the list.</param>
public sealed record BotChoice(string Key, string Label);

/// <summary>
/// Explanation of a parameter of a bot, shown by its "?" button.
/// </summary>
/// <param name="Meaning">What the parameter is and what the bot does with it.</param>
/// <param name="HowToChoose">What a smaller and a larger value do, and what to keep in mind when choosing.</param>
/// <param name="Typical">The values that are commonly used, or "null".</param>
public sealed record BotParameterHelp(string Meaning, string HowToChoose, string Typical = null);

/// <summary>
/// Description of a parameter of a bot: enough to build its input, to check its value and to explain it.
/// </summary>
public sealed record BotParameter
{
    /// <summary>
    /// The key the value is stored under.
    /// </summary>
    public string Key { get; private init; }

    /// <summary>
    /// The label of the input.
    /// </summary>
    public string Label { get; private init; }

    /// <summary>
    /// The kind of the value.
    /// </summary>
    public BotParameterKind Kind { get; private init; }

    /// <summary>
    /// The value a new bot has (empty if the user has to choose one).
    /// </summary>
    public string Default { get; private init; } = string.Empty;

    /// <summary>
    /// The smallest allowed value (numbers only).
    /// </summary>
    public decimal Min { get; private init; }

    /// <summary>
    /// The largest allowed value (numbers only).
    /// </summary>
    public decimal Max { get; private init; }

    /// <summary>
    /// The number of decimals of the value (0 for whole numbers).
    /// </summary>
    public int Decimals { get; private init; }

    /// <summary>
    /// The choices (for a choice only).
    /// </summary>
    public IReadOnlyList<BotChoice> Choices { get; private init; } = [];

    /// <summary>
    /// What is said about the allowed values instead of the range, or "null": for a number whose limits
    /// depend on other parameters.
    /// </summary>
    public string AllowedNote { get; private init; }

    /// <summary>
    /// Tells whether a bot with the given values has this parameter, or "null" if every bot of the preset
    /// has it. A parameter a bot does not have is neither shown nor checked.
    /// </summary>
    public Func<BotDefinition, bool> Condition { get; private init; }

    /// <summary>
    /// The explanation.
    /// </summary>
    public BotParameterHelp Help { get; private init; }

    /// <summary>
    /// "True" if a search for the best values of the parameters of a bot may change this one: a number,
    /// unless it decides which other parameters the bot has.
    /// </summary>
    public bool IsSearched { get; private init; }

    /// <summary>
    /// "True" for a number of candles an indicator looks back over. A search tries such a parameter on a
    /// logarithmic scale and not beyond a part of the candles it is tuned on.
    /// </summary>
    public bool IsPeriod { get; private init; }

    /// <summary>
    /// Describes a parameter that is a whole number.
    /// </summary>
    public static BotParameter Integer(string key, string label, int defaultValue, int min, int max,
        BotParameterHelp help) => new()
    {
        Key = key, Label = label, Kind = BotParameterKind.Integer, Min = min, Max = max, Help = help,
        Default = Format(defaultValue, 0), IsSearched = true,
    };

    /// <summary>
    /// Describes a parameter that is a number with the given number of decimals.
    /// </summary>
    public static BotParameter Number(string key, string label, decimal defaultValue, decimal min, decimal max,
        int decimals, BotParameterHelp help) => new()
    {
        Key = key, Label = label, Kind = BotParameterKind.Number, Min = min, Max = max, Decimals = decimals,
        Help = help, Default = Format(defaultValue, decimals), IsSearched = true,
    };

    /// <summary>
    /// Describes a parameter that is a network.
    /// </summary>
    public static BotParameter Network(string key, string label, BotParameterHelp help) =>
        new() { Key = key, Label = label, Kind = BotParameterKind.Network, Help = help };

    /// <summary>
    /// Describes a parameter that is one of the given choices.
    /// </summary>
    public static BotParameter Choice(string key, string label, string defaultKey, IReadOnlyList<BotChoice> choices,
        BotParameterHelp help)
    {
        ArgumentNullException.ThrowIfNull(choices);

        if (choices.All(x => x.Key != defaultKey))
            throw new ArgumentException("The default must be one of the choices.", nameof(defaultKey));

        return new BotParameter
        {
            Key = key, Label = label, Kind = BotParameterKind.Choice, Choices = choices.ToArray(), Help = help,
            Default = defaultKey,
        };
    }

    /// <summary>
    /// Returns this parameter as one that only the bots have for which the given condition holds.
    /// </summary>
    public BotParameter When(Func<BotDefinition, bool> condition) =>
        this with { Condition = condition ?? throw new ArgumentNullException(nameof(condition)) };

    /// <summary>
    /// Returns this parameter with the given note on its allowed values in place of its range.
    /// </summary>
    public BotParameter WithAllowedNote(string note) => this with { AllowedNote = note };

    /// <summary>
    /// Returns this parameter marked as a number of candles an indicator looks back over.
    /// </summary>
    public BotParameter AsPeriod() => this with { IsPeriod = true };

    /// <summary>
    /// Returns this parameter marked as one a search for the best values must not change.
    /// </summary>
    public BotParameter NotSearched() => this with { IsSearched = false };

    /// <summary>
    /// Returns "true" if a bot with the given values has this parameter.
    /// </summary>
    public bool AppliesTo(BotDefinition definition) => Condition == null || Condition(definition);

    /// <summary>
    /// Returns the label of the choice with the given key, or the key itself if there is no such choice.
    /// </summary>
    public string GetChoiceLabel(string key) => Choices.FirstOrDefault(x => x.Key == (key ?? Default))?.Label ?? key;

    /// <summary>
    /// "True" if the value is a number.
    /// </summary>
    public bool IsNumeric => Kind is BotParameterKind.Integer or BotParameterKind.Number;

    /// <summary>
    /// Writes a number the way the values are stored and shown: independently of the culture,
    /// with as many decimals as it needs up to the given number.
    /// </summary>
    public static string Format(decimal value, int decimals) =>
        decimal.Round(value, Math.Clamp(decimals, 0, 10)).ToString("0.##########", CultureInfo.InvariantCulture);

    /// <summary>
    /// Describes the allowed values, e.g. "2 to 500".
    /// </summary>
    public string DescribeRange() => IsNumeric ? $"{Format(Min, Decimals)} to {Format(Max, Decimals)}" : string.Empty;

    /// <summary>
    /// Reads the given stored value (the default if it is "null") as a number; returns "false" if it is not one.
    /// </summary>
    public bool TryGetNumber(string value, out decimal number) => decimal.TryParse(value ?? Default,
        NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number);

    /// <summary>
    /// Returns what is wrong with the given stored value (the default is taken for "null"), or "null" if nothing is.
    /// </summary>
    public string GetProblem(string value)
    {
        value ??= Default;

        if (Kind == BotParameterKind.Network)
            return string.IsNullOrWhiteSpace(value) ? $"{Label}: select a network." : null;

        if (Kind == BotParameterKind.Choice)
            return Choices.Any(x => x.Key == value) ? null : $"{Label}: select one of the choices.";

        if (!TryGetNumber(value, out var number))
            return $"{Label}: enter a number from {DescribeRange()}.";

        if (Kind == BotParameterKind.Integer && number != decimal.Truncate(number))
            return $"{Label}: enter a whole number from {DescribeRange()}.";

        if (decimal.Round(number, Decimals) != number)
            return $"{Label}: no more than {Decimals} decimals, please.";

        return number < Min || number > Max ? $"{Label}: the value must be from {DescribeRange()}." : null;
    }
}
