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
using System.Text.RegularExpressions;
using BAnalyzerCore.Prediction;
using BAnalyzerCore.Prediction.Search;

namespace RnnSearch;

/// <summary>
/// Command-line arguments of the form "--name value" or "--flag".
/// </summary>
internal sealed class Arguments
{
    /// <summary>Description of the arguments.</summary>
    public const string Help = """
        Searches for the hyper-parameters of an RNN that predicts the direction of the next candle.

        RnnSearch --symbol SOLUSDT --aux BTCUSDT --granularity 1h [options]
        RnnSearch --resume <file> [--data <folder>] [--threads <n>] [--no-download] [--no-model]

        What to predict
          --exchange <name>      Binance (default) or ByBit
          --symbol <coin>        coin to predict, e.g. SOLUSDT
          --aux <coin>           auxiliary coin; none by default
          --granularity <g>      1m, 15m, 1h, 4h, 1d ...
          --from <yyyy-mm-dd>    start of the history; since the listing of the coin by default
        What to compare with (the current settings, always a part of the search)
          --base-depth, --base-layers, --base-rate, --base-batch, --base-l2; the defaults of the app
        What to try (a single value fixes the parameter, "keep" keeps the current setting)
          --depth <a-b>          depth in candles; 4-48
          --units <a-b>          neurons in a hidden layer; 2-32
          --layers <n>           maximal number of hidden layers; 1
          --rate <a-b>           learning rate; 0.01-0.5
          --batch <a,b,..>       batch sizes; 32,64,128
          --l2 <a-b>             L2 regularization (a range also tries 0); 0.00001-0.01
          --features <list>      optional features to try switched on and off: taker,calendar
          --try-without-aux      also try the features without the auxiliary coin
        How thoroughly
          --candidates <n>       candidates of the first round; 36
          --second <n>           candidates that enter the second round; 12
          --refine <n>           new candidates near the best ones; 12
          --finalists <n>        candidates that enter the last round; 4
          --seeds <n>            trainings of a finalist per period; 3
          --final-seeds <n>      trainings of the winner for the verdict; 5
          --folds <n>            periods used for scoring; 3
          --epochs <n>           maximal number of epochs; 50
          --seed <n>             seed of the search; 1
          --raw                  score the raw probabilities instead of the corrected ones
        Other
          --threads <n>          parallel trainings; half of the logical processors by default
          --data <folder>        data folder of the app; RnnPredictorData next to the program by default
          --no-download          use only the cached candles
          --no-model             do not save the model of the winner

        Ctrl+C stops the search; continue it with --resume.
        """;

    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _unused;

    /// <summary>
    /// Constructor; throws <see cref="ArgumentException"/> if the arguments are malformed.
    /// </summary>
    public Arguments(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--"))
                throw new ArgumentException($"Unexpected argument \"{args[i]}\"");

            var hasValue = i + 1 < args.Length && !args[i + 1].StartsWith("--");
            _values[args[i][2..]] = hasValue ? args[++i] : "";
        }

