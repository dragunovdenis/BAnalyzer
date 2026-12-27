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

using System.Text.RegularExpressions;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;
using BAnalyzerCore.Prediction.Search;

namespace BAnalyzerCoreTest;

[TestClass]
public class HyperParameterSearchTest
{
    /// <summary>
    /// Synchronous progress receiver.
    /// </summary>
    private sealed class SyncProgress(Action<SearchProgress> action) : IProgress<SearchProgress>
    {
        public void Report(SearchProgress value) => action(value);
    }

    private string _folder;

    [TestInitialize]
    public void Initialize() => _folder = Path.Combine(Path.GetTempPath(), "RnnSearchTest_" + Guid.NewGuid().ToString("N"));

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    /// <summary>
    /// Returns hourly candles whose direction repeats that of the previous candle with the given probability.
    /// </summary>
    private static List<KLine> Candles(int count, double persistence, int seed = 7)
    {
        var random = new Random(seed);
        var result = new List<KLine>();
        var close = 100.0;
        var up = true;
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        for (var i = 0; i < count; i++)
        {
            var open = close;
            up = random.NextDouble() < persistence ? up : !up;
            close = open * (1 + (up ? 0.01 : -0.01) * (0.5 + random.NextDouble()));
            result.Add(new KLine
            {
                OpenTime = start.AddHours(i),
                CloseTime = start.AddHours(i + 1).AddMilliseconds(-1),
                OpenPrice = open,
                ClosePrice = close,
                HighPrice = Math.Max(open, close) * 1.001,
                LowPrice = Math.Min(open, close) * 0.999,
                Volume = 10 + random.NextDouble(),
            });
        }

        return result;
    }

    private static readonly SearchOptions Options = new()
    {
        CandidateCount = 6, SecondRoundCount = 3, FinalistCount = 2, SeedCount = 2, FinalSeedCount = 3, VolumeLookback = 3,
        RefinementCount = 0,
    };

