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

using System.IO;
using System.Runtime.Serialization;
using System.Xml;
using BAnalyzer.DataStructures;
using BAnalyzerCore.Prediction;
using BAnalyzerCore.Prediction.Search;
using BAnalyzerCore.Utils;

namespace RnnPredictor.DataStructures;

/// <summary>
/// How thorough a hyper-parameter search is.
/// </summary>
public enum SearchEffort
{
    Quick,
    Normal,
    Thorough,
}

/// <summary>
/// Persistent settings of the application.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed class RnnPredictorSettings
{
    /// <summary>Selected exchange.</summary>
    [DataMember] public ExchangeId Exchange { get; set; }

    /// <summary>Selected symbol.</summary>
    [DataMember] public string Symbol { get; set; }

    /// <summary>Selected auxiliary coin ("null" if none).</summary>
    [DataMember] public string AuxiliarySymbol { get; set; }

    /// <summary>Selected granularity (in seconds).</summary>
    [DataMember] public int GranularitySeconds { get; set; }

    /// <summary>Dark/light theme.</summary>
    [DataMember] public bool DarkMode { get; set; }

    /// <summary>"True" if the history starts at <see cref="SinceDate"/>, otherwise it is the last <see cref="HistoryCandles"/> candles.</summary>
    [DataMember] public bool UseSinceDate { get; set; }

    /// <summary>Length of the history in candles.</summary>
    [DataMember] public int HistoryCandles { get; set; }

    /// <summary>Start of the history (UTC).</summary>
    [DataMember] public DateTime SinceDate { get; set; }

    /// <summary>Depth of the windows.</summary>
    [DataMember] public int Depth { get; set; }

    /// <summary>Tie threshold of the labels.</summary>
    [DataMember] public double TieThreshold { get; set; }

    /// <summary>Share of the training samples.</summary>
    [DataMember] public double TrainFraction { get; set; }

    /// <summary>Share of the validation samples.</summary>
    [DataMember] public double ValidationFraction { get; set; }

    /// <summary>Features fed to the net.</summary>
    [DataMember] public FeatureSet FeatureSet { get; set; }

    /// <summary>Training hyper-parameters.</summary>
    [DataMember] public TrainingOptions Training { get; set; }

    /// <summary>Space of the hyper-parameter search (without the feature sets, which depend on the coin).</summary>
    [DataMember] public SearchSpace SearchSpace { get; set; }

    /// <summary>Optional features the hyper-parameter search switches on and off.</summary>
    [DataMember] public FeatureSet SearchFeatures { get; set; }

    /// <summary>How thorough the hyper-parameter search is.</summary>
    [DataMember] public SearchEffort SearchEffort { get; set; }

    /// <summary>Number of parallel trainings of the hyper-parameter search.</summary>
    [DataMember] public int SearchThreads { get; set; }

    /// <summary>Width of the main window.</summary>
    [DataMember] public double WindowWidth { get; set; }

    /// <summary>Height of the main window.</summary>
    [DataMember] public double WindowHeight { get; set; }

    /// <summary>"True" if the main window is maximized.</summary>
    [DataMember] public bool WindowMaximized { get; set; }

    /// <summary>
    /// Constructor.
    /// </summary>
    public RnnPredictorSettings() => SetDefaults();

    /// <summary>
    /// The serializer does not call constructors; members missing in the file keep these defaults.
    /// </summary>
    [OnDeserializing]
    private void OnDeserializing(StreamingContext context) => SetDefaults();

    private void SetDefaults()
    {
        Exchange = ExchangeId.Binance;
        Symbol = "BTCUSDT";
        AuxiliarySymbol = null;
        GranularitySeconds = 3600;
        DarkMode = true;
        UseSinceDate = false;
        HistoryCandles = 200_000;
        SinceDate = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Depth = PredictionConstants.DefaultDepth;
        TieThreshold = 0;
        TrainFraction = 0.7;
        ValidationFraction = 0.15;
        FeatureSet = FeatureSet.Core;
        Training = new TrainingOptions();
        SearchSpace = new SearchSpace();
        SearchFeatures = FeatureSet.TakerImbalance | FeatureSet.Calendar;
        SearchEffort = SearchEffort.Normal;
        SearchThreads = Math.Max(1, Environment.ProcessorCount / 2);
        WindowWidth = 1150;
        WindowHeight = 800;
        WindowMaximized = false;
    }

    /// <summary>
    /// Replaces inconsistent values with the defaults.
    /// </summary>
    private void Sanitize()
    {
        var defaults = new RnnPredictorSettings();

        if (Exchange == ExchangeId.None)
            Exchange = defaults.Exchange;

        if (string.IsNullOrWhiteSpace(Symbol))
            Symbol = defaults.Symbol;

        if (string.IsNullOrWhiteSpace(AuxiliarySymbol) || AuxiliarySymbol == Symbol)
            AuxiliarySymbol = null;

        // The auxiliary features are defined by the auxiliary coin, not by the feature choice.
        FeatureSet &= ~FeatureSet.Auxiliary;

        if (HistoryCandles <= 0)
            HistoryCandles = defaults.HistoryCandles;

        SinceDate = DateTime.SpecifyKind(SinceDate, DateTimeKind.Utc);

        try
        {
            new DatasetOptions(Depth, TieThreshold, TrainFraction, ValidationFraction).Validate();
        }
        catch (ArgumentException)
        {
            (Depth, TieThreshold, TrainFraction, ValidationFraction) =
                (defaults.Depth, defaults.TieThreshold, defaults.TrainFraction, defaults.ValidationFraction);
        }

        try
        {
            if (Training == null)
                throw new ArgumentException("No training options");

            Training.Validate();
        }
        catch (ArgumentException)
        {
            Training = defaults.Training;
        }

        try
        {
            if (SearchSpace?.Depth == null || SearchSpace.LayerSize == null || SearchSpace.LearningRate == null ||
                SearchSpace.BatchSizes == null || SearchSpace.L2 == null)
                throw new ArgumentException("Incomplete search space");

            SearchSpace.Validate();
        }
        catch (ArgumentException)
        {
            SearchSpace = defaults.SearchSpace;
        }

        if (!Enum.IsDefined(SearchEffort))
            SearchEffort = defaults.SearchEffort;

        if (SearchThreads < 1 || SearchThreads > Environment.ProcessorCount)
            SearchThreads = defaults.SearchThreads;

        if (!(WindowWidth > 200) || !(WindowHeight > 200))
            (WindowWidth, WindowHeight) = (defaults.WindowWidth, defaults.WindowHeight);
    }

    /// <summary>
    /// Loads settings from the given file; returns the defaults if the file does not exist or can't be read.
    /// </summary>
    public static RnnPredictorSettings Load(string filePath)
    {
        try
        {
            var result = DataContractSerializationUtils.LoadFromFile<RnnPredictorSettings>(filePath);
            result.Sanitize();
            return result;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SerializationException or XmlException)
        {
            return new RnnPredictorSettings();
        }
    }

    /// <summary>
    /// Saves the settings to the given file.
    /// </summary>
    public void Save(string filePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        DataContractSerializationUtils.SaveToFile(filePath, this);
    }
}
