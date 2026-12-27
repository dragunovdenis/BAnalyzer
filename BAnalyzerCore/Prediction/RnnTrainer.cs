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

using System.Diagnostics;
using System.Runtime.Serialization;

namespace BAnalyzerCore.Prediction;

/// <summary>
/// Hyper-parameters of RNN training.
/// </summary>
/// <remarks>
/// The default layers, learning rate, batch size and L2 have won the hyper-parameter search on SOLUSDT with BTCUSDT
/// as the auxiliary coin (see "docs/rnn-hyperparameter-search-design.md", 2.6).
/// </remarks>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record TrainingOptions
{
    /// <summary>Sizes of the hidden layers.</summary>
    [DataMember] public int[] HiddenLayers { get; init; } = [2];

    /// <summary>Initial learning rate (the gradient is averaged over a batch).</summary>
    [DataMember] public double LearningRate { get; init; } = 0.26;

    /// <summary>Factor the learning rate is multiplied by when validation loss stops improving.</summary>
    [DataMember] public double LearningRateDecay { get; init; } = 0.5;

    /// <summary>Number of epochs without improvement after which the learning rate is decayed.</summary>
    [DataMember] public int DecayPatience { get; init; } = 2;

    /// <summary>Number of samples in a mini-batch.</summary>
    [DataMember] public int BatchSize { get; init; } = 32;

    /// <summary>Maximal number of epochs.</summary>
    [DataMember] public int MaxEpochs { get; init; } = 50;

    /// <summary>Number of epochs without improvement after which training stops.</summary>
    [DataMember] public int EarlyStopPatience { get; init; } = 6;

    /// <summary>L2 regularization factor.</summary>
    [DataMember] public double L2 { get; init; } = 0.00015;

    /// <summary>Gradient clipping threshold (non-positive value disables clipping).</summary>
    [DataMember] public double GradientClip { get; init; } = 5.0;

    /// <summary>Seed of the weight initialization and of the shuffling.</summary>
    [DataMember] public int Seed { get; init; } = 12345;

    /// <summary>Maximal number of training samples used to monitor the training loss after each epoch.</summary>
    [DataMember] public int MonitorSampleLimit { get; init; } = 20_000;

    /// <summary>
    /// Throws an exception if the options are inconsistent.
    /// </summary>
    public void Validate()
    {
        if (HiddenLayers == null || HiddenLayers.Length == 0 || HiddenLayers.Any(x => x <= 0))
            throw new ArgumentException("At least one hidden layer of positive size is required", nameof(HiddenLayers));

        if (!(LearningRate > 0) || !double.IsFinite(LearningRate))
            throw new ArgumentOutOfRangeException(nameof(LearningRate));

        if (!(LearningRateDecay > 0 && LearningRateDecay <= 1))
            throw new ArgumentOutOfRangeException(nameof(LearningRateDecay));

        ArgumentOutOfRangeException.ThrowIfLessThan(DecayPatience, 1, nameof(DecayPatience));
        ArgumentOutOfRangeException.ThrowIfLessThan(BatchSize, 1, nameof(BatchSize));
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxEpochs, 1, nameof(MaxEpochs));
        ArgumentOutOfRangeException.ThrowIfLessThan(EarlyStopPatience, 1, nameof(EarlyStopPatience));
        ArgumentOutOfRangeException.ThrowIfLessThan(MonitorSampleLimit, 1, nameof(MonitorSampleLimit));

        if (!(L2 >= 0) || !double.IsFinite(L2))
            throw new ArgumentOutOfRangeException(nameof(L2));
    }
}

/// <summary>
/// Summary of a training epoch; losses and accuracies refer to the last step of the windows.
/// </summary>
public sealed record EpochReport(int Epoch, double LearningRate, double TrainLoss, double TrainAccuracy,
    double ValidationLoss, double ValidationAccuracy, bool IsBest, TimeSpan Elapsed);

/// <summary>
/// Progress of training.
/// </summary>
/// <param name="Epoch">Current (1-based) epoch.</param>
/// <param name="Batch">Number of processed batches of the current epoch.</param>
/// <param name="BatchCount">Number of batches in an epoch.</param>
/// <param name="EpochReport">Report of the epoch that has just been completed or "null".</param>
public sealed record TrainingProgress(int Epoch, int Batch, int BatchCount, EpochReport EpochReport);

/// <summary>
/// Why training stopped.
/// </summary>
public enum TrainingStopReason
{
    MaxEpochs,
    EarlyStop,
    Cancelled,
    Diverged,
}

/// <summary>
/// Result of training.
/// </summary>
public sealed class TrainingResult
{
    /// <summary>Serialized net with the best validation loss ("null" if no epoch has been completed).</summary>
    public byte[] BestNet { get; init; }

    /// <summary>1-based number of the best epoch (0 if no epoch has been completed).</summary>
    public int BestEpoch { get; init; }