        _unused = new HashSet<string>(_values.Keys, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Throws an exception if some of the given arguments have never been requested (e.g. because of a typo).
    /// </summary>
    public void CheckAllUsed()
    {
        if (_unused.Count > 0)
            throw new ArgumentException($"Unknown argument \"--{_unused.First()}\"");
    }

    /// <summary>
    /// Returns "true" if the given flag is present.
    /// </summary>
    public bool Has(string name)
    {
        _unused.Remove(name);
        return _values.ContainsKey(name);
    }

    /// <summary>
    /// Returns the given value or the default one.
    /// </summary>
    public string Get(string name, string defaultValue)
    {
        if (!Has(name))
            return defaultValue;

        return _values[name] is { Length: > 0 } value ? value : throw new ArgumentException($"--{name} needs a value");
    }

    /// <summary>
    /// Returns the given number or the default one.
    /// </summary>
    public T Get<T>(string name, T defaultValue) where T : struct, IParsable<T> =>
        Get(name, (string)null) is { } text ? Parse<T>(name, text) : defaultValue;

    /// <summary>
    /// Returns the given comma-separated numbers or the default ones ("null" for "keep").
    /// </summary>
    public T[] GetList<T>(string name, T[] defaultValue) where T : struct, IParsable<T> => Get(name, (string)null) switch
    {
        null => defaultValue,
        "keep" => null,
        var text => text.Split(',').Select(x => Parse<T>(name, x)).ToArray(),
    };

    /// <summary>
    /// Returns the ends of the given range "a-b" or the default ones ("null" for "keep").
    /// </summary>
    public (T Min, T Max)? GetRange<T>(string name, (T, T) defaultValue) where T : struct, IParsable<T>
    {
        var text = Get(name, (string)null);

        if (text is null or "keep")
            return text == null ? defaultValue : null;

        // The minus of an exponent (1e-5) does not separate the ends.
        var parts = Regex.Split(text, "(?<![eE])-");
        return parts.Length <= 2 ? (Parse<T>(name, parts[0]), Parse<T>(name, parts[^1]))
            : throw new ArgumentException($"--{name}: a range looks like 6-48");
    }

    private static T Parse<T>(string name, string text) where T : struct, IParsable<T>
    {
        // The parser would take a decimal comma for a separator of thousands: "0,05" would become 5.
        if (text.Contains(','))
            throw new ArgumentException($"--{name}: \"{text}\" is not valid; write decimals with a point, e.g. 0.05");

        return T.TryParse(text, CultureInfo.InvariantCulture, out var value) ? value
            : throw new ArgumentException($"--{name}: \"{text}\" is not valid");
    }

    /// <summary>
    /// Returns the command that continues the search stored in the given file in the same way.
    /// </summary>
    public string GetResumeCommand(string searchFile, string dataFolder)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataFolder));
        return $"RnnSearch --resume \"{Path.GetFullPath(searchFile)}\" --data \"{folder}\"" +
               string.Concat(new[] { "threads", "no-download", "no-model" }.Where(_values.ContainsKey).Select(x => $" --{x} {_values[x]}".TrimEnd()));
    }

    /// <summary>
    /// Returns the essential part of the message of the given exception.
    /// </summary>
    public static string GetMessage(Exception e) => e is ArgumentException ? e.Message.Split(" (Parameter ")[0] : e.Message;

    /// <summary>
    /// Returns the number of seconds in a granularity like "15m", "1h" or "1d".
    /// </summary>
    public int GetGranularitySeconds()
    {
        const string name = "granularity";
        var text = Get(name, "1h");
        var unit = text[^1] switch { 'm' => 60, 'h' => 3600, 'd' => 86400, 'w' => 7 * 86400, _ => 0 };
        return unit > 0 ? Parse<int>(name, text[..^1]) * unit : throw new ArgumentException($"--{name}: \"{text}\" is not valid");
    }

    /// <summary>
    /// Returns the current settings.
    /// </summary>
    public Candidate GetBaseline(FeatureSet features)
    {
        var defaults = new TrainingOptions();
        return new Candidate(Get("base-depth", PredictionConstants.DefaultDepth), features, defaults with
        {
            HiddenLayers = GetList("base-layers", defaults.HiddenLayers),
            LearningRate = Get("base-rate", defaults.LearningRate),
            BatchSize = Get("base-batch", defaults.BatchSize),
            L2 = Get("base-l2", defaults.L2),
            MaxEpochs = Get("epochs", defaults.MaxEpochs),
        });
    }

    /// <summary>
    /// Returns the space to search.
    /// </summary>
    public SearchSpace GetSpace(FeatureSet baseline)
    {
        var defaults = new SearchSpace();
        IntRange ToInt((int Min, int Max)? x) => x is { } r ? new IntRange(r.Min, r.Max) : null;
        RealRange ToReal((double Min, double Max)? x) => x is { } r ? new RealRange(r.Min, r.Max) : null;

        List<FeatureSet> features = [baseline];

        void Vary(FeatureSet feature) => features.AddRange(features.Select(x => x ^ feature).ToArray());

        foreach (var name in Get("features", "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            Vary(name switch
            {
                "taker" => FeatureSet.TakerImbalance,
                "calendar" => FeatureSet.Calendar,
                _ => throw new ArgumentException($"--features: \"{name}\" is not known"),
            });

        if (Has("try-without-aux") && baseline.HasFlag(FeatureSet.Auxiliary))
            Vary(FeatureSet.Auxiliary);

        return new SearchSpace
        {
            Depth = ToInt(GetRange("depth", (defaults.Depth.Min, defaults.Depth.Max))),
            LayerSize = ToInt(GetRange("units", (defaults.LayerSize.Min, defaults.LayerSize.Max))),
            MaxLayers = Get("layers", defaults.MaxLayers),
            LearningRate = ToReal(GetRange("rate", (defaults.LearningRate.Min, defaults.LearningRate.Max))),
            BatchSizes = GetList("batch", defaults.BatchSizes),
            L2 = ToReal(GetRange("l2", (defaults.L2.Min, defaults.L2.Max))),
            FeatureSets = features.Count > 1 ? features.ToArray() : null,
        };
    }

    /// <summary>
    /// Returns the options of the search.
    /// </summary>
    public SearchOptions GetOptions()
    {
        var defaults = new SearchOptions();
        return new SearchOptions
        {
            CandidateCount = Get("candidates", defaults.CandidateCount),
            SecondRoundCount = Get("second", defaults.SecondRoundCount),
            RefinementCount = Get("refine", defaults.RefinementCount),
            FinalistCount = Get("finalists", defaults.FinalistCount),
            SeedCount = Get("seeds", defaults.SeedCount),
            FinalSeedCount = Get("final-seeds", defaults.FinalSeedCount),
            FoldCount = Get("folds", defaults.FoldCount),
            Seed = Get("seed", defaults.Seed),
            ScoreCorrected = !Has("raw"),
        };
    }
}
