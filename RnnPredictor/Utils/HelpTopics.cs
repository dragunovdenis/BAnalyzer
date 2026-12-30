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
using BAnalyzer.DataStructures;
using BAnalyzerCore.Prediction;
using BAnalyzerCore.Prediction.Search;
using RnnPredictor.Controllers;
using RnnPredictor.Controls;
using RnnPredictor.DataStructures;

namespace RnnPredictor.Utils;

/// <summary>
/// Explanations shown by the "?" buttons.
/// </summary>
public static class HelpTopics
{
    private const string Choose = "How to choose";
    private const string Read = "How to read it";
    private const string Values = "Values";

    private static readonly RnnPredictorSettings Defaults = new();
    private static readonly TrainingOptions Training = new();

    /// <summary>
    /// Formats the given text independently of the current culture (the inputs are parsed the same way).
    /// </summary>
    private static string Text(FormattableString text) => FormattableString.Invariant(text);

    #region Selection

    /// <summary>Exchange, coin and granularity selectors.</summary>
    public static HelpTopic Target { get; } = new("Exchange, coin and granularity",
        "What the net learns to predict: the direction of the next candle of the selected coin on the selected exchange. " +
        "Granularity is the time span of one candle, e.g. one hour.\n" +
        "A model works only for the combination it was trained on, so changing the selection means training or loading another model.",
        new HelpSection("How to choose the granularity",
            "Shorter candles: much more data to learn from, but the moves are small compared with trading fees and more random.\n" +
            "Longer candles: bigger moves, but fewer samples, so the net learns less and its quality is measured less precisely."));

    /// <summary>Auxiliary coin selector.</summary>
    public static HelpTopic AuxiliaryCoin { get; } = new("Auxiliary coin",
        "An optional second coin of the same exchange. The price and volume data of its candles is fed to the net together with " +
        "the data of the selected coin. Only the selected coin is predicted.",
        new HelpSection(Choose,
            "It can help when the second coin leads the market: BTCUSDT is a natural choice for an altcoin.\n" +
            "It doubles the basic input of the net, so training takes longer and overfitting is easier. Only the period in which " +
            "both coins have data can be used. Train with and without it and compare the results on the validation period."));

    #endregion

    #region Data tab

    /// <summary>History range.</summary>
    public static HelpTopic HistoryRange { get; } = new("History to cache and train on",
        "How far back the candles go that are downloaded and used for training. Set it either as a number of the most recent " +
        "candles (\"Last\") or as a start date (\"Since\").",
        new HelpSection(Choose,
            "Longer: more samples to learn from, but the older ones come from a market that may have behaved differently, " +
            "and training takes longer.\n" +
            "Shorter: closer to the present market, but the net overfits more easily and its quality is measured less precisely."),
        new HelpSection(Values, Text(
            $"Default: the last {Defaults.HistoryCandles:N0} candles. Allowed: {PredictorWorkspace.MinHistoryCandles:N0} to {PredictorWorkspace.MaxHistoryCandles:N0} candles, not before {PredictorWorkspace.EarliestHistoryStart:yyyy-MM-dd}. ") +
            "If the coin was listed later, the history starts at the listing."));

    /// <summary>Estimate of the number of samples.</summary>
    public static HelpTopic Samples { get; } = new("Samples and their split",
        "A sample is one exercise for the net: as many consecutive closed candles as the depth says, plus the direction of the " +
        "candle that follows them. Neighboring samples overlap, so there are almost as many samples as candles.",
        new HelpSection("Train, validation and test",
            "The samples are split by time, never at random:\n" +
            "• Train (the oldest): the net learns from them.\n" +
            "• Validation: decides which epoch was the best and when to stop.\n" +
            "• Test (the most recent): used only to measure the quality of the finished net.\n" + Text(
            $"A gap of depth + {PredictorWorkspace.VolumeLookback + 1} candles is left out between the periods, so that no candle is used in two of them.")),
        new HelpSection("Good to know",
            "This is an estimate made before downloading. The exact numbers are shown under \"Cached data\". " +
            "The shares and the depth are set on the Training tab."));

    /// <summary>Summary of the cached data.</summary>
    public static HelpTopic CachedData { get; } = new("Cached data",
        "The candles that are already stored on this computer. The first line describes everything stored for the coin; " +
        "\"Selected range\" describes the part chosen above, which is what training uses.",
        new HelpSection("Terms",
            "• Gaps: candles that are missing or invalid, e.g. because trading was halted.\n" +
            "• Usable samples: samples that do not touch a gap. The percentage is their share of all possible samples.\n" +
            "• Dropped by the embargo: samples left out between the train, validation and test periods, so that no candle is used in two of them."));