    /// <summary>Reports of the completed epochs.</summary>
    public IReadOnlyList<EpochReport> Epochs { get; init; }

    /// <summary>Why training stopped.</summary>
    public TrainingStopReason StopReason { get; init; }

    /// <summary>Evaluation of the best net on (a subset of) the training segment.</summary>
    public DirectionReport TrainReport { get; init; }

    /// <summary>Evaluation of the best net on the validation segment.</summary>
    public DirectionReport ValidationReport { get; init; }

    /// <summary>Evaluation of the best net on the test segment.</summary>
    public DirectionReport TestReport { get; init; }

    /// <summary>Total duration of training.</summary>
    public TimeSpan Elapsed { get; init; }

    /// <summary>"True" if the result contains a usable net.</summary>
    public bool HasNet => BestNet != null;
}

/// <summary>
/// Trains an RNN to predict the direction of the next candle (see the design document, §5.4).
/// </summary>
public static class RnnTrainer
{
    /// <summary>
    /// Number of samples evaluated by a single native call.
    /// </summary>
    private const int EvaluationChunk = 1024;

    /// <summary>
    /// Minimal interval between batch progress reports.
    /// </summary>
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Returns a new (untrained) net suitable for the given dataset and options.
    /// </summary>
    public static Rnn CreateNet(int depth, int featureCount, TrainingOptions options)
    {
        var sizes = new[] { featureCount }.Concat(options.HiddenLayers).Append(1).ToArray();
        var activations = options.HiddenLayers.Select(_ => RnnActivation.Tanh).Append(RnnActivation.Sigmoid).ToArray();
        return new Rnn(depth, sizes, new RnnOptions(activations, options.GradientClip, Seed: options.Seed));
    }

    /// <summary>
    /// Returns probabilities of "up" predicted by the given net (the last step of the outputs)
    /// for the given samples (all the samples if <paramref name="sampleIds"/> is "null") of the given segment.
    /// </summary>
    public static double[] Predict(Rnn net, PredictionDataset data, SegmentView segment, IReadOnlyList<int> sampleIds = null)
    {
        ArgumentNullException.ThrowIfNull(net);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(segment);

        if (net.Depth != data.Depth || net.InputItemSize != data.FeatureCount || net.OutputItemSize != 1)
            throw new ArgumentException("The net is incompatible with the dataset");

        var ids = (sampleIds ?? Enumerable.Range(0, segment.Count)).ToArray();
        var reference = new double[Math.Min(EvaluationChunk, ids.Length) * data.ReferenceSize];

        return PredictLastStep(net, ids.Length,
            (start, count, input) => data.FillBatch(segment, ids.AsSpan(start, count), input, reference));
    }

    /// <summary>
    /// Fills <paramref name="input"/> with the inputs of <paramref name="count"/> consecutive samples
    /// starting from the one with index <paramref name="start"/>.
    /// </summary>
    internal delegate void SampleInputFiller(int start, int count, Span<double> input);

    /// <summary>
    /// Returns the last-step outputs of the given net (that must have a single output item) for
    /// <paramref name="sampleCount"/> samples whose inputs are provided (chunk by chunk) by <paramref name="fillInput"/>.
    /// </summary>
    internal static double[] PredictLastStep(Rnn net, int sampleCount, SampleInputFiller fillInput)
    {
        var depth = net.Depth;
        var sampleSize = net.PlainInputSize;
        var chunk = Math.Min(EvaluationChunk, sampleCount);
        var input = new double[chunk * sampleSize];
        var output = new double[chunk * depth];
        var result = new double[sampleCount];

        for (var start = 0; start < sampleCount; start += chunk)
        {
            var count = Math.Min(chunk, sampleCount - start);
            var chunkInput = input.AsSpan(0, count * sampleSize);
            fillInput(start, count, chunkInput);
            net.EvaluateBatch(chunkInput, count, output);

            for (var i = 0; i < count; i++)
                result[start + i] = output[(i + 1) * depth - 1];
        }

        return result;
    }

    /// <summary>
    /// Evaluates the given net on the given samples of the given segment.
    /// </summary>
    public static DirectionReport Evaluate(Rnn net, PredictionDataset data, SegmentView segment, IReadOnlyList<int> sampleIds = null)
    {
        var ids = sampleIds ?? Enumerable.Range(0, segment.Count).ToArray();
        var pUp = Predict(net, data, segment, ids);
        return DirectionEvaluator.Evaluate(pUp, ids.Select(segment.Label).ToArray(),
            ids.Select(segment.NextReturn).ToArray(), ids.Select(segment.LastReturn).ToArray());
    }

