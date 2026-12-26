//Copyright (c) 2025 Denys Dragunov, dragunovdenis@gmail.com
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

using System.Collections.Immutable;
using BAnalyzerCore;

namespace BAnalyzerCoreTest;

[TestClass]
public class RnnTest
{
    const int Depth = 15;
    private static readonly ImmutableArray<int> _itemSizes = [..new int[] { 4, 5, 7, 11 }];

    private static Rnn ConstructStandardRnn() => new Rnn(Depth, _itemSizes.ToArray());

    [TestMethod]
    public void ConstructionTest()
    {
        // Act
        var rnn = ConstructStandardRnn();

        // Assert
        Assert.AreEqual(expected: Depth, actual: rnn.Depth, "Unexpected depth of the instantiated RNN");
        Assert.AreEqual(expected: _itemSizes.Length - 1, actual: rnn.LayerCount,
            "Unexpected number of layers in the instantiated RNN");
        Assert.AreEqual(expected: _itemSizes.First(), actual: rnn.InputItemSize,
            "Unexpected size of the input item of the instantiated RNN");
        Assert.AreEqual(expected: _itemSizes.Last(), actual: rnn.OutputItemSize,
            "Unexpected size of the output item of the instantiated RNN");
    }

    /// <summary>
    /// Seed of the random data and of the trained nets; makes the outcome of the training tests reproducible.
    /// </summary>
    private const int Seed = 1;

    private static Random _rnd;

    /// <summary>
    /// Every test gets the same random data in each run, regardless of the order of the tests.
    /// </summary>
    [TestInitialize]
    public void Initialize() => _rnd = new Random(Seed);

    /// <summary>
    /// Returns a randomly generated collection that can serve as an input or output of the "standard" RNN.
    /// </summary>
    private static double[] GenerateRandomCollection(int itemSize) => Enumerable.Range(0, Depth)
        .SelectMany(_ => Enumerable.Range(0, itemSize).Select(_ => _rnd.NextDouble())).ToArray();

    /// <summary>
    /// Generates <param name="collectionCount"/> random collections.
    /// </summary>
    private static double[] GenerateRandomMultiCollection(int itemSize, int collectionCount) =>
        Enumerable.Range(0, collectionCount).SelectMany(_ => GenerateRandomCollection(itemSize)).ToArray();

    [TestMethod]
    public void EvaluationTest()
    {
        // Arrange
        var input = GenerateRandomCollection(_itemSizes.First());

        // Act
        var result = ConstructStandardRnn().Evaluate(input);

        // Assert
        Assert.IsNotNull(result, "Failed to evaluate RNN");
        Assert.AreEqual(result.Length, Depth * _itemSizes.Last(), "Unexpected size of evaluation result");
        Assert.IsFalse(result.All(x => x.Equals(0)), "Suspicious evaluation result");
    }

    /// <summary>
    /// Sigmoid function.
    /// </summary>
    private static double Sigmoid(double x) => 1 / (1 + Math.Exp(-x));

    /// <summary>
    /// Evaluates average and maximal absolute deviations between <param name="expectedOutput"/>
    /// and the result of <param name="net"/> evaluated on the given <param name="input"/>
    /// </summary>
    private static (double Average, double Max) CalcAverageAndMaxAbsDeviation(Rnn net, double[] input, double[] expectedOutput)
    {
        var singleItemSize = net.InputItemSize * net.Depth;
        var idx = 0;

        var outputsSplit = new List<double[]>();

        while (idx < input.Length)
        {
            var singleItem = input.Skip(idx).Take(singleItemSize).ToArray();

            var singleOutputItem = net.Evaluate(singleItem);

            Assert.IsNotNull(singleOutputItem, "Failed to evaluate net.");

            outputsSplit.Add(net.Evaluate(singleItem));
            idx += singleItemSize;
        }

        Assert.AreEqual(idx, input.Length, "Unexpected number of items in the input collection");

        var actualOutput = outputsSplit.SelectMany(x => x).ToArray();

        Assert.AreEqual(actualOutput.Length, expectedOutput.Length,
            "The collections 1must have the same length");

        var absDiffs = actualOutput.Zip(expectedOutput, (x, y) => Math.Abs(x - y)).ToArray();

        return (absDiffs.Average(), absDiffs.Max());
    }