    #endregion

    #region Training tab

    /// <summary>Depth.</summary>
    public static HelpTopic Depth { get; } = new("Depth (candles)",
        "How many of the most recent closed candles the net reads, one after another, before it predicts the next one. " +
        "It knows nothing about older candles.",
        new HelpSection(Choose,
            "Higher: the net can find longer patterns, but training takes longer, and slightly fewer samples remain, " +
            "because each one needs a longer stretch of history without gaps.\n" +
            "Lower: faster training, but only short patterns can be found."),
        new HelpSection(Values, Text(
            $"Default: {Defaults.Depth} candles. Allowed: 1 to {TrainingTabControl.MaxDepth:N0}. Typical: 8 to 50. In searches on SOLUSDT, more candles did not help with 1-hour candles and made little difference with 15-minute ones.")));

    /// <summary>Hidden layers.</summary>
    public static HelpTopic HiddenLayers { get; } = new("Hidden layers",
        "The sizes of the recurrent layers between the input and the output of the net. The size of a layer is its number of " +
        "neurons, i.e. how much it can remember from candle to candle. \"32\" means one layer of 32 neurons; \"32,16\" means two " +
        "layers, where the second one reads the output of the first.",
        new HelpSection(Choose,
            "More or bigger layers: the net can learn more complex patterns, but it trains slower and memorizes the training data " +
            "more easily (overfitting).\n" +
            "Fewer or smaller layers: faster and less prone to overfitting, but may miss patterns.\n" +
            "Price data is very noisy, so start small and enlarge the net only if the validation results improve. In searches on several coins, the smallest nets were usually the best ones."),
        new HelpSection(Values, Text(
            $"Default: {string.Join(",", Training.HiddenLayers)}. Allowed: 1 to {TrainingTabControl.MaxLayerSize:N0} neurons per layer. Typical: one layer of 2 to 32.")));

    /// <summary>Learning rate.</summary>
    public static HelpTopic LearningRate { get; } = new("Learning rate",
        "How big a step the net takes when it corrects its weights after each batch of samples.",
        new HelpSection(Choose,
            "Higher: learns faster, but the loss may jump up and down, or training may fail completely.\n" +
            "Lower: more stable, but needs more epochs."),
        new HelpSection("Good to know", Text(
            $"This is only the initial value. It is multiplied by {Training.LearningRateDecay} after every {Training.DecayPatience} epochs in a row without a better validation log-loss.")),
        new HelpSection(Values, Text(
            $"Default: {Training.LearningRate}. Allowed: above 0, up to {TrainingTabControl.MaxRate}. Typical: 0.05 to 0.5 for a few neurons, 0.01 to 0.1 for bigger nets.")));

    /// <summary>Batch size.</summary>
    public static HelpTopic BatchSize { get; } = new("Batch size",
        "How many training samples the net looks at before it corrects its weights. The correction is the average over these samples.",
        new HelpSection(Choose,
            "Larger: steadier corrections, but fewer of them per epoch, so more epochs or a higher learning rate may be needed.\n" +
            "Smaller: more frequent but noisier corrections."),
        new HelpSection(Values, Text(
            $"Default: {Training.BatchSize}. Allowed: 1 to {TrainingTabControl.MaxCount:N0}. Typical: 16 to 256.")));

    /// <summary>Maximal number of epochs.</summary>
    public static HelpTopic MaxEpochs { get; } = new("Max epochs",
        "An epoch is one pass through all the training samples. This is the largest number of passes; training usually ends " +
        "earlier, when the validation results stop improving (see \"Early-stop patience\").",
        new HelpSection(Choose,
            "Increase it if the validation log-loss is still falling at the last epoch.\n" +
            "A value that is too large costs only time: the net of the best epoch is kept, not that of the last one."),
        new HelpSection(Values, Text(
            $"Default: {Training.MaxEpochs}. Allowed: 1 to {TrainingTabControl.MaxCount:N0}. Typical: 30 to 100.")));

    /// <summary>Early-stop patience.</summary>
    public static HelpTopic EarlyStopPatience { get; } = new("Early-stop patience",
        "Training stops after this many epochs in a row without a better validation log-loss. The net of the best epoch is kept.",
        new HelpSection(Choose,
            "Higher: more chances to improve after a pause, but longer training.\n" +
            "Lower: finishes sooner, but may stop too early.\n" + Text(
            $"Keep it above {Training.DecayPatience}: the learning rate is reduced after {Training.DecayPatience} such epochs, and the net needs time to benefit from that.")),
        new HelpSection(Values, Text(
            $"Default: {Training.EarlyStopPatience}. Allowed: 1 to {TrainingTabControl.MaxCount:N0}. Typical: 5 to 10.")));

