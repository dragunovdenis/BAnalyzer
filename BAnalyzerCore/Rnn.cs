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

using System.Runtime.InteropServices;

namespace BAnalyzerCore;

/// <summary>
/// Activation functions supported by the layers of <see cref="Rnn"/>
/// (values coincide with the native "ActivationFunctionId").
/// </summary>
public enum RnnActivation
{
    Sigmoid = 1,
    Tanh = 2,
    Relu = 3,
    Linear = 5,
}

/// <summary>
/// Cost functions supported by <see cref="Rnn"/> training
/// (values coincide with the native "CostFunctionId").
/// </summary>
public enum RnnCost
{
    SquaredError = 1,
    CrossEntropy = 2,
}

/// <summary>
/// Construction options of <see cref="Rnn"/>.
/// </summary>
/// <param name="Activations">Activation functions, one per actual layer.</param>
/// <param name="GradientClip">Gradient clipping threshold (non-positive value disables clipping).</param>
/// <param name="RecurrentWeightScale">Scaling factor applied to the initial recurrent weights.</param>
/// <param name="Seed">Seed of the random generator used to initialize the weights; "null" means random seed.</param>
public sealed record RnnOptions(IReadOnlyList<RnnActivation> Activations,
    double GradientClip = 5.0, double RecurrentWeightScale = 1.0, int? Seed = null);

/// <summary>
/// Wrapper of an instance of a native recurrent neural net.
/// An instance is not thread-safe with respect to training: evaluation methods can be called
/// concurrently with each other, but not concurrently with training methods.
/// </summary>
public class Rnn : IDisposable
{
    private IntPtr _rnnPtr;

    private const string ConstructionError = "Failed to instantiate an RNN";

    /// <summary>
    /// Constructor; takes ownership of the given native instance.
    /// Throws an exception with the given <paramref name="errorMessage"/> if <paramref name="rnnPtr"/> is null.
    /// </summary>
    private Rnn(IntPtr rnnPtr, string errorMessage)
    {
        if (rnnPtr == IntPtr.Zero)
            throw new InvalidOperationException($"{errorMessage}: {LastError}");

        _rnnPtr = rnnPtr;
    }

    /// <summary>
    /// Constructor.
    /// </summary>
    public Rnn(int timeDepth, int[] layerItemSizes) :
        this(NativeDllWrapper.RnnConstruct(timeDepth, layerItemSizes.Length, layerItemSizes), ConstructionError) {}

    /// <summary>
    /// Constructor.
    /// </summary>
    public Rnn(int timeDepth, int[] layerItemSizes, RnnOptions options) :
        this(ConstructNative(timeDepth, layerItemSizes, options), ConstructionError) {}

    /// <summary>
    /// Calls native construction method with the given parameters.
    /// </summary>
    private static IntPtr ConstructNative(int timeDepth, int[] layerItemSizes, RnnOptions options)
    {
        ArgumentNullException.ThrowIfNull(layerItemSizes);
        ArgumentNullException.ThrowIfNull(options);

        if (options.Activations.Count != layerItemSizes.Length - 1)
            throw new ArgumentException("Number of activation functions must be equal to the number of layers.",
                nameof(options));

        return NativeDllWrapper.RnnConstructEx(timeDepth, layerItemSizes.Length, layerItemSizes,
            options.Activations.Select(x => (int)x).ToArray(), options.GradientClip, options.RecurrentWeightScale,
            unchecked((uint)(options.Seed ?? 0)), options.Seed.HasValue);
    }

    /// <summary>
    /// Finalizer.
    /// </summary>
    ~Rnn() => Dispose(disposing: false);

    /// <summary>
    /// Returns size of an input item of the RNN.
    /// </summary>
    public int InputItemSize => NativeDllWrapper.RnnGetInputItemSize(_rnnPtr);

    /// <summary>
    /// Returns size of an output item of the RNN.
    /// </summary>
    public int OutputItemSize => NativeDllWrapper.RnnGetOutputItemSize(_rnnPtr);

    /// <summary>
    /// Returns number of (actual) layer in the RNN.
    /// </summary>
    public int LayerCount => NativeDllWrapper.RnnGetLayerCount(_rnnPtr);

    /// <summary>
    /// Returns recurrence depth of the RNN.
    /// </summary>
    public int Depth => NativeDllWrapper.RnnGetDepth(_rnnPtr);

    /// <summary>
    /// Number of elements in a single (plain) input sample of the RNN.
    /// </summary>
    public int PlainInputSize => InputItemSize * Depth;