    [TestMethod]
    public void IdentityTrainingTest()
    {
        // Arrange
        var itemSize = 5;
        using var net = new Rnn(Depth, [itemSize, itemSize], new RnnOptions([RnnActivation.Sigmoid], Seed: Seed));
        var trainingIterations = 15000;
        var batchItemCount = 10;

        var inputControl = GenerateRandomMultiCollection(itemSize, batchItemCount);
        var outputControl = inputControl.Select(Sigmoid).ToArray();

        var (initialDeviationAverage, _) = CalcAverageAndMaxAbsDeviation(net, inputControl, outputControl);
        Console.WriteLine($"Initial deviation average: {initialDeviationAverage}");
        Assert.IsTrue(initialDeviationAverage > 0.15, "Too low initial deviation from reference.");

        for (var iterId = 0; iterId < trainingIterations; iterId++)
        {
            var input = GenerateRandomMultiCollection(itemSize, batchItemCount);
            var reference = input.Select(Sigmoid).ToArray();

            Assert.IsTrue(net.Train(input, reference, learningRate: 0.1),
                "Training iteration has failed.");
        }

        var (_, finalDeviationMax) = CalcAverageAndMaxAbsDeviation(net, inputControl, outputControl);

        Console.WriteLine($"Final deviation max: {finalDeviationMax}");
        Assert.IsTrue(finalDeviationMax < (Rnn.IsNativeSinglePrecision ? 1e-7 : 2e-10),
            "Too high final deviation from reference.");
    }

    private static readonly RnnOptions _standardOptions =
        new([RnnActivation.Tanh, RnnActivation.Relu, RnnActivation.Sigmoid], Seed: 42);

    private static Rnn ConstructStandardRnnEx(RnnOptions options = null) =>
        new(Depth, _itemSizes.ToArray(), options ?? _standardOptions);

    [TestMethod]
    public void ConstructionWithOptionsTest()
    {
        // Act
        using var rnn = ConstructStandardRnnEx();

        // Assert
        Assert.AreEqual(expected: Depth, actual: rnn.Depth);
        Assert.AreEqual(expected: _itemSizes.Length - 1, actual: rnn.LayerCount);
        Assert.AreEqual(expected: _itemSizes.First(), actual: rnn.InputItemSize);
        Assert.AreEqual(expected: _itemSizes.Last(), actual: rnn.OutputItemSize);
    }

    [TestMethod]
    public void ConstructionWithInconsistentActivationsThrowsTest()
    {
        Assert.ThrowsExactly<ArgumentException>(() =>
            ConstructStandardRnnEx(new RnnOptions([RnnActivation.Tanh, RnnActivation.Sigmoid])));
    }

    [TestMethod]
    public void NativeConstructionErrorIsReportedTest()
    {
        // Act
        var exception = Assert.ThrowsExactly<InvalidOperationException>(() =>
            new Rnn(0, [3, 1], new RnnOptions([RnnActivation.Sigmoid])));

        // Assert
        Assert.Contains("time depth", exception.Message, "Native error message is expected to be propagated.");
    }

    [TestMethod]
    public void SeededConstructionIsReproducibleTest()
    {
        // Act
        using var rnn0 = ConstructStandardRnnEx();
        using var rnn1 = ConstructStandardRnnEx();
        using var rnn2 = ConstructStandardRnnEx(_standardOptions with { Seed = 43 });
        using var rnn3 = ConstructStandardRnnEx(_standardOptions with { Seed = null });

        // Assert
        CollectionAssert.AreEqual(rnn0.Serialize(), rnn1.Serialize(), "Nets with the same seed must coincide.");
        CollectionAssert.AreNotEqual(rnn0.Serialize(), rnn2.Serialize(), "Nets with different seeds must differ.");
        CollectionAssert.AreNotEqual(rnn0.Serialize(), rnn3.Serialize(), "Non-seeded net must differ.");
    }