    /// <summary>L2 regularization.</summary>
    public static HelpTopic L2 { get; } = new("L2 regularization",
        "Pulls the weights of the net slightly towards zero at every correction. This keeps the net simpler and makes it harder " +
        "to memorize the training data (overfitting).",
        new HelpSection(Choose,
            "Increase it if the results on the train period are much better than on the validation period.\n" +
            "Too high: the net cannot learn anything, and all its predictions stay close to the same value.\n" +
            "0 turns it off."),
        new HelpSection(Values, Text(
            $"Default: {Training.L2}. Allowed: 0 to {TrainingTabControl.MaxRate}. Typical: 0.00001 to 0.01.")));

    /// <summary>Tie threshold.</summary>
    public static HelpTopic TieThreshold { get; } = new("Tie threshold δ",
        "The smallest price move that counts as \"up\" or \"down\". If the next candle closes within ±δ of the previous close, the " +
        "sample is a tie (a flat candle): the net is taught to answer 50 %, and the sample is not counted in the accuracy.\n" +
        "The move is measured as a log-return, which for small moves is the same as the relative change: 0.001 means 0.1 %.",
        new HelpSection(Choose,
            "0: only a completely unchanged price is a tie.\n" +
            "Higher: the net concentrates on moves that matter, but fewer samples count towards the accuracy.\n" +
            "Keep it well below the usual move of a candle, otherwise almost every sample becomes a tie."),
        new HelpSection(Values, Text(
            $"Default: {Defaults.TieThreshold}. Allowed: 0 to 1. Typical: 0, or a small part of the usual move of a candle.")));

    /// <summary>Train fraction.</summary>
    public static HelpTopic TrainFraction { get; } = new("Train fraction",
        "The share of the samples the net learns from. The samples are split by time: the oldest ones are used for training, " +
        "the following ones for validation, and the most recent ones for testing.",
        new HelpSection(Choose,
            "Higher: more data to learn from, but less is left for validation and testing, so the quality is measured less precisely.\n" +
            "Lower: the opposite."),
        new HelpSection(Values, Text(
            $"Default: {Defaults.TrainFraction} (70 % of the samples). Allowed: above 0; together with the validation fraction it must be below 1. Typical: 0.6 to 0.8.")));

    /// <summary>Validation fraction.</summary>
    public static HelpTopic ValidationFraction { get; } = new("Validation fraction",
        "The share of the samples, right after the training ones, that is used to watch the training: to find the best epoch, to " +
        "reduce the learning rate and to stop in time. The net does not learn from these samples directly.\n" +
        "Everything that remains after training and validation is the test period.",
        new HelpSection(Choose,
            "Higher: the best epoch is chosen more reliably, but less data is left for training or testing.\n" +
            "Validation results are slightly too optimistic, because the net was chosen by them. The test period gives the honest estimate."),
        new HelpSection(Values, Text(
            $"Default: {Defaults.ValidationFraction} (15 % of the samples). Allowed: above 0; together with the train fraction it must be below 1. Typical: 0.1 to 0.2.")));

    /// <summary>Seed.</summary>
    public static HelpTopic Seed { get; } = new("Seed",
        "The starting point of the random numbers that set the initial weights of the net and the order of the training samples. " +
        "The same seed with the same data and settings gives the same net again.",
        new HelpSection(Choose,
            "The number itself has no meaning; a bigger one is not better.\n" +
            "Try a few different seeds: if the results change a lot, the differences between your experiments are mostly luck. " +
            "Do not pick the seed with the best test result, because that is luck too."),
        new HelpSection(Values, Text($"Default: {Training.Seed}. Allowed: any whole number, {int.MinValue:N0} to {int.MaxValue:N0}.")));

    /// <summary>Taker buy imbalance.</summary>
    public static HelpTopic TakerImbalance { get; } = new("Taker buy imbalance",
        "Tells the net who was more active in each candle: buyers or sellers who traded immediately at the market price. " +
        "+1 means that all the volume was started by buyers, −1 by sellers, 0 is a balance.",
        new HelpSection(Choose,
            "It adds one number per candle to the input. It may carry information that the price alone does not show; compare the " +
            "validation results with and without it."),
        new HelpSection("Good to know",
            "Off by default. Available only for Binance, because Bybit does not provide this data."));

