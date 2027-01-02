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
using BAnalyzerCore.Ollama;

namespace BAnalyzer.DataStructures;

/// <summary>
/// How close a conversation is to the limit of the context window.
/// </summary>
public enum ContextFillLevel
{
    /// <summary>
    /// There is enough room, or the size of the window is not known.
    /// </summary>
    Normal,

    /// <summary>
    /// The room is getting short.
    /// </summary>
    High,

    /// <summary>
    /// There is hardly any room left.
    /// </summary>
    Full,
}

/// <summary>
/// How much of the context window a conversation occupies, and what the user can do if it gets tight.
/// </summary>
/// <param name="UsedTokens">The size of the conversation, in tokens; zero if there is none yet.</param>
/// <param name="Window">The size of the context window, in tokens, or "null" if it is not known.</param>
/// <param name="CanGrow">"True" if a larger context can be chosen for the model (or that can't be ruled out).</param>
/// <param name="DataLimit">Whether some of the data the model has asked for did not fit, and why.</param>
public sealed record ContextFill(int UsedTokens, int? Window, bool CanGrow, DataLimit DataLimit = DataLimit.None)
{
    /// <summary>
    /// The percentage from which on the room is getting short.
    /// </summary>
    public const int HighPercent = 75;

    /// <summary>
    /// The percentage from which on there is hardly any room left.
    /// </summary>
    public const int FullPercent = 90;

    /// <summary>
    /// Returns how much of a window of the given size is occupied if the given sizes can be chosen for the model.
    /// </summary>
    public static ContextFill Create(int usedTokens, int? window, IReadOnlyList<ContextOption> options,
        DataLimit dataLimit = DataLimit.None) =>
        new(usedTokens, window, window is not { } size || options.Any(x => x.Tokens > size), dataLimit);

    /// <summary>
    /// The occupied part of the window, in percent; more than 100 if the conversation does not fit into it, which
    /// happens if a smaller one is chosen; "null" if the size of the window is not known.
    /// </summary>
    public int? Percent => Window is > 0 ? (int)Math.Min((long)UsedTokens * 100 / Window.Value, int.MaxValue) : null;

    /// <summary>
    /// The length of the bar, from 0 to 100.
    /// </summary>
    public int BarPercent => Math.Min(Percent ?? 0, 100);

    /// <summary>
    /// How close the conversation is to the limit. Because a part of the window is kept free for the answer, the
    /// room for the data can run short before <see cref="HighPercent"/> is reached.
    /// </summary>
    public ContextFillLevel Level => Percent switch
    {
        >= FullPercent => ContextFillLevel.Full,
        >= HighPercent => ContextFillLevel.High,
        _ when DataLimit == DataLimit.Conversation => ContextFillLevel.High,
        _ => ContextFillLevel.Normal,
    };

    /// <summary>
    /// The figures in words, for example "38 % · 12.4K of 32K tokens".
    /// </summary>
    public string Text
    {
        get
        {
            if (UsedTokens <= 0)
                return "empty";

            var used = ContextOption.Format(UsedTokens);

            return Percent is { } percent
                ? $"{percent.ToString(CultureInfo.InvariantCulture)} % · {used} of " +
                  $"{ContextOption.Format(Window.Value)} tokens"
                : $"{used} tokens";
        }
    }

    /// <summary>
    /// "True" if some of the data did not fit and a larger context can't be chosen: then a single question can ask
    /// for more than there is room for, also in a new conversation.
    /// </summary>
    private bool IsDataLimitedForGood => DataLimit != DataLimit.None && !CanGrow;

    /// <summary>
    /// What makes room, in a sentence.
    /// </summary>
    public string Remedy => CanGrow
        ? "Choose a larger context or press \"Clear context\"."
        : "This model can't have a larger context: press \"Clear context\", or choose a model that can.";

    /// <summary>
    /// What the user should know and can do, or "null" if there is nothing to be said.
    /// </summary>
    public string Advice
    {
        get
        {
            const string limited = "Some of the data the model asked for did not fit into the context. ";

            if (Level == ContextFillLevel.Normal)
                return DataLimit == DataLimit.None ? null
                    : limited + (CanGrow ? "Choose a larger one to let the model see more."
                        : "This model can't have a larger one: ask for a shorter period or longer candles, or " +
                          "choose a model that can.");

            return (DataLimit != DataLimit.None ? limited : string.Empty) + (Percent > 100
                ? "The conversation is larger than the context. "
                : Level == ContextFillLevel.Full ? "The context is almost full. "
                : "The context is getting full. ") + Remedy +
                (IsDataLimitedForGood ? " It also helps to ask for a shorter period or longer candles." : string.Empty);
        }
    }
}