    /// <summary>
    /// Trains a net on a dedicated thread; cancellation stops training and keeps the best net.
    /// </summary>
    public static Task<TrainingResult> TrainAsync(PredictionDataset data, TrainingOptions options,
        IProgress<TrainingProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        return Task.Factory.StartNew(() => Train(data, options, progress, cancellationToken),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>
    /// Trains a net on the current thread; cancellation stops training and keeps the best net.
    /// </summary>
    public static TrainingResult Train(PredictionDataset data, TrainingOptions options,
        IProgress<TrainingProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        var stopwatch = Stopwatch.StartNew();
        using var net = CreateNet(data.Depth, data.FeatureCount, options);

        var train = data.Train;
        var monitorIds = SelectMonitorSamples(train.Count, options.MonitorSampleLimit, options.Seed);
        var monitorLabels = monitorIds.Select(train.Label).ToArray();
        var validationLabels = data.Validation.GetLabels();

        var batchCount = (train.Count + options.BatchSize - 1) / options.BatchSize;
        var input = new double[options.BatchSize * data.InputSize];
        var reference = new double[options.BatchSize * data.ReferenceSize];
        var order = Enumerable.Range(0, train.Count).ToArray();

        var epochs = new List<EpochReport>();
        var learningRate = options.LearningRate;
        var bestLoss = double.PositiveInfinity;
        byte[] bestNet = null;
        var bestEpoch = 0;
        var epochsWithoutImprovement = 0;
        var stopReason = TrainingStopReason.MaxEpochs;
        var lastReport = TimeSpan.Zero;

        for (var epoch = 1; epoch <= options.MaxEpochs; epoch++)
        {
            var epochStart = stopwatch.Elapsed;
            Array.Sort(order);
            new Random(options.Seed + epoch).Shuffle(order);

            for (var batch = 0; batch < batchCount; batch++)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    stopReason = TrainingStopReason.Cancelled;
                    break;
                }

                var start = batch * options.BatchSize;
                var count = Math.Min(options.BatchSize, train.Count - start);
                data.FillBatch(train, order.AsSpan(start, count), input, reference);
                net.Train(input.AsSpan(0, count * data.InputSize), reference.AsSpan(0, count * data.ReferenceSize),
                    learningRate, options.L2, RnnCost.CrossEntropy);

                if (progress != null && stopwatch.Elapsed - lastReport >= ProgressInterval)
                {
                    lastReport = stopwatch.Elapsed;
                    progress.Report(new TrainingProgress(epoch, batch + 1, batchCount, null));
                }
            }

            if (stopReason == TrainingStopReason.Cancelled)
                break;

            var (trainLoss, trainAccuracy) = DirectionEvaluator.LossAndAccuracy(
                Predict(net, data, train, monitorIds), monitorLabels);
            var (validationLoss, validationAccuracy) = DirectionEvaluator.LossAndAccuracy(
                Predict(net, data, data.Validation), validationLabels);

            var isBest = validationLoss < bestLoss;

            if (isBest)
            {
                bestLoss = validationLoss;
                bestNet = net.Serialize();
                bestEpoch = epoch;
                epochsWithoutImprovement = 0;
            }
            else
                epochsWithoutImprovement++;

            var report = new EpochReport(epoch, learningRate, trainLoss, trainAccuracy, validationLoss,
                validationAccuracy, isBest, stopwatch.Elapsed - epochStart);
            epochs.Add(report);
            progress?.Report(new TrainingProgress(epoch, batchCount, batchCount, report));

            if (!double.IsFinite(trainLoss))
            {
                stopReason = TrainingStopReason.Diverged;
                break;
            }

            if (epochsWithoutImprovement >= options.EarlyStopPatience)
            {
                stopReason = TrainingStopReason.EarlyStop;
                break;
            }

            if (epochsWithoutImprovement > 0 && epochsWithoutImprovement % options.DecayPatience == 0)
                learningRate *= options.LearningRateDecay;
        }

        DirectionReport trainReport = null, validationReport = null, testReport = null;

        if (bestNet != null)
        {
            using var best = Rnn.Deserialize(bestNet);
            trainReport = Evaluate(best, data, train, monitorIds);
            validationReport = Evaluate(best, data, data.Validation);
            testReport = Evaluate(best, data, data.Test);
        }

        return new TrainingResult
        {
            BestNet = bestNet,
            BestEpoch = bestEpoch,
            Epochs = epochs,
            StopReason = stopReason,
            TrainReport = trainReport,
            ValidationReport = validationReport,
            TestReport = testReport,
            Elapsed = stopwatch.Elapsed,
        };
    }

    /// <summary>
    /// Returns sorted ids of a fixed random subset of at most <paramref name="limit"/> training samples.
    /// </summary>
    private static int[] SelectMonitorSamples(int count, int limit, int seed)
    {
        var ids = Enumerable.Range(0, count).ToArray();

        if (count <= limit)
            return ids;

        new Random(seed).Shuffle(ids);
        var result = ids.AsSpan(0, limit).ToArray();
        Array.Sort(result);
        return result;
    }
}