    /// <summary>Calendar features.</summary>
    public static HelpTopic Calendar { get; } = new("Hour / day of week",
        "Tells the net the hour (UTC) and the day of the week at which each candle opened, so that it can learn, for example, " +
        "that nights or weekends behave differently.",
        new HelpSection(Choose,
            "It adds four numbers per candle to the input. Such patterns are weak and easy to confuse with chance; compare the " +
            "validation results with and without it."),
        new HelpSection("Good to know", "Off by default. Available only for candles shorter than one day."));

    /// <summary>Chart of the log-loss per epoch.</summary>
    public static HelpTopic LossChart { get; } = new("Log-loss chart",
        "Log-loss measures how far the predicted probabilities are from what really happened; lower is better. The chart shows it " +
        "after each epoch, for the training samples and for the validation samples.\n" +
        "Dashed line: the log-loss of a constant answer, the share of \"up\" in the validation period. Dotted vertical line: the best " +
        "epoch, whose net is kept.",
        new HelpSection(Read,
            "• Both curves fall: the net is learning.\n" +
            "• Train falls while validation rises: overfitting. Try a smaller net, more history or some L2 regularization.\n" +
            "• Validation stays on or above the dashed line: the net has found nothing useful.\n" +
            "For orientation: always answering 50 % gives 0.693."),
        new HelpSection("Good to know", Text(
            $"With more than {Training.MonitorSampleLimit:N0} training samples, the train curve is measured on a random selection of {Training.MonitorSampleLimit:N0} of them.")));

    /// <summary>Chart of the accuracy per epoch.</summary>
    public static HelpTopic AccuracyChart { get; } = new("Accuracy chart",
        "The share of candles whose direction was predicted correctly, after each epoch, for the training samples and for the " +
        "validation samples. Flat candles are not counted.\n" +
        "Dashed line: the accuracy of always predicting the more frequent direction in the validation period. Dotted vertical " +
        "line: the best epoch, whose net is kept.",
        new HelpSection(Read,
            "Only the part above the dashed line is an achievement. The curve is usually jumpy, because a tiny change of a " +
            "probability around 50 % flips a prediction. This is why the best epoch is chosen by the log-loss and may not be the " +
            "one with the highest accuracy."));

    #endregion

    #region Search tab

    /// <summary>The search as a whole.</summary>
    public static HelpTopic Search { get; } = new("Search for hyper-parameters",
        "Trains many nets with different hyper-parameters and finds those that predict best. The current settings of the Training tab take part " +
        "in the search and are what the winner is compared with. The coin, the granularity, the auxiliary coin and the history are those selected " +
        "above and on the Data tab; what is missing of the history is downloaded first.",
        new HelpSection("How it works",
            "1. Many random candidates are trained on one period of the history.\n" +
            "2. The best of them are trained on the other periods as well.\n" +
            "3. New candidates close to the best ones are tried.\n" +
            "4. The finalists are trained several times to separate quality from luck.\n" +
            "5. The winner and the current settings are compared on the newest part of the history, which the search has not seen."),
        new HelpSection("Good to know",
            "The next candle is hard to predict, so the best of many candidates is partly a lucky one. \"No reliable difference\" is a normal result. " +
            "Max epochs and Early-stop patience are taken from the Training tab: large values make the search slow."));

    /// <summary>Ranges.</summary>
    public static HelpTopic SearchRanges { get; } = new("Ranges to try",
        "For each hyper-parameter, enter the smallest and the largest value to try, e.g. 6-48. A single number fixes the parameter. " +
        "What the parameters mean is explained on the Training tab.",
        new HelpSection(Choose,
            "Start with the defaults. If the winner lies at the edge of a range, extend the range and search again. " +
            "Large depths and many neurons make the search much slower and have rarely been better."));

    /// <summary>Thoroughness.</summary>
    public static HelpTopic SearchEffort { get; } = new("Thoroughness", Text(
        $"How many candidates are tried in the first round: Quick {SearchOptions.Quick.CandidateCount}, Normal {SearchOptions.Normal.CandidateCount}, Thorough {SearchOptions.Thorough.CandidateCount}. ") +
        "A more thorough search also repeats more trainings, so its decisions depend less on luck.",
        new HelpSection("How long it takes",
            "It depends on the number of candles and on the computer. For five years of hourly candles, Quick and Normal take minutes and Thorough " +
            "a good part of an hour. 15-minute candles take at least four times longer. The search can be stopped and continued later."),
        new HelpSection("Threads",
            "The number of nets trained at the same time. The default is half of the logical processors, which leaves the computer usable."));

