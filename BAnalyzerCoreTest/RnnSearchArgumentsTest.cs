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

using BAnalyzerCore.Prediction;
using BAnalyzerCore.Prediction.Search;
using RnnSearch;

namespace BAnalyzerCoreTest;

[TestClass]
public class RnnSearchArgumentsTest
{
    private const FeatureSet Baseline = FeatureSet.Core | FeatureSet.Auxiliary;

    private static Arguments Parse(string commandLine) => new(commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static string GetError(Action action) => Arguments.GetMessage(Assert.Throws<ArgumentException>(action));

    [TestMethod]
    public void MissingArgumentsHaveTheDefaultsOfTheApp()
    {
        // Act
        var arguments = Parse("");
        var baseline = arguments.GetBaseline(Baseline);
        var space = arguments.GetSpace(Baseline);

        // Assert
        Assert.AreEqual(new Candidate(PredictionConstants.DefaultDepth, Baseline, new TrainingOptions()).ToString(), baseline.ToString());
        Assert.AreEqual(new SearchSpace().Depth, space.Depth);
        Assert.AreEqual(new SearchSpace().LayerSize, space.LayerSize);
        Assert.AreEqual(new SearchSpace().LearningRate, space.LearningRate);
        Assert.AreEqual(new SearchSpace().L2, space.L2);
        Assert.IsNull(space.FeatureSets);
        Assert.AreEqual(new SearchOptions(), arguments.GetOptions());
        Assert.AreEqual(3600, arguments.GetGranularitySeconds());
    }

    [TestMethod]
    public void ArgumentsAreParsed()
    {
        // Act
        var arguments = Parse("--Depth 4-96 --units 3 --rate 1e-3-0.5 --l2 1e-5-1e-2 --batch 32,256 --layers 2 --features taker,calendar " +
                              "--base-layers 24,12 --base-rate 0.05 --raw --folds 4 --granularity 15m");
        var space = arguments.GetSpace(Baseline);

        // Assert
        Assert.AreEqual(new IntRange(4, 96), space.Depth);
        Assert.AreEqual(new IntRange(3, 3), space.LayerSize);
        Assert.AreEqual(new RealRange(0.001, 0.5), space.LearningRate);
        Assert.AreEqual(new RealRange(0.00001, 0.01), space.L2);
        CollectionAssert.AreEqual(new[] { 32, 256 }, space.BatchSizes);
        Assert.AreEqual(2, space.MaxLayers);
        Assert.HasCount(4, space.FeatureSets.Distinct());
        Assert.IsTrue(space.FeatureSets.All(x => x.HasFlag(Baseline)));
        CollectionAssert.AreEqual(new[] { 24, 12 }, arguments.GetBaseline(Baseline).Training.HiddenLayers);
        Assert.AreEqual(0.05, arguments.GetBaseline(Baseline).Training.LearningRate);
        Assert.IsFalse(arguments.GetOptions().ScoreCorrected);
        Assert.AreEqual(4, arguments.GetOptions().FoldCount);
        Assert.AreEqual(900, arguments.GetGranularitySeconds());
        arguments.CheckAllUsed();
    }

    [TestMethod]
    public void KeepAndTryWithoutAuxAreSupported()
    {
        // Act
        var space = Parse("--depth keep --batch keep --l2 0 --try-without-aux").GetSpace(Baseline);

        // Assert
        Assert.IsNull(space.Depth);
        Assert.IsNull(space.BatchSizes);
        Assert.AreEqual(new RealRange(0, 0), space.L2);
        CollectionAssert.AreEquivalent(new[] { Baseline, FeatureSet.Core }, space.FeatureSets);
        space.Validate();
    }

    [TestMethod]
    [DataRow("--rate 0,01-0,5")]
    [DataRow("--depth 1-2-3")]
    [DataRow("--depth a")]
    [DataRow("--depth")]
    [DataRow("--batch 32,x")]
    [DataRow("--features volume")]
    public void InvalidSpaceIsReported(string commandLine) =>
        Assert.StartsWith(commandLine.Split(' ')[0], GetError(() => Parse(commandLine).GetSpace(Baseline)));

    [TestMethod]
    public void OtherInvalidArgumentsAreReported()
    {
        Assert.Contains("0.05", GetError(() => Parse("--base-rate 0,05").GetBaseline(Baseline)));
        Assert.Contains("SOLUSDT", GetError(() => Parse("SOLUSDT")));
        Assert.Contains("--candidats", GetError(() => Parse("--candidats 5").CheckAllUsed()));
        Assert.StartsWith("--granularity", GetError(() => Parse("--granularity 1x").GetGranularitySeconds()));
        Assert.StartsWith("--granularity", GetError(() => Parse("--granularity h").GetGranularitySeconds()));
        Assert.DoesNotContain("Parameter", GetError(() => Parse("--candidates 1").GetOptions().Validate()));
    }

    [TestMethod]
    public void ResumeCommandKeepsWhatIsNotStoredInTheSearch()
    {
        // Arrange
        var folder = Path.Combine(Path.GetTempPath(), "my data");
        var file = Path.Combine(folder, "x.rnnsearch");

        // Act / Assert
        Assert.AreEqual($"RnnSearch --resume \"{file}\" --data \"{folder}\" --threads 3 --no-model",
            Parse("--symbol SOLUSDT --no-model --threads 3").GetResumeCommand(file, folder + Path.DirectorySeparatorChar));
        Assert.AreEqual($"RnnSearch --resume \"{file}\" --data \"{folder}\"", Parse("--symbol SOLUSDT").GetResumeCommand(file, folder));
    }
}