    private static readonly SearchTarget Target = new("Binance", "SOLUSDT", "BTCUSDT", new TimeGranularity("1h", 3600).Encode(),
        new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc));

    private static readonly SearchSpace Space = new()
    {
        Depth = new IntRange(2, 6), LayerSize = new IntRange(2, 6), LearningRate = new RealRange(0.05, 0.5),
        BatchSizes = [16, 32], FeatureSets = [FeatureSet.Core, FeatureSet.Core | FeatureSet.Calendar],
    };

    private static Candidate Baseline(double learningRate = 0.1) => new(4, FeatureSet.Core,
        new TrainingOptions { HiddenLayers = [4], LearningRate = learningRate, BatchSize = 32, MaxEpochs = 3, EarlyStopPatience = 3 });

    private static (SearchState State, SearchData Data) Create(List<KLine> candles, Candidate baseline = null, SearchOptions options = null)
    {
        var state = new SearchState(Target, baseline ?? Baseline(), Space, options ?? Options);
        return (state, new SearchData(candles, null, state));
    }

    private static bool Run(SearchState state, SearchData data, int threads = 4) =>
        HyperParameterSearch.Run(state, data, threads, null, null, CancellationToken.None);

    /// <summary>
    /// Returns a comparable description of the results.
    /// </summary>
    private static string Describe(SearchState state) => string.Join("\n", state.Trials
        .OrderBy(x => x.Candidate).ThenBy(x => x.Fold).ThenBy(x => x.SeedIndex)
        .Select(x => $"{x.Candidate} {x.Fold} {x.SeedIndex} {string.Join(" ", x.BlockSkills.Select(y => y.ToString("R")))}"));

    [TestMethod]
    public void CandidatesAreReproducibleAndWithinTheSpace()
    {
        // Act
        var few = Space.Generate(Baseline(), 10, seed: 3);
        var many = Space.Generate(Baseline(), 50, seed: 3);

        // Assert
        Assert.HasCount(50, many);
        Assert.AreEqual(Baseline().ToString(), many[0].ToString());
        CollectionAssert.AreEqual(few.Select(x => x.ToString()).ToArray(), many.Take(10).Select(x => x.ToString()).ToArray());
        Assert.HasCount(50, many.Select(x => x.ToString()).Distinct());
        Assert.AreNotEqual(many[1].ToString(), Space.Generate(Baseline(), 2, seed: 4)[1].ToString());

        foreach (var x in many.Skip(1))
        {
            Assert.IsTrue(x.Depth is >= 2 and <= 6);
            Assert.IsTrue(x.Training.HiddenLayers.Single() is >= 2 and <= 6);
            Assert.IsTrue(x.Training.LearningRate is >= 0.05 and <= 0.5);
            Assert.IsTrue(x.Training.L2 is 0 or >= 1e-5 and <= 1e-2);
        }

        Assert.IsTrue(many.Any(x => x.Training.L2 == 0) && many.Any(x => x.Features.HasFlag(FeatureSet.Calendar)));
    }

    [TestMethod]
    public void FixedParametersKeepTheirValuesAndSmallSpacesAreExhausted()
    {
        // Arrange
        var space = new SearchSpace { Depth = new IntRange(3, 5), LayerSize = null, LearningRate = null, BatchSizes = null, L2 = null };

        // Act
        var candidates = space.Generate(Baseline(), 20, seed: 1);

        // Assert
        CollectionAssert.AreEquivalent(new[] { 3, 4, 5 }, candidates.Select(x => x.Depth).ToArray());
        Assert.IsTrue(candidates.All(x => x.Training == candidates[0].Training && x.Features == FeatureSet.Core));
    }

    [TestMethod]
    public void WeightCountIncludesRecurrentWeights()
    {
        // Two hidden layers of sizes 4 and 3 on top of 5 features: 4 * (5 + 4 + 1) + 3 * (4 + 3 + 1) + 1 * (3 + 1 + 1).
        var candidate = new Candidate(4, FeatureSet.Core, new TrainingOptions { HiddenLayers = [4, 3] });
        Assert.AreEqual(69, candidate.WeightCount);
    }

    [TestMethod]
    public void FoldsAreChronologicalSeparatedAndCommonToAllCandidates()
    {
        // Arrange
        var candles = Candles(1000, 0.8);
        candles[400] = KLine.Invalid(candles[400].OpenTime, candles[400].CloseTime);
        var (state, data) = Create(candles);
        var maxDepth = state.Candidates.Max(x => x.Depth);
        PredictionDataset previous = null;

        for (var fold = 0; fold < data.FoldCount; fold++)
        {
            // Act
            var sets = state.Candidates.Select(x => data.BuildFold(x, fold)).ToArray();
            var first = sets[0];

            // Assert
            Assert.IsTrue(first.Validation.EndIndex(0) - first.Train.EndIndex(first.Train.Count - 1) >= maxDepth + 3 + 1);
            Assert.IsTrue(first.Test.EndIndex(0) - first.Validation.EndIndex(first.Validation.Count - 1) >= maxDepth + 3 + 1);
            Assert.IsTrue(first.Test.End < data.HoldoutBegin);

            foreach (var set in sets)
            {
                foreach (var (x, y) in new[] { (first.Train, set.Train), (first.Validation, set.Validation), (first.Test, set.Test) })
                {
                    Assert.AreEqual(x.Count, y.Count);
                    CollectionAssert.AreEqual(Enumerable.Range(0, x.Count).Select(x.EndIndex).ToArray(),
                        Enumerable.Range(0, y.Count).Select(y.EndIndex).ToArray());
                }
            }

            if (previous != null)
            {
                Assert.IsTrue(previous.Test.End < first.Test.Begin);
                Assert.IsTrue(previous.Train.Count < first.Train.Count);
            }

            previous = first;
        }

        var final = data.BuildFinal(state.Candidates[0]);
        Assert.AreEqual(data.HoldoutBegin, final.Test.Begin);
        Assert.AreEqual(candles[^1].OpenTime, data.HoldoutEnd);
    }

    [TestMethod]
    public void SearchNeverSeesTheHoldout()
    {
        // Arrange
        var candles = Candles(700, 0.8);
        var (state, data) = Create(candles);
        var holdoutIndex = candles.FindIndex(x => x.OpenTime == data.HoldoutBegin);
        Assert.IsTrue(holdoutIndex > data.SearchCandles.Count);
        // The candles of the holdout are replaced with completely different ones.
        var changed = candles.Take(data.SearchCandles.Count)
            .Concat(Candles(700, 0.1, seed: 99).Skip(data.SearchCandles.Count)).ToList();
        var (changedState, changedData) = Create(changed);

        // Act
        Run(state, data);
        Run(changedState, changedData);

        // Assert
        Assert.AreEqual(Describe(state), Describe(changedState));
        Assert.AreEqual(SearchRanking.FindWinner(state), SearchRanking.FindWinner(changedState));
    }

    [TestMethod]
    public void AuxiliaryCoinIsSupported()
    {
        // Arrange
        var candles = Candles(700, 0.8);
        var auxiliary = Candles(700, 0.5, seed: 5).Skip(50).ToList();
        var space = Space with { FeatureSets = [FeatureSet.Core | FeatureSet.Auxiliary, FeatureSet.Core | FeatureSet.Calendar | FeatureSet.Auxiliary] };
        var state = new SearchState(Target, Baseline() with { Features = FeatureSet.Core | FeatureSet.Auxiliary }, space, Options);
        var data = new SearchData(candles, auxiliary, state);

        // Act
        var completed = Run(state, data);

        // Assert
        Assert.IsTrue(completed);
        Assert.IsNotNull(SearchRanking.FindWinner(state));
        var first = data.BuildFold(state.Candidates[0], 0);
        Assert.AreEqual(2 * FeatureExtractor.CoreFeatureCount, first.FeatureCount);
        // Nothing can be learned from the period before the listing of the auxiliary coin.
        Assert.IsTrue(first.Train.TargetOpenTime(0) > auxiliary[0].OpenTime);
    }

    [TestMethod]
    public void RoundsEliminateCandidatesButKeepCurrentSettings()
    {
        // Arrange (the current settings do not learn anything, so they are among the worst ones)
        var (state, data) = Create(Candles(700, 0.9), Baseline(learningRate: 1e-6));
        var progress = new List<SearchProgress>();

        // Act
        var completed = HyperParameterSearch.Run(state, data, 4, null, new SyncProgress(progress.Add), CancellationToken.None);

        // Assert
        Assert.IsTrue(completed);
        var rounds = SearchRanking.PlanRounds(state);
        Assert.HasCount(6, rounds[0]);
        Assert.HasCount(4 * 2, rounds[1]);
        Assert.HasCount(0, rounds[2]);
        Assert.HasCount(3 * 3, rounds[3]);
        Assert.IsTrue(rounds.Where(x => x.Length > 0).All(round => round.Any(x => x.Candidate == 0)));
        Assert.AreEqual(rounds.Sum(x => x.Length), state.Trials.Count);
        Assert.HasCount(state.Trials.Count, state.Trials.Select(x => (x.Candidate, x.Fold, x.SeedIndex)).Distinct());
        Assert.AreEqual(new SearchProgress(4, 9, 9), progress[^1]);

        var ranking = SearchRanking.Rank(state);
        Assert.HasCount(6, ranking);
        CollectionAssert.AreEqual(new[] { 3, 3, 3, 2, 1, 1 }, ranking.Select(x => x.Stage).ToArray());
        Assert.AreEqual(0, ranking[2].Id);
        Assert.AreEqual(0, ranking[2].VersusBaseline.Difference);
        Assert.IsTrue(ranking[0].VersusBaseline.Difference > 2 * ranking[0].VersusBaseline.StandardError);
    }

    [TestMethod]
    public void ResultDoesNotDependOnThreadsAndInterruptions()
    {
        // Arrange
        var candles = Candles(600, 0.8);
        var (expected, data) = Create(candles);
        var (interrupted, _) = Create(candles);
        var store = new SearchStore(_folder);
        Run(expected, data, threads: 1);
        var runs = 0;

        // Act: the search is interrupted after every few trainings, stored and continued from the file.
        for (var completed = false; !completed; runs++)
        {
            using var cancellation = new CancellationTokenSource();
            var budget = 5;
            store.Save(interrupted);
            completed = HyperParameterSearch.Run(interrupted, data, 3, state =>
            {
                store.Save(state);

                if (--budget == 0)
                    cancellation.Cancel();
            }, null, cancellation.Token);
            interrupted = SearchStore.Load(store.GetPath(interrupted));
        }

        // Assert
        Assert.IsGreaterThan(2, runs);
        Assert.AreEqual(Describe(expected), Describe(interrupted));
        Assert.AreEqual(SearchRanking.FindWinner(expected), SearchRanking.FindWinner(interrupted));
    }

    [TestMethod]
    public void FindsBetterParametersForPredictableSeries()
    {
        // Arrange (the learning rate of the current settings is far too small)
        var (state, data) = Create(Candles(1500, 0.9), Baseline(learningRate: 1e-5));
        Run(state, data);

        // Act
        var nets = HyperParameterSearch.CompareOnHoldout(state, data, 4, null, null, CancellationToken.None);

        // Assert
        Assert.AreEqual(SearchVerdict.Better, state.Final.Verdict);
        Assert.HasCount(3, nets);
        Assert.IsGreaterThan(0.8, state.Final.WinnerResults.Min(x => x.Accuracy));
        Assert.AreEqual(state.Final.WinnerResults.Average(x => x.Skill) - state.Final.BaselineResults.Average(x => x.Skill), state.Final.Difference, 1e-9);
        Assert.AreEqual(nets[0].TestReport.LogLossSkill, state.Final.WinnerResults[0].RawSkill, 1e-9);
        Assert.AreEqual(data.HoldoutBegin, state.Final.HoldoutBegin);
    }

    [TestMethod]
    public void FindsNoImprovementInNoise()
    {
        // The verdict on noise must be "better" only by a rare accident: several independent series are tried.
        for (var seed = 1; seed <= 4; seed++)
        {
            // Arrange
            var (state, data) = Create(Candles(1500, 0.5, seed));
            Run(state, data);

            // Act
            HyperParameterSearch.CompareOnHoldout(state, data, 4, null, null, CancellationToken.None);

            // Assert
            Assert.AreNotEqual(SearchVerdict.Better, state.Final.Verdict, $"seed {seed}");
        }
    }

    /// <summary>
    /// Returns a state with one fold and one seed and the given block skills of the candidates.
    /// </summary>
    private static SearchState CreateState(params double[][] blockSkills)
    {
        var options = Options with { CandidateCount = 3, SecondRoundCount = 3, FinalistCount = 3, SeedCount = 1, FoldCount = 1 };
        var state = new SearchState(Target, Baseline(), Space, options);

        for (var id = 0; id < blockSkills.Length; id++)
            state.Trials.Add(new TrialResult { Candidate = id, BlockSkills = blockSkills[id] });

        return state;
    }

    private static double[] Blocks(double mean, double noise) =>
        Enumerable.Range(0, SearchOptions.BlockCount).Select(i => mean + (i % 2 == 0 ? noise : -noise)).ToArray();

    [TestMethod]
    public void SmallestOfEquallyGoodCandidatesWins()
    {
        // Arrange
        var weights = CreateState().Candidates.Select(x => x.WeightCount).ToArray();
        var smallest = Array.IndexOf(weights, weights.Min());
        var other = Array.IndexOf(weights, weights.Max());
        Assert.AreNotEqual(smallest, other);

        SearchState Create(double difference)
        {
            var skills = Enumerable.Range(0, 3).Select(_ => Blocks(-1, 0)).ToArray();
            skills[other] = Blocks(0.5, 0.1);
            skills[smallest] = Blocks(0.5 - difference, 0);
            return CreateState(skills);
        }

        // Act / Assert (the standard error of the difference is about 0.033)
        Assert.AreEqual(smallest, SearchRanking.FindWinner(Create(0.02)));
        Assert.AreEqual(other, SearchRanking.FindWinner(Create(0.05)));
    }

    [TestMethod]
    public void DivergedAndMissingTrainingsAreHandled()
    {
        Assert.IsNull(SearchRanking.FindWinner(CreateState(Blocks(0, 0), Blocks(1, 0))));
        var state = CreateState(Blocks(0, 0), null, Blocks(0.5, 0));
        Assert.AreEqual(2, SearchRanking.FindWinner(state));
        Assert.AreEqual(1, SearchRanking.Rank(state)[^1].Id);
    }

    [TestMethod]
    public void PairedComparisonIsComputedCorrectly()
    {
        // Act
        var comparison = PairedComparison.Create([1, 2, 3, 4], [0, 2, 2, 2], seedVariance: 0.25);

        // Assert: differences 1, 0, 1, 2 have mean 1 and variance 2 / 3.
        Assert.AreEqual(1.0, comparison.Difference, 1e-12);
        Assert.AreEqual(Math.Sqrt(2.0 / 3 / 4 + 0.25), comparison.StandardError, 1e-12);
        CollectionAssert.AreEqual(new[] { 1.5, 4.0 }, PairedComparison.BlockMeans([1, 2, 3, 4, 5], 2).ToArray());
        Assert.Throws<ArgumentException>(() => PairedComparison.Create([1], [2], 0));
    }

    [TestMethod]
    public void VerdictFollowsTheConfidenceInterval()
    {
        FinalComparison Final(double difference, int winner = 1) => new() { Winner = winner, Difference = difference, StandardError = 1 };
        Assert.AreEqual(SearchVerdict.Better, Final(2.1).Verdict);
        Assert.AreEqual(SearchVerdict.NoReliableImprovement, Final(1.9).Verdict);
        Assert.AreEqual(SearchVerdict.Worse, Final(-2.1).Verdict);
        Assert.AreEqual(SearchVerdict.NoReliableImprovement, Final(0, winner: 0).Verdict);
    }

    [TestMethod]
    public void StoredSearchesRoundTripAndBrokenFilesAreSkipped()
    {
        // Arrange
        var store = new SearchStore(_folder);
        var state = CreateState(Blocks(0.1, 1e-17), null, Blocks(1.0 / 3, 0));
        state.Final = new FinalComparison { Winner = 2, Difference = 1.0 / 7, StandardError = 0.01, WinnerResults = [new HoldoutResult { Skill = 0.1 }], BaselineResults = [new HoldoutResult()] };
        store.Save(state);
        File.WriteAllText(Path.Combine(_folder, "broken" + SearchStore.Extension), "<SearchState");

        // Act
        var loaded = store.List().Single();

        // Assert
        Assert.AreEqual(state.Id, loaded.Id);
        Assert.AreEqual(state.Options, loaded.Options);
        Assert.AreEqual(state.Final.Difference, loaded.Final.Difference);
        Assert.AreEqual(state.Final.WinnerResults[0], loaded.Final.WinnerResults[0]);
        Assert.AreEqual(state.Target, loaded.Target);
        Assert.AreEqual(state.Space.Depth, loaded.Space.Depth);
        Assert.AreEqual(state.InitialCandidateCount, loaded.InitialCandidateCount);
        CollectionAssert.AreEqual(state.Candidates.Select(x => x.ToString()).ToArray(), loaded.Candidates.Select(x => x.ToString()).ToArray());
        CollectionAssert.AreEqual(state.Trials[2].BlockSkills, loaded.Trials[2].BlockSkills);
        Assert.IsNull(loaded.Trials[1].BlockSkills);
        Assert.Throws<InvalidDataException>(() => SearchStore.Load(Path.Combine(_folder, "broken" + SearchStore.Extension)));
    }

    [TestMethod]
    public void DifferentDataAndTooShortHistoryAreRefused()
    {
        // Arrange
        var (state, data) = Create(Candles(600, 0.8));
        HyperParameterSearch.Run(state, data, 1, null, null, new CancellationToken(true));
        var (_, longerData) = Create(Candles(610, 0.8));

        // Act / Assert
        Assert.HasCount(0, state.Trials);
        Assert.Throws<InvalidOperationException>(() => Run(state, longerData));
        Assert.Throws<InvalidOperationException>(() => HyperParameterSearch.CompareOnHoldout(state, data, 1, null, null, CancellationToken.None));
        Assert.Throws<InvalidOperationException>(() => Create(Candles(100, 0.8)));
    }

    [TestMethod]
    public void RefinementAddsReproducibleNeighboursOfTheBestCandidates()
    {
        // Arrange
        var options = Options with { RefinementCount = 5 };
        var candles = Candles(700, 0.9);
        var (state, data) = Create(candles, options: options);
        var (repeated, _) = Create(candles, options: options);
        var initial = state.Candidates;

        // Act (the second search is interrupted after the refined candidates have been created)
        Run(state, data);
        using var cancellation = new CancellationTokenSource();
        HyperParameterSearch.Run(repeated, data, 2, x =>
        {
            if (x.IsRefined)
                cancellation.Cancel();
        }, null, cancellation.Token);
        Assert.HasCount(6 + 5, repeated.Candidates);
        Run(repeated, data);

        // Assert
        Assert.AreEqual(Describe(state), Describe(repeated));
        CollectionAssert.AreEqual(initial, state.Candidates.Take(6).ToArray());
        var refined = state.Candidates.Skip(6).ToArray();
        Assert.HasCount(5, refined);
        Assert.HasCount(11, state.Candidates.Select(x => x.ToString()).Distinct());
        var rounds = SearchRanking.PlanRounds(state);
        Assert.HasCount(5 * 3, rounds[2]);
        Assert.IsTrue(rounds[2].All(x => x.Candidate >= 6 && x.SeedIndex == 0));
        Assert.IsNotNull(SearchRanking.FindWinner(state));

        // Each refined candidate is close to one of the best ones.
        var parents = SearchRanking.SelectParents(state).Select(x => state.Candidates[x]).ToArray();
        Assert.HasCount(2, parents);

        foreach (var x in refined)
        {
            Assert.IsTrue(x.Depth is >= 2 and <= 6 && x.Training.HiddenLayers.Single() is >= 2 and <= 6);
            Assert.IsTrue(parents.Any(y => x.Training.LearningRate / y.Training.LearningRate is > 0.49 and < 2.04 &&
                Math.Abs(x.Training.HiddenLayers[0] - y.Training.HiddenLayers[0]) <= 3 && Math.Abs(x.Depth - y.Depth) <= 3), x.ToString());
        }
    }

    [TestMethod]
    public void ConfidenceIsCorrectedInTheScoreWithoutChangingTheTrainings()
    {
        // Arrange: enough outcomes for the correction; the series changes its character, so the nets are overconfident.
        var candles = Candles(9_000, 0.75);
        var second = Candles(21_001, 0.55, seed: 3).Skip(1).ToArray();
        var last = candles[^1];
        var scale = last.ClosePrice / second[0].OpenPrice;
        candles.AddRange(second.Select((x, i) => x with
        {
            OpenTime = last.OpenTime.AddHours(i + 1), CloseTime = last.OpenTime.AddHours(i + 2).AddMilliseconds(-1),
            OpenPrice = x.OpenPrice * scale, ClosePrice = x.ClosePrice * scale, HighPrice = x.HighPrice * scale, LowPrice = x.LowPrice * scale,
        }));
        var baseline = Baseline() with { Training = Baseline().Training with { MaxEpochs = 1 } };
        var options = Options with { CandidateCount = 1, SecondRoundCount = 1, FinalistCount = 1, SeedCount = 1, FoldCount = 1, TrainFraction = 0.4, ValidationFraction = 0.4, ScoreFraction = 0.3, StopFraction = 0.2 };
        var (corrected, data) = Create(candles, baseline, options);
        var (raw, _) = Create(candles, baseline, options with { ScoreCorrected = false });

        // Act
        Run(corrected, data);
        Run(raw, data);

        // Assert
        var (x, y) = (corrected.Trials.Single(), raw.Trials.Single());
        Assert.AreEqual(x.Accuracy, y.Accuracy);
        Assert.AreEqual(x.RawSkill, y.RawSkill);
        // The blocks can differ in size by one candle.
        Assert.AreEqual(y.RawSkill, y.Skill, 1e-3);
        Assert.IsGreaterThan(y.Skill + 0.002, x.Skill);
    }

    [TestMethod]
    public void ModelOfTheWinnerReproducesItsResult()
    {
        // Arrange
        var candles = Candles(900, 0.9);
        candles[500] = KLine.Invalid(candles[500].OpenTime, candles[500].CloseTime);
        var (state, data) = Create(candles);
        Run(state, data);
        var nets = HyperParameterSearch.CompareOnHoldout(state, data, 4, null, null, CancellationToken.None);
        var winner = state.Candidates[state.Final.Winner];

        // Act
        using var model = data.CreateModel(Target, winner, nets[0], Target.ToUtc);

        // Assert
        Assert.AreEqual("SOLUSDT", model.Info.Symbol);
        Assert.IsNull(model.Info.AuxiliarySymbol, "The winner has no auxiliary features");
        Assert.AreEqual(winner.Depth, model.Info.Depth);
        var test = ModelEvaluator.Evaluate(model, candles, model.Info.Test.Begin, model.Info.Test.End);
        Assert.AreEqual(model.Info.Test.Count, test.Count);
        Assert.AreEqual(state.Final.WinnerResults[0].RawSkill, test.Report.LogLossSkill, 1e-9);
        // The windows of the winner recover from a gap sooner than the longest ones.
        Assert.AreEqual(model.Info.Train.Count, ModelEvaluator.Evaluate(model, candles, model.Info.Train.Begin, model.Info.Train.End).Count);
    }

    [TestMethod]
    public void WholeSearchRunsFromTheCacheAndIsStored()
    {
        // Arrange: the cache contains more candles than there were when the search was created.
        var candles = Candles(900, 0.9);
        var grid = new Dictionary<string, IReadOnlyList<KLine>> { ["SOLUSDT"] = candles };
        var target = Target with { AuxiliarySymbol = null, ToUtc = candles[799].CloseTime.AddMinutes(1) };
        var state = new SearchState(target, Baseline(), Space, Options);
        var store = new SearchStore(_folder);
        var data = SearchRunner.CreateData(state, x => (grid[x.Symbol].Where(y => y.CloseTime < x.ToUtc).ToArray(), null));

        // Act
        Assert.IsNull(SearchRunner.Run(state, data, store, 4, null, new CancellationToken(true)));
        using var model = SearchRunner.Run(state, data, store, 4, null, CancellationToken.None);

        // Assert
        Assert.AreEqual(candles[799].OpenTime, data.HoldoutEnd);
        Assert.IsNotNull(store.List().Single().Final);
        Assert.IsTrue(state.Final.WinnerResults.Any(x => Math.Abs(x.RawSkill - model.Info.TestReport.LogLossSkill) < 1e-9));
        Assert.Contains("search", model.Info.Note);
    }

    [TestMethod]
    public void SearchIsContinuedAfterMoreCandlesHaveBeenDownloaded()
    {
        // Arrange: at first a part of the candles is cached; the auxiliary coin has even fewer.
        var all = Candles(1_100, 0.9);
        var auxiliary = Candles(1_100, 0.6, seed: 8);
        var baseline = Baseline() with { Features = FeatureSet.Core | FeatureSet.Auxiliary };
        var state = new SearchState(Target, baseline, Space with { FeatureSets = null }, Options);
        var isComplete = false;

        IReadOnlyList<KLine> Get(List<KLine> candles, SearchTarget target, int skip, int count) => (isComplete ? candles : candles.Skip(skip).Take(count))
            .Where(x => x.OpenTime >= target.FromUtc && x.CloseTime < target.ToUtc).ToArray();
        SearchData CreateData(SearchState x) => SearchRunner.CreateData(x, target => (Get(all, target, 50, 900), Get(auxiliary, target, 100, 800)));

        // Act
        var data = CreateData(state);
        using var cancellation = new CancellationTokenSource();
        Assert.IsFalse(HyperParameterSearch.Run(state, data, 1, x => cancellation.Cancel(), null, cancellation.Token));
        isComplete = true;
        var continued = CreateData(state);

        // Assert
        Assert.AreEqual(all[100].OpenTime, state.Target.FromUtc);
        Assert.AreEqual(all[899].OpenTime, data.HoldoutEnd);
        Assert.AreEqual(data.Signature, continued.Signature);
        Assert.IsTrue(Run(state, continued));
    }

    [TestMethod]
    public void SingleFoldCanBeRefined()
    {
        // Arrange
        var (state, data) = Create(Candles(700, 0.9), options: Options with { FoldCount = 1, RefinementCount = 4 });

        // Act / Assert
        Assert.IsTrue(Run(state, data));
        Assert.HasCount(6 + 4, state.Candidates);
        Assert.HasCount(4, SearchRanking.PlanRounds(state)[2]);
        Assert.IsNotNull(SearchRanking.FindWinner(state));
    }

    [TestMethod]
    [DataRow(0.0)]
    [DataRow(0.000123)]
    public void SingleValuesFixTheParametersEvenIfTheCurrentSettingsDiffer(double l2)
    {
        // Arrange
        var space = new SearchSpace
        {
            Depth = new IntRange(5, 9), LayerSize = new IntRange(3, 3), LearningRate = new RealRange(0.125, 0.125), BatchSizes = [64], L2 = new RealRange(l2, l2),
        };
        var baseline = Baseline() with { Training = Baseline().Training with { HiddenLayers = [8, 8], L2 = 0.01 } };

        // Act
        var generated = space.Generate(baseline, 50, seed: 1).Skip(1).ToArray();
        var refined = space.Refine([baseline], [baseline], 50, seed: 2);

        // Assert
        Assert.HasCount(5, generated);
        Assert.IsGreaterThan(0, refined.Count);

        foreach (var x in generated.Concat(refined))
        {
            Assert.IsTrue(x.Depth is >= 5 and <= 9);
            Assert.AreEqual(3, x.Training.HiddenLayers.Single());
            Assert.AreEqual(0.125, x.Training.LearningRate);
            Assert.AreEqual(64, x.Training.BatchSize);
            Assert.AreEqual(l2, x.Training.L2);
        }

        Assert.ThrowsExactly<ArgumentException>(() => new SearchSpace { L2 = new RealRange(0, 1) }.Validate());
        Assert.ThrowsExactly<ArgumentException>(() => new SearchSpace { LearningRate = new RealRange(0, 0) }.Validate());
    }

    [TestMethod]
    [DataRow("<Space.*</Space>", "")]
    [DataRow("<Target.*</Target>", "")]
    [DataRow("<GranularityCode>.*?</GranularityCode>", "")]
    [DataRow("<GranularityCode>.*?</GranularityCode>", "<GranularityCode>1h</GranularityCode>")]
    [DataRow("<Training .*?</Training>|<Training>.*?</Training>", "")]
    [DataRow("<WinnerResults.*</WinnerResults>", "")]
    [DataRow("<Winner>.*?</Winner>", "<Winner>99</Winner>")]
    [DataRow("<InitialCandidateCount>.*?</InitialCandidateCount>", "")]
    [DataRow("<FoldCount>.*?</FoldCount>", "<FoldCount>0</FoldCount>")]
    [DataRow("</Candidates>.*", "")]
    [DataRow(".*", "")]
    public void DamagedFilesAreReportedAndSkipped(string pattern, string replacement)
    {
        // Arrange
        var store = new SearchStore(_folder);
        var state = new SearchState(Target, Baseline(), Space, Options);
        var result = new HoldoutResult { Skill = 0.1 };
        state.Final = new FinalComparison { Winner = 1, WinnerResults = [result], BaselineResults = [result] };
        store.Save(state);
        Assert.HasCount(1, store.List());
        var path = store.GetPath(state);
        var text = File.ReadAllText(path);
        var damaged = Regex.Replace(text, pattern, replacement, RegexOptions.Singleline);
        Assert.AreNotEqual(text, damaged);

        // Act
        File.WriteAllText(path, damaged);

        // Assert
        Assert.ThrowsExactly<InvalidDataException>(() => SearchStore.Load(path));
        Assert.HasCount(0, store.List());
    }

    [TestMethod]
    public void SavingWaitsUntilTheFileIsNoLongerInUse()
    {
        // Arrange
        var store = new SearchStore(_folder);
        var state = new SearchState(Target, Baseline(), Space, Options);
        store.Save(state);
        state.Trials.Add(new TrialResult { BlockSkills = [0.5] });

        // Act
        var file = File.Open(store.GetPath(state), FileMode.Open, FileAccess.Read, FileShare.Read);
        var saving = Task.Run(() => store.Save(state));
        Assert.IsFalse(saving.Wait(TimeSpan.FromMilliseconds(600)), "The file cannot be replaced yet");
        file.Dispose();

        // Assert
        Assert.IsTrue(saving.Wait(TimeSpan.FromSeconds(10)));
        Assert.HasCount(1, store.List().Single().Trials);
    }

    [TestMethod]
    public void UsesOfTheHoldoutAreCounted()
    {
        // Arrange
        var store = new SearchStore(_folder);
        var begin = Target.ToUtc.AddDays(-30);

        void Save(SearchTarget target, DateTime holdoutBegin, bool finished = true)
        {
            var state = new SearchState(target, Baseline(), Space, Options);
            state.Final = finished ? new FinalComparison
            {
                HoldoutBegin = holdoutBegin, HoldoutEnd = holdoutBegin.AddDays(30),
                WinnerResults = [new HoldoutResult()], BaselineResults = [new HoldoutResult()],
            } : null;
            store.Save(state);
        }

        Save(Target, begin);
        Save(Target with { AuxiliarySymbol = null, ToUtc = Target.ToUtc.AddDays(1) }, begin.AddDays(10));
        Save(Target, begin, finished: false);
        Save(Target, begin.AddDays(-31));
        Save(Target with { Symbol = "ETHUSDT" }, begin);
        Save(Target with { GranularityCode = new TimeGranularity("15m", 900).Encode() }, begin);

        // Act / Assert
        Assert.AreEqual(2, store.CountHoldoutUses(new SearchState(Target, Baseline(), Space, Options), begin, begin.AddDays(30)));
    }

    [TestMethod]
    public void ErrorsOfTheWorkersAreReported()
    {
        var (state, data) = Create(Candles(600, 0.8));
        var e = Assert.Throws<IOException>(() => HyperParameterSearch.Run(state, data, 3,
            _ => throw new IOException("disk full"), null, CancellationToken.None));
        Assert.AreEqual("disk full", e.Message);
    }
}