    /// <summary>Ranking.</summary>
    public static HelpTopic SearchRanking { get; } = new("Ranking",
        "The candidates tried so far, the best first. Those examined more thoroughly are on top, because their scores are more reliable.",
        new HelpSection("Columns",
            "• Skill: by how much the predicted probabilities are better than a constant answer, with the confidence corrected as on the Live tab.\n" +
            "• vs. current: the difference in skill from the current settings, ± its standard error.\n" +
            "• Examined: partly (not on all the periods), fully (on all of them) or repeatedly (on all of them, several times)."),
        new HelpSection(Read,
            "A difference smaller than about twice its error may be luck. The winner is not always the first by skill: among the candidates that " +
            "are practically equal, the smallest net wins.\n" +
            "\"Copy to Training tab\" fills in the selected row there."));

    /// <summary>Chart.</summary>
    public static HelpTopic SearchChart { get; } = new("Skill of the candidates",
        "Each point is a candidate: its skill against the hyper-parameter selected above.",
        new HelpSection(Read,
            "Look at the cloud, not at single points: if it rises towards one side, that side is better. A flat cloud means that the parameter " +
            "does not matter much. Points examined on all periods are more reliable than the pale ones. " +
            "Candidates that are far worse than the others lie below the visible part."));

    /// <summary>Verdict.</summary>
    public static HelpTopic SearchVerdict { get; } = new("Verdict",
        "The final exam. The winner and the current settings are each trained several times and compared on the newest part of the history, " +
        "which was not used in the search.",
        new HelpSection(Read,
            "The range in brackets shows where the true difference probably lies. Only if all of it is above 0 is the winner called better."),
        new HelpSection("Good to know",
            "Each search that uses the same period weakens its verdict, because sooner or later something wins by luck. New candles make it " +
            "reliable again.\n" +
            "The model of the winner is saved. Of its trainings, the one with the best validation result is taken."));

    #endregion

    #region Validation tab: metrics

    /// <summary>Number of samples and ties.</summary>
    public static HelpTopic SampleCount { get; } = new("Samples (ties)",
        "The number of evaluated samples in the period and, in brackets, how many of them were ties: the price moved by no more " +
        "than the tie threshold δ. Ties are left out of the accuracy.",
        new HelpSection(Read,
            "The more samples, the more reliable the other numbers. With 1,000 samples an accuracy is known to about ±3 percentage " +
            "points, with 10,000 to about ±1."));

    /// <summary>Base rate.</summary>
    public static HelpTopic BaseRate { get; } = new("Base rate (up)",
        "The share of candles that really went up, without the ties. It describes the market in the period, not the model.",
        new HelpSection(Read,
            "Usually close to 50 %. If it differs much between the periods, the market has changed, and what was learned in the " +
            "train period may not hold in the test period."));

    /// <summary>Accuracy.</summary>
    public static HelpTopic Accuracy { get; } = new("Accuracy [95 % CI]",
        "The share of candles whose direction was predicted correctly, without the ties. The model predicts \"up\" when P(up) is above 50 %.\n" +
        "The range in brackets is the 95 % confidence interval: the values of the true accuracy that fit the result.",
        new HelpSection(Read,
            "Compare it with the two baselines below, not only with 50 %. If the better baseline lies inside the range, the result " +
            "may be just luck.\n" +
            "The Test column matters most. Train being much better than Test is a sign of overfitting. For the next candle, even a few " +
            "percentage points above the baselines would be a strong result."));

    /// <summary>Balanced accuracy.</summary>
    public static HelpTopic BalancedAccuracy { get; } = new("Balanced accuracy",
        "The average of two shares: how many of the rising candles were recognized, and how many of the falling ones.",
        new HelpSection(Read,
            "50 % is the level of guessing, also for a model that always gives the same answer. If the accuracy is good but this value is " +
            "near 50 %, the model just prefers the more frequent direction."));

    /// <summary>Majority baseline.</summary>
    public static HelpTopic MajorityBaseline { get; } = new("Majority baseline",
        "The accuracy of the simplest possible \"model\": always predicting the direction that was more frequent in the period.",
        new HelpSection(Read,
            "The model is useful only if its accuracy is clearly higher. In reality one could not even be sure to reach this baseline, " +
            "because which direction is more frequent is known only afterwards."));

    /// <summary>Persistence baseline.</summary>
    public static HelpTopic PersistenceBaseline { get; } = new("Persistence baseline",
        "The accuracy of predicting that the next candle goes the same way as the last one.",
        new HelpSection(Read,
            "Above 50 %: the moves tended to continue. Below 50 %: they tended to reverse. The model is useful only if its accuracy " +
            "is clearly higher."));

