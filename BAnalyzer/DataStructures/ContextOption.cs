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

namespace BAnalyzer.DataStructures;

/// <summary>
/// A size of the context window the user can choose from.
/// </summary>
/// <param name="Tokens">
/// The size, in tokens, or zero if it is left up to the Ollama service.
/// </param>
/// <param name="Name">The way the option is displayed.</param>
public sealed record ContextOption(int Tokens, string Name)
{
    /// <summary>
    /// The size to use until the user chooses one. It is large enough for a
    /// few hundred candles and small enough for a mid-size model to stay in
    /// the memory of a 24 GB graphics card as a whole.
    /// </summary>
    public const int DefaultTokens = 32768;

    /// <summary>
    /// The smallest size that is offered, unless the model can handle less.
    /// </summary>
    /// <remarks>
    /// The instructions and the declarations of the tools alone take about
    /// 1.3K tokens, so a smaller window leaves no room for the market data
    /// past the first question.
    /// </remarks>
    private const int SmallestTokens = 8192;

    /// <summary>
    /// The largest size that is offered if the service does not tell what the model can handle.
    /// </summary>
    private const int LargestTokensIfUnknown = 131072;

    /// <summary>
    /// The option that leaves the size up to the Ollama service.
    /// </summary>
    private static readonly ContextOption ServerDefault = new(0, "Server default");

    /// <summary>
    /// Returns the sizes to choose from for a model that can handle the given number of tokens: each is twice
    /// the one before it, and the last one is all the model can handle.
    /// </summary>
    /// <param name="modelTokens">What the model can handle; zero or less if that is not known.</param>
    public static IReadOnlyList<ContextOption> GetFor(long modelTokens)
    {
        var largest = modelTokens > 0 ? (int)Math.Min(modelTokens, int.MaxValue) : LargestTokensIfUnknown;
        var options = new List<ContextOption>();

        for (long tokens = SmallestTokens; tokens < largest; tokens *= 2)
            options.Add(Create((int)tokens));

        options.Add(Create(largest));
        options.Add(ServerDefault);

        return options;
    }

    /// <summary>
    /// Returns the one of the given options that stands for the given size or, if there is none, the largest
    /// one below it (the smallest one if there is none below either).
    /// </summary>
    public static ContextOption Find(IReadOnlyList<ContextOption> options, int tokens)
    {
        if (options.FirstOrDefault(x => x.Tokens == tokens) is { } exact)
            return exact;

        var sizes = options.Where(x => x.Tokens > 0).OrderBy(x => x.Tokens).ToArray();

        return sizes.LastOrDefault(x => x.Tokens < tokens) ?? sizes[0];
    }

    /// <summary>
    /// Returns the option of the given size.
    /// </summary>
    private static ContextOption Create(int tokens) => new(tokens, Format(tokens));

    /// <summary>
    /// Returns the name of the option, which is how the drop-down list displays it.
    /// </summary>
    public override string ToString() => Name;

    /// <summary>
    /// Formats the given number of tokens for display, for example "12.4K".
    /// </summary>
    public static string Format(int tokens) => tokens < 1000
        ? tokens.ToString(CultureInfo.InvariantCulture)
        : (tokens / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + "K";
}
