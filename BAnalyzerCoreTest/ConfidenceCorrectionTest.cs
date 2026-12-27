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

using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;

namespace BAnalyzerCoreTest;

[TestClass]
public class ConfidenceCorrectionTest
{
    private static readonly DateTime Start = new(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static double Sigmoid(double x) => 1 / (1 + Math.Exp(-x));

    /// <summary>
    /// Returns predictions of consecutive hourly candles whose outcomes agree with the log-odds of the predictions
    /// multiplied by the slope that the given function returns for the index of the candle.
    /// </summary>
    private static RangeEvaluation Predictions(int count, Func<int, double> slope, int seed = 1, int firstHour = 0)
    {
        var random = new Random(seed);
        var candles = Enumerable.Range(firstHour, count).Select(i => new KLine
        {
            OpenTime = Start.AddHours(i), CloseTime = Start.AddHours(i + 1).AddMilliseconds(-1),
        }).ToArray();
        var logits = candles.Select(_ => 3 * (random.NextDouble() - 0.5)).ToArray();
        var labels = logits.Select((x, i) => random.NextDouble() < Sigmoid(slope(i) * x) ? 1.0 : 0.0).ToArray();
        var pUp = logits.Select(Sigmoid).ToArray();
        var returns = labels.Select(x => 0.01 * (x - 0.5)).ToArray();

        return new RangeEvaluation
        {
            Candles = candles,
            TargetIndices = Enumerable.Range(0, count).ToArray(),
            PUp = pUp,
            Labels = labels,
            NextReturns = returns,
            LastReturns = new double[count],
            Report = DirectionEvaluator.Evaluate(pUp, labels, returns, new double[count]),
        };
    }

    [TestMethod]
    [DataRow(0.4)]
    [DataRow(1.0)]
    [DataRow(1.5)]
    public void FitFindsTheSlopeOfTheOutcomes(double slope)
    {
        // Arrange
        var data = Predictions(40_000, _ => slope);

        // Act
        var correction = ConfidenceCorrection.Fit(data.PUp, data.Labels);

        // Assert
        Assert.AreEqual(slope, correction.Slope, 0.06);
        Assert.AreEqual(40_000, correction.SampleCount);

        double LogLoss(double s) => data.PUp.Select((p, i) =>
            DirectionEvaluator.CrossEntropy(new ConfidenceCorrection(s, 0).Apply(p), data.Labels[i])).Sum();

        Assert.IsLessThan(LogLoss(correction.Slope - 0.01), LogLoss(correction.Slope));
        Assert.IsLessThan(LogLoss(correction.Slope + 0.01), LogLoss(correction.Slope));
    }

    [TestMethod]
    public void TiesPullTheConfidenceDown()
    {
        // Arrange: half of the candles are flat.
        var data = Predictions(20_000, _ => 1);
        var labels = data.Labels.Select((x, i) => i % 2 == 0 ? 0.5 : x).ToArray();

        // Act & Assert
        Assert.IsLessThan(ConfidenceCorrection.Fit(data.PUp, data.Labels).Slope - 0.3, ConfidenceCorrection.Fit(data.PUp, labels).Slope);
    }

    [TestMethod]
    [DataRow(-1.0, ConfidenceCorrection.MinSlope)]
    [DataRow(5.0, ConfidenceCorrection.MaxSlope)]
    public void DirectionIsKeptWhateverTheOutcomes(double slope, double expected)
    {
        // Arrange
        var data = Predictions(10_000, _ => slope);

        // Act
        var correction = ConfidenceCorrection.Fit(data.PUp, data.Labels);

        // Assert
        Assert.AreEqual(expected, correction.Slope, 1e-9);
        Assert.AreEqual(0.5, correction.Apply(0.5));

        foreach (var p in new[] { 0, 1e-9, 0.2, 0.499999, 0.500001, 0.7, 1 - 1e-9, 1 })
        {
            Assert.AreEqual(DirectionEvaluator.PredictsUp(p), DirectionEvaluator.PredictsUp(correction.Apply(p)), $"p = {p}");
            Assert.IsTrue(correction.Apply(p) is > 0 and < 1, $"p = {p}");
        }
    }

    [TestMethod]
    public void TooFewOutcomesGiveNoCorrection()
    {
        // Arrange
        var count = ConfidenceCorrection.MinSampleCount;
        var data = Predictions(count, _ => 0.5);
        var few = Predictions(100, _ => 0.5);

        // Act & Assert
        Assert.IsNotNull(ConfidenceCorrection.Fit(data.PUp, data.Labels));
        Assert.IsNull(ConfidenceCorrection.Fit(data.PUp.Take(count - 1).ToArray(), data.Labels.Take(count - 1).ToArray()));
        Assert.IsNull(CorrectedEvaluation.Create(few, Predictions(100, _ => 0.5, firstHour: 100)));
        Assert.IsTrue(ConfidenceCorrection.IsAvailable(new TimeGranularity("4h", 4 * 3600)));
        Assert.IsFalse(ConfidenceCorrection.IsAvailable(new TimeGranularity("1d", 24 * 3600)));
        Assert.Throws<ArgumentException>(() => ConfidenceCorrection.Fit(data.PUp, few.Labels));
    }

    [TestMethod]
    public void OnlyOutcomesOfThePrecedingYearAreUsed()
    {
        // Arrange: three years of outcomes; the known ones of the last year are different from the others.
        const int now = 2 * 8760;
        var data = Predictions(3 * 8760, i => i is >= now - 8760 and < now ? 0.3 : 1.7);

        // Act
        var correction = ConfidenceCorrection.FitBefore(Start.AddHours(now), data);
        var split = ConfidenceCorrection.FitBefore(Start.AddHours(now).AddMinutes(30), data);

        // Assert
        Assert.AreEqual(8760, correction.SampleCount);
        Assert.AreEqual(ConfidenceCorrection.Fit(data.PUp.Skip(8760).Take(8760).ToArray(), data.Labels.Skip(8760).Take(8760).ToArray()), correction);
        Assert.AreEqual(0.3, correction.Slope, 0.1);
        Assert.AreEqual(8759, split.SampleCount, "The candle that is still forming must not be used");
    }

    [TestMethod]
    public void TheMostRecentOutcomesAreUsedIfThereAreTooMany()
    {
        // Arrange: candles of a minute.
        const int extra = 1_000;
        var hourly = Predictions(ConfidenceCorrection.MaxSampleCount + extra, _ => 0.5);
        var data = hourly with
        {
            Candles = hourly.Candles.Select((x, i) => new KLine { OpenTime = Start.AddMinutes(i), CloseTime = Start.AddMinutes(i + 1).AddMilliseconds(-1) }).ToArray(),
        };

        // Act
        var correction = ConfidenceCorrection.FitBefore(Start.AddMinutes(data.Count), data);

        // Assert
        Assert.AreEqual(ConfidenceCorrection.Fit(data.PUp.Skip(extra).ToArray(), data.Labels.Skip(extra).ToArray()), correction);
    }

    [TestMethod]
    public void TestPeriodIsCorrectedFromItsPastOnly()
    {
        // Arrange: an overconfident model.
        const int validationCount = 3_000;
        const int testCount = 5_000;
        const int changedFrom = 2_000;
        var validation = Predictions(validationCount, _ => 0.3);
        var test = Predictions(testCount, _ => 0.3, seed: 2, firstHour: validationCount);
        var changed = test with { Labels = test.Labels.Select((x, i) => i < changedFrom ? x : 1 - x).ToArray() };

        // Act
        var corrected = CorrectedEvaluation.Create(validation, test);
        var correctedChanged = CorrectedEvaluation.Create(validation, changed);

        // Assert: refitted each 720 hours starting from the first candle.
        Assert.HasCount((testCount + 719) / 720, corrected.Corrections);
        Assert.AreEqual(validationCount, corrected.Corrections[0].SampleCount);
        Assert.AreEqual(validationCount + 720, corrected.Corrections[1].SampleCount);
        Assert.AreEqual(corrected.Corrections[0].Apply(test.PUp[719]), corrected.PUp[719]);
        Assert.AreEqual(corrected.Corrections[1].Apply(test.PUp[720]), corrected.PUp[720]);

        // The outcomes of candles 2000 and later may affect only the fits after them (the next one is at 2160).
        CollectionAssert.AreEqual(corrected.PUp.Take(2160).ToArray(), correctedChanged.PUp.Take(2160).ToArray());
        Assert.AreNotEqual(corrected.PUp[2160], correctedChanged.PUp[2160]);

        // The direction and hence the accuracy stay, the probabilities improve.
        Assert.AreEqual(test.Report.Accuracy, corrected.Report.Accuracy);
        Assert.AreEqual(test.Report.Auc, corrected.Report.Auc, 0.01);
        Assert.IsLessThan(test.Report.LogLoss, corrected.Report.LogLoss);
        Assert.IsLessThan(test.Report.Brier, corrected.Report.Brier);
        Assert.AreEqual(testCount, corrected.Report.SampleCount);
    }

    [TestMethod]
    public void RawProbabilitiesStayUntilEnoughOutcomesAreKnown()
    {
        // Arrange: 1500 outcomes at the beginning of the test period, 2220 a month later.
        var validation = Predictions(1_500, _ => 0.3);
        var test = Predictions(1_000, _ => 0.3, seed: 2, firstHour: 1_500);

        // Act
        var corrected = CorrectedEvaluation.Create(validation, test);

        // Assert
        Assert.HasCount(1, corrected.Corrections);
        Assert.AreEqual(2_220, corrected.Corrections[0].SampleCount);
        CollectionAssert.AreEqual(test.PUp.Take(720).ToArray(), corrected.PUp.Take(720).ToArray());
        Assert.AreEqual(corrected.Corrections[0].Apply(test.PUp[720]), corrected.PUp[720]);
    }
}