    /// <summary>P-value.</summary>
    public static HelpTopic PValue { get; } = new("p-value vs. best baseline",
        "The probability of getting at least this accuracy by pure luck, if the model were in fact only as good as the better of the two baselines.",
        new HelpSection(Read, Text(
            $"Small values are good. Below {ReportFormatter.SignificanceLevel} the application says that the model beats the baselines; otherwise it is \"not distinguishable\" from them.\n") +
            "Look at the Test column. The Train value says little, because the net has seen those samples.\n" +
            "If you train many models and keep the best one, about one in twenty useless models can pass this check by luck."));

    /// <summary>Log-loss.</summary>
    public static HelpTopic LogLoss { get; } = new("Log-loss",
        "Measures how good the predicted probabilities are, not just the direction. A wrong answer costs more the more confident it was.",
        new HelpSection(Read,
            "Lower is better: 0 would be perfect, and always answering 50 % gives 0.693. Compare it with the log-loss of the base rate " +
            "in the next row. A higher value than that means that the probabilities are misleading, even if the accuracy looks good."));

    /// <summary>Log-loss of the base rate.</summary>
    public static HelpTopic BaselineLogLoss { get; } = new("Log-loss of base rate",
        "The log-loss of a constant answer: the share of rising candles in the period (the base rate) as the probability for every candle.",
        new HelpSection(Read, "This is the level to beat: the log-loss of a useful model is lower."));

    /// <summary>Log-loss skill.</summary>
    public static HelpTopic LogLossSkill { get; } = new("Log-loss skill",
        "By how many percent the log-loss of the model is lower than the log-loss of the base rate.",
        new HelpSection(Read,
            "Above 0: the probabilities contain useful information. 0 or below: they are no better than the constant answer.\n" +
            "Values are small even for a useful model, because the direction of the next candle is mostly random. What counts is that " +
            "the value is positive on both Validation and Test."));

    /// <summary>Brier skill.</summary>
    public static HelpTopic BrierSkill { get; } = new("Brier skill",
        "The Brier score is the average squared difference between P(up) and the outcome (1 for up, 0 for down, 0.5 for a tie). " +
        "The skill says by how many percent the score is better than that of the base rate.",
        new HelpSection(Read,
            "Read it like the log-loss skill: above 0 is good. The Brier score punishes very confident mistakes less severely, so if only the " +
            "log-loss skill is negative, a few overconfident predictions may be the reason."));

    /// <summary>AUC.</summary>
    public static HelpTopic Auc { get; } = new("AUC",
        "The probability that a randomly chosen rising candle got a higher P(up) than a randomly chosen falling one. " +
        "It is also the area under the curve on the ROC tab.",
        new HelpSection(Read,
            "0.5 is guessing, 1 is perfect, below 0.5 the ranking is wrong more often than right. It shows whether the model can tell " +
            "the candles apart at all, even if its probabilities are shifted up or down."));

    private static readonly string BacktestNote = Text(
        $"The simulation trades exactly at the closing prices, always with the whole amount, and pays a fee of {100 * DirectionEvaluator.DefaultFee:0.##} % for every trade. ") +
        "Real trading has further costs, so real results would be worse. This is not investment advice.";

    /// <summary>Long-only backtest.</summary>
    public static HelpTopic BacktestLongOnly { get; } = new("Backtest long-only", Text(
        $"The result of a simple simulated strategy: hold the coin during every candle with P(up) above {100 * DirectionEvaluator.DefaultBacktestThreshold:0.##} %, otherwise hold no position. ") +
        "The number of trades counts each purchase and each sale.",
        new HelpSection(Read,
            "Compare it with \"Buy and hold\". Only the Test column is meaningful, because the net has learned from the train period.\n" +
            "Many trades with a poor result usually mean that the fees have eaten the profit."),
        new HelpSection("Good to know", BacktestNote));

    /// <summary>Long/short backtest.</summary>
    public static HelpTopic BacktestLongShort { get; } = new("Backtest long/short", Text(
        $"Like the long-only strategy, but it also bets on falling prices (a short position) during every candle with P(up) below {100 * (1 - DirectionEvaluator.DefaultBacktestThreshold):0.##} %. ") +
        "Switching directly between the two positions counts as two trades.",
        new HelpSection(Read,
            "Compare it with the long-only result: the difference shows whether the \"down\" predictions were worth anything. " +
            "Only the Test column is meaningful."),
        new HelpSection("Good to know", BacktestNote + " The cost of borrowing for short positions is not included."));