    /// <summary>
    /// Number of elements in a single (plain) output sample of the RNN.
    /// </summary>
    public int PlainOutputSize => OutputItemSize * Depth;

    /// <summary>
    /// Returns result of evaluation of the RNN at the given <param name="input"/>.
    /// </summary>
    public double[] Evaluate(double[] input)
    {
        double[] result = null;

        if (!NativeDllWrapper.RnnEvaluate(_rnnPtr, input.Length, input,
                (_, r) => { result = r; }))
            return null;

        return result;
    }

    /// <summary>
    /// Evaluates the RNN at each of the <paramref name="sampleCount"/> samples stored
    /// one after another in <paramref name="input"/> and writes the corresponding
    /// outputs one after another to <paramref name="output"/>.
    /// </summary>
    public void EvaluateBatch(ReadOnlySpan<double> input, int sampleCount, Span<double> output)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sampleCount);

        if (input.Length != sampleCount * PlainInputSize)
            throw new ArgumentException("Unexpected size of the input.", nameof(input));

        if (output.Length < sampleCount * PlainOutputSize)
            throw new ArgumentException("Output buffer is too small.", nameof(output));

        if (sampleCount == 0)
            return;

        if (!NativeDllWrapper.RnnEvaluateBatch(_rnnPtr, sampleCount, input.Length,
                ref MemoryMarshal.GetReference(input), output.Length, ref MemoryMarshal.GetReference(output)))
            throw new InvalidOperationException($"Failed to evaluate the RNN: {LastError}");
    }

    /// <summary>
    /// Runs a single batch-training iteration on the given data.
    /// </summary>
    public bool Train(double[] input, double[] reference, double learningRate)
    {
        return NativeDllWrapper.RnnBatchTrain(_rnnPtr, input.Length,
            input, reference.Length, reference, learningRate);
    }

    /// <summary>
    /// Runs a single batch-training iteration on the given data using the given
    /// L2 regularization factor and cost function. Throws an exception if fails.
    /// </summary>
    public void Train(ReadOnlySpan<double> input, ReadOnlySpan<double> reference,
        double learningRate, double regFactor, RnnCost cost)
    {
        if (input.IsEmpty || reference.IsEmpty)
            throw new ArgumentException("Training data must not be empty.");

        if (!NativeDllWrapper.RnnBatchTrainEx(_rnnPtr, input.Length, ref MemoryMarshal.GetReference(input),
                reference.Length, ref MemoryMarshal.GetReference(reference), learningRate, regFactor, (int)cost))
            throw new InvalidOperationException($"Failed to train the RNN: {LastError}");
    }

    /// <summary>
    /// Returns the RNN serialized into a byte array.
    /// </summary>
    public byte[] Serialize()
    {
        byte[] result = null;

        if (!NativeDllWrapper.RnnSerialize(_rnnPtr, (_, data) => { result = data; }) || result == null)
            throw new InvalidOperationException($"Failed to serialize the RNN: {LastError}");

        return result;
    }

    /// <summary>
    /// Returns an instance of RNN deserialized from the given <paramref name="data"/>.
    /// </summary>
    public static Rnn Deserialize(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new Rnn(NativeDllWrapper.RnnDeserialize(data.Length, data), "Failed to deserialize an RNN");
    }

    /// <summary>
    /// Returns a deep copy of the current instance.
    /// </summary>
    public Rnn Clone() => Deserialize(Serialize());

    /// <summary>
    /// Returns "true" if the native DLL is compiled against "single" precision arithmetics.
    /// </summary>
    public static bool IsNativeSinglePrecision => NativeDllWrapper.IsSinglePrecision();

    /// <summary>
    /// Message of the last error that occurred in the native code in the current thread.
    /// </summary>
    public static string LastError
    {
        get
        {
            var result = string.Empty;
            NativeDllWrapper.RnnGetLastError(s => result = s ?? string.Empty);
            return result;
        }
    }

    /// <summary>
    /// Releases the native resources.
    /// </summary>
    protected virtual void Dispose(bool disposing)
    {
        if (_rnnPtr == IntPtr.Zero) return;

        var success = NativeDllWrapper.RnnFree(_rnnPtr);
        _rnnPtr = IntPtr.Zero;

        if (!success && disposing)
            throw new InvalidOperationException($"Failed to dispose an RNN: {LastError}");
    }

    /// <summary>
    /// Disposes the current instance.
    /// </summary>
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }
}