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

using System.ComponentModel;
using System.Globalization;
using BAnalyzerCore.Ollama;

namespace BAnalyzer.DataStructures;

/// <summary>
/// An order of a model that waits for the user to confirm it.
/// </summary>
/// <param name="proposal">The order.</param>
/// <param name="deadline">When it stops waiting (local time).</param>
public sealed class PendingOrder(OrderProposal proposal, DateTime deadline) : INotifyPropertyChanged
{
    /// <summary>
    /// What the user answers.
    /// </summary>
    private readonly TaskCompletionSource<bool> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// The model.
    /// </summary>
    public string Title { get; } = $"Simulated order of {proposal.Model}";

    /// <summary>
    /// The order in words.
    /// </summary>
    public string Text { get; } = proposal.Describe() + ".";

    /// <summary>
    /// Why the model wants it.
    /// </summary>
    public string Reason { get; } = $"Reason: {proposal.Reason?.Trim()}";

    /// <summary>
    /// What happens if the user does nothing.
    /// </summary>
    public string Deadline { get; } = "It is pretend money. Without an answer by " +
        $"{deadline.ToString("HH:mm", CultureInfo.InvariantCulture)} the order counts as declined.";

    /// <summary>
    /// Whether the user can answer.
    /// </summary>
    public bool IsEnabled { get; private set; }

    /// <summary>
    /// Lets the user answer after the given time.
    /// </summary>
    public async Task EnableAsync(TimeSpan delay)
    {
        await Task.Delay(delay);
        IsEnabled = true;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEnabled)));
    }

    /// <summary>
    /// Takes the answer of the user; only the first one counts, and none before <see cref="IsEnabled"/>.
    /// </summary>
    public void Answer(bool isConfirmed)
    {
        if (IsEnabled)
            _answer.TrySetResult(isConfirmed);
    }

    /// <summary>
    /// Waits for the answer of the user, until the token is canceled.
    /// </summary>
    public Task<bool> WaitAsync(CancellationToken ct) => _answer.Task.WaitAsync(ct);

    /// <inheritdoc/>
    public event PropertyChangedEventHandler PropertyChanged;
}