    /// <summary>Buy and hold.</summary>
    public static HelpTopic BuyAndHold { get; } = new("Buy and hold",
        "The result of buying the coin at the beginning of the period and selling it at the end, including the fee for both trades.",
        new HelpSection(Read,
            "This is the yardstick for the two strategies above. In a rising market a strategy can earn money and still be worse than doing nothing."));

    #endregion

    #region Validation tab: buckets and charts

    /// <summary>Confidence buckets.</summary>
    public static HelpTopic ConfidenceBuckets { get; } = new("Confidence buckets",
        "Shows whether the model is right more often when it is more confident. Each row contains only the test predictions that " +
        "are at least this far from 50 %. For example, in the row 0.10 P(up) is at most 40 % or at least 60 %.",
        new HelpSection("Columns",
            "• Coverage: the share of all test samples that are in the row.\n" +
            "• Accuracy: the share of correct directions in the row, with its 95 % confidence interval.\n" +
            "• Up / Down: how many times the model said \"up\" or \"down\", and how much the price really moved on average afterwards."),
        new HelpSection(Read,
            "In a good model the accuracy grows from row to row, the mean move after \"up\" is positive and after \"down\" negative. " + Text(
            $"To pay off, a move must be larger than the fees of buying and selling, about {200 * DirectionEvaluator.DefaultFee:0.##} %.\n") +
            "Rows with few samples have a wide interval and prove little."));

    /// <summary>Chart of test predictions.</summary>
    public static HelpTopic TestPredictions { get; } = new("Test predictions",
        "The last predictions of the test period on the candle chart. A triangle marks each predicted candle: ▲ the model said " +
        "\"up\", ▼ \"down\". Blue is correct, orange is wrong, gray is a flat candle.",
        new HelpSection(Read,
            "Look for a pattern in the mistakes, e.g. the model always says \"up\", or it fails when the price moves sharply. " +
            "Hover a candle to see P(up). Do not judge the quality by eye: use the metrics table."));

    /// <summary>Equity chart.</summary>
    public static HelpTopic Equity { get; } = new("Equity (test)",
        "How the result of the simulated strategies grew or shrank over the test period, compared with simply holding the coin.",
        new HelpSection(Read,
            "A steady rise is more convincing than one lucky jump. A steady decline with many trades usually means that the fees are " +
            "larger than the profit."),
        new HelpSection("Good to know", BacktestNote));

    /// <summary>Calibration chart.</summary>
    public static HelpTopic Calibration { get; } = new("Calibration (test)",
        "Checks whether the probabilities can be taken literally: when the model says 60 %, does the price rise in 60 % of the cases? " +
        "The predictions are grouped into bins of width 0.1. For each group the chart shows the average P(up) against the real share " +
        "of rising candles (a tie counts as half).",
        new HelpSection(Read,
            "• On the diagonal: the probabilities are right.\n" +
            "• Flatter than the diagonal: the model is too confident.\n" +
            "• Steeper than the diagonal: it is too cautious.\n" +
            "Groups with few samples (see the legend) can be far off by chance.\n" +
            "Blue shows the raw probabilities, orange the corrected ones: they should be closer to the diagonal."));

    /// <summary>ROC chart.</summary>
    public static HelpTopic Roc { get; } = new("ROC curve (test)",
        "Shows what happens if \"up\" is predicted not above 50 % but above any other limit. For each limit, the vertical axis is the " +
        "share of rising candles that were recognized, and the horizontal axis is the share of falling candles wrongly called \"up\".",
        new HelpSection(Read,
            "The further the curve bends above the diagonal, the better the model tells the candles apart. On the diagonal it is " +
            "guessing. The area under the curve is the AUC."));

    #endregion

    #region Live and Validation tabs: confidence correction

    /// <summary>Corrected probability.</summary>
    public static HelpTopic CorrectedProbability { get; } = new("Corrected probability",
        "Models are often too confident on candles newer than their training: when they say 60 %, the price may rise in only 54 % of the cases. " +
        "The correction measures this on the recent predictions and moves P(up) towards 50 % accordingly (or away from it, if the model is too " +
        "cautious). It never changes the predicted direction, so the accuracy stays the same.",
        new HelpSection("How it is computed", Text(
            $"The confidence is multiplied by one factor, which is refitted every {ConfidenceCorrection.RefitInterval.TotalDays:0} days to the outcomes of the last 12 months. ") + Text(
            $"The training period is not used, and at most the last {ConfidenceCorrection.MaxSampleCount:#,0} candles count. ") +
            "On the Validation tab every month of the test period is corrected with the outcomes known at its beginning, as it would have been live."),
        new HelpSection(Read,
            "Use the corrected value to judge how likely the direction is. If it is always close to 50 %, the recent predictions of the model " +
            "were hardly better than a guess, however confident the raw value looks. For the same reason the backtest of the corrected probabilities " +
            "often makes few trades or none."),
        new HelpSection("Not available", Text(
            $"At least {ConfidenceCorrection.MinSampleCount:#,0} predicted candles after the training period are needed in a year, so candles longer than {Math.Floor((ConfidenceCorrection.Window / ConfidenceCorrection.MinSampleCount).TotalHours):0} hours have no correction. ") +
            "It is also missing if the history could not be downloaded, and for predictions made before this function existed."));

