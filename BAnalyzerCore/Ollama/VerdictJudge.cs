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

using BAnalyzerCore.Clients;

namespace BAnalyzerCore.Ollama;

/// <summary>
/// Scores the recorded outlooks without being asked: it is called again and again, and sees to it that they are
/// scored soon after their horizon has passed. To be used from one thread.
/// </summary>
/// <param name="getJournal">Returns the journal; called when the outlooks are looked through.</param>
/// <param name="client">The exchange the prices are fetched from.</param>
/// <param name="time">The clock.</param>
public sealed class VerdictJudge(Func<VerdictJournal> getJournal, IClientCached client, TimeProvider time)
{
    /// <summary>
    /// How long it takes until the next attempt if something could not be fetched.
    /// </summary>
    public static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(15);

    private DateTime _notBeforeUtc = DateTime.MinValue;

    /// <summary>
    /// "True" while outlooks are being scored.
    /// </summary>
    public bool IsRunning { get; private set; }

    /// <summary>
    /// Scores the outlooks whose horizon has passed, and saves what could not be saved before. Does nothing if
    /// there is neither, if it is at it already, or if the last attempt has failed a short time ago. Never throws,
    /// not even if it is cancelled.
    /// </summary>
    /// <param name="cancellationToken">Cancels the scoring; what was scored by then is kept.</param>
    public async Task JudgeAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;

        if (IsRunning || now < _notBeforeUtc)
            return;

        var journal = getJournal();

        if (!journal.HasUnsavedChanges && !journal.Records.Any(x => x.IsDue(now)))
            return;

        IsRunning = true;

        try
        {
            var isFailure = await Task.Run(async () =>
            {
                // As long as the journal can't be saved, there is no use in fetching prices for it.
                if (journal.HasUnsavedChanges)
                    journal.Save();

                return (await VerdictScorer.ScoreAsync(journal, client, now, null, cancellationToken)
                    .ConfigureAwait(false)).Problem != null;
            }, cancellationToken).ConfigureAwait(true);

            if (isFailure)
                _notBeforeUtc = time.GetUtcNow().UtcDateTime + RetryDelay;
        }
        catch (OperationCanceledException)
        {
            // The application is being closed.
        }
        catch (Exception)
        {
            _notBeforeUtc = time.GetUtcNow().UtcDateTime + RetryDelay;
        }
        finally
        {
            IsRunning = false;
        }
    }
}