    [TestMethod]
    public void SerializationRoundTripTest()
    {
        // Arrange
        using var rnn = ConstructStandardRnnEx();
        var input = GenerateRandomCollection(_itemSizes.First());

        // Act
        using var restored = Rnn.Deserialize(rnn.Serialize());

        // Assert
        Assert.AreEqual(rnn.Depth, restored.Depth);
        Assert.AreEqual(rnn.LayerCount, restored.LayerCount);
        CollectionAssert.AreEqual(rnn.Evaluate(input), restored.Evaluate(input), "Unexpected evaluation result.");
        CollectionAssert.AreEqual(rnn.Serialize(), restored.Serialize(), "Unexpected serialization result.");
    }

    [TestMethod]
    public void DeserializationOfInvalidDataThrowsTest()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() => Rnn.Deserialize([1, 2, 3, 4, 5]));
    }

    [TestMethod]
    public void BatchEvaluationTest()
    {
        // Arrange
        const int sampleCount = 7;
        using var rnn = ConstructStandardRnnEx();
        var input = GenerateRandomMultiCollection(_itemSizes.First(), sampleCount);
        var output = new double[sampleCount * rnn.PlainOutputSize];

        // Act
        rnn.EvaluateBatch(input, sampleCount, output);

        // Assert
        var expected = input.Chunk(rnn.PlainInputSize).SelectMany(rnn.Evaluate).ToArray();
        CollectionAssert.AreEqual(expected, output, "Batch evaluation must coincide with per-sample evaluation.");
    }

    [TestMethod]
    public void CloneIsIndependentTest()
    {
        // Arrange
        using var rnn = ConstructStandardRnnEx();
        var original = rnn.Serialize();
        var input = GenerateRandomCollection(_itemSizes.First());
        var reference = GenerateRandomCollection(_itemSizes.Last());

        // Act
        using var clone = rnn.Clone();
        clone.Train(input, reference, learningRate: 0.1, regFactor: 0.0, RnnCost.CrossEntropy);

        // Assert
        CollectionAssert.AreEqual(original, rnn.Serialize(), "Original net must not be affected.");
        CollectionAssert.AreNotEqual(original, clone.Serialize(), "Clone is expected to be trained.");
    }

    [TestMethod]
    public void TrainingWithOptionsReducesErrorTest()
    {
        // Arrange
        const int itemSize = 5;
        using var net = new Rnn(Depth, [itemSize, 8, itemSize],
            new RnnOptions([RnnActivation.Tanh, RnnActivation.Sigmoid], Seed: 1));
        var inputControl = GenerateRandomMultiCollection(itemSize, 10);
        var outputControl = inputControl.Select(Sigmoid).ToArray();
        var (initialDeviation, _) = CalcAverageAndMaxAbsDeviation(net, inputControl, outputControl);

        // Act
        for (var iterId = 0; iterId < 2000; iterId++)
        {
            var input = GenerateRandomMultiCollection(itemSize, 10);
            net.Train(input, input.Select(Sigmoid).ToArray(), learningRate: 0.5, regFactor: 0.0, RnnCost.SquaredError);
        }

        // Assert
        var (finalDeviation, _) = CalcAverageAndMaxAbsDeviation(net, inputControl, outputControl);
        Console.WriteLine($"Initial deviation: {initialDeviation}, final deviation: {finalDeviation}");
        Assert.IsLessThan(initialDeviation / 4, finalDeviation, "Training is expected to reduce the deviation.");
    }

    [TestMethod]
    public void TrainingWithInvalidDataThrowsTest()
    {
        // Arrange
        using var rnn = ConstructStandardRnnEx();

        // Act/Assert
        var exception = Assert.ThrowsExactly<InvalidOperationException>(() =>
            rnn.Train(new double[3], new double[2], 0.1, 0.0, RnnCost.CrossEntropy));
        Assert.IsFalse(string.IsNullOrEmpty(exception.Message));
    }
}