    #endregion

    #region Live tab

    /// <summary>Prediction card.</summary>
    public static HelpTopic Prediction { get; } = new("Prediction",
        "P(up) is the probability, in the opinion of the model, that the current candle closes higher than the previous one. Above 50 % " +
        "the card shows UP, otherwise DOWN. The prediction uses only the closed candles before the current one and does not " +
        "change while the candle is forming.",
        new HelpSection(Read,
            "The further P(up) is from 50 %, the more confident the model is. 51 % is practically \"don't know\". " +
            "How far such confidence can be trusted is shown by the corrected probability below it and by the confidence buckets on the Validation tab."));

    /// <summary>Typical move.</summary>
    public static HelpTopic ImpliedMove { get; } = new("Typical move",
        "The model predicts only the direction, not the size of the move. The size comes from the test period: how much the price moved on " +
        "average when the model was at least this confident and predicted the same direction. The price is that move applied to the previous close.",
        new HelpSection(Read,
            "It is an average of the past, not a price target; single candles differ widely. The median is the middle value, so it is less " +
            "affected by a few extreme candles. If the average move is close to 0 or points the other way, the signal had no value in the test period.\n" +
            "At least 30 such cases in the test period are needed to show it."));

    /// <summary>Live performance.</summary>
    public static HelpTopic LivePerformance { get; } = new("Live performance",
        "The quality of the predictions this model has made live. Each one is scored when its candle has closed. " +
        "Accuracy, log-loss and Brier score mean the same as on the Validation tab; pending predictions are still waiting for their candle to close.",
        new HelpSection(Read,
            "Compare the live accuracy with the one of the test period. The range in brackets is wide at first and shrinks as predictions are added.\n" +
            "For the log-loss and the Brier score lower is better. The corrected probabilities are compared with the raw ones on the same predictions."),
        new HelpSection("Drift warning", Text(
            $"Appears when at least {PredictionJournal.MinDriftTrials} non-flat predictions have been scored and the whole range of the live accuracy is below the test accuracy. ") +
            "The market has probably changed since the training: train a new model on recent data."));

    /// <summary>Journal.</summary>
    public static HelpTopic Journal { get; } = new("Journal",
        "All live predictions of the active model, the newest first. Each candle is predicted only once.",
        new HelpSection("Columns",
            "• Candle: when the predicted candle opened.\n" +
            "• Predicted: when the prediction was made.\n" +
            "• P(up) and Side: the predicted probability and direction.\n" +
            "• Corrected: P(up) with the confidence corrected by recent outcomes.\n" +
            "• Previous close: the price the move is measured from.\n" +
            "• Actual move: the change from the previous close to the close of the candle.\n" +
            "• Outcome: correct, wrong, flat (within the tie threshold), pending (not closed yet) or not scored (the candle is missing or too old)."));

    #endregion

    #region Models tab

    /// <summary>Table of saved models.</summary>
    public static HelpTopic Models { get; } = new("Saved models",
        "The models saved on this computer. \"Load\" (or a double click) makes a model active: it is then used on the Validation and Live tabs. " +
        "The active model is marked with ●.",
        new HelpSection("Columns",
            "• Auxiliary: the second coin whose data the model reads, if any.\n" +
            "• Depth: how many past candles it reads.\n" +
            "• Hidden: the sizes of its hidden layers.\n" +
            "• Features: its input. Core is price and volume; the others are optional.\n" +
            "• Test accuracy: the share of correct directions on the test period, ± half the width of the 95 % confidence interval.\n" +
            "• p-value: the probability of such an accuracy by luck, compared with the best simple baseline.\n" +
            "• Log-loss skill: by how much the probabilities are better than a constant answer; above 0 is good."),
        new HelpSection("How to compare",
            "Models can be compared directly only if they have the same coin and granularity and were tested on the same period. " +
            "The best of many models is partly a lucky one, so check it on the Live tab."));

    #endregion
}
