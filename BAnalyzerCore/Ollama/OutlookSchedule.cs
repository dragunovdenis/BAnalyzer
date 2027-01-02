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

namespace BAnalyzerCore.Ollama;

/// <summary>
/// Decides when the daily run of outlooks starts. It changes <see cref="OutlookRunSettings.LastDailyRun"/>
/// and nothing else.
/// </summary>
/// <param name="settings">The choices of the user.</param>
/// <param name="time">The clock.</param>
public sealed class OutlookSchedule(OutlookRunSettings settings, TimeProvider time)
{
    /// <summary>
    /// How long the daily run waits after the end of a run that could not be finished.
    /// </summary>
    public static readonly TimeSpan RetryPeriod = TimeSpan.FromMinutes(15);

    /// <summary>
    /// The moment before which the daily run does not start.
    /// </summary>
    private DateTimeOffset _notBefore = DateTimeOffset.MinValue;

    /// <summary>
    /// The current moment (local time). It has no kind: a day that is stored with a time zone could be another
    /// day after a journey.
    /// </summary>
    private DateTime Now => DateTime.SpecifyKind(time.GetLocalNow().DateTime, DateTimeKind.Unspecified);

    /// <summary>
    /// The day (local time) a run that starts now belongs to.
    /// </summary>
    public DateTime Today => Now.Date;

    /// <summary>
    /// "True" if the daily run is to start: it is switched on, its hour has come, it is not done with today,
    /// and no run that could not be finished has just ended.
    /// </summary>
    public bool IsDue => settings.IsDaily && settings.Models is { Count: > 0 } && HasHourCome(Today) &&
                         settings.LastDailyRun?.Date != Today && time.GetUtcNow() >= _notBefore;

    /// <summary>
    /// Takes note of the end of a run, whoever has started it.
    /// </summary>
    /// <param name="day">The day the run belongs to, which is that of its start.</param>
    /// <param name="isFinished">"True" if every question was asked; "false" if the rest is to be asked
    /// later.</param>
    public void OnEnded(DateTime day, bool isFinished)
    {
        if (!isFinished)
            _notBefore = time.GetUtcNow() + RetryPeriod;
        // A run the user has started before the hour of the daily run does not stand in for it: the choices
        // can change until then. What is answered is not asked again anyway.
        else if (HasHourCome(day))
            SetDone(day);
    }

    /// <summary>
    /// Takes note that the user has stopped a run: the daily run does not take it up again on its day, nor on
    /// the present day if that one's run would start at once.
    /// </summary>
    /// <param name="day">The day the run belongs to.</param>
    public void OnStopped(DateTime day) => SetDone(HasHourCome(Today) ? Today : day);

    /// <summary>
    /// Returns "true" if the hour of the daily run has come on the given day.
    /// </summary>
    private bool HasHourCome(DateTime day) => Now >= day.Date.AddHours(Math.Clamp(settings.DailyHour, 0, 23));

    /// <summary>
    /// Makes the given day the last one the daily run is done with, unless a later one is.
    /// </summary>
    private void SetDone(DateTime day)
    {
        if (!(settings.LastDailyRun?.Date > day.Date))
            settings.LastDailyRun = day.Date;
    }
}

/// <summary>
/// Lets the regular run make way for the user: while the user waits for an answer the run asks nothing, and
/// the question it is asking when the user begins to wait is given up and asked again later. If the two were
/// left to the Ollama service, one would wait for the other, and the one that waits too long fails.
/// </summary>
/// <remarks>
/// All the members can be called from any thread.
/// </remarks>
public sealed class OutlookRunGate
{
    private readonly object _lock = new();

    /// <summary>
    /// Ends when the gate is opened; completed while it is open.
    /// </summary>
    private TaskCompletionSource _opened = CreateOpened();

    /// <summary>
    /// Is cancelled when the gate is closed.
    /// </summary>
    private CancellationTokenSource _interruption = new();

    /// <summary>
    /// "True" while the user waits for an answer.
    /// </summary>
    public bool IsClosed
    {
        get
        {
            lock (_lock)
                return !_opened.Task.IsCompleted;
        }
        set
        {
            CancellationTokenSource interruption;

            lock (_lock)
            {
                if (value == !_opened.Task.IsCompleted)
                    return;

                if (!value)
                {
                    _interruption = new CancellationTokenSource();
                    _opened.SetResult();
                    return;
                }

                _opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                interruption = _interruption;
            }

            // Outside the lock, because whoever waits for the token can go on right here.
            interruption.Cancel();
        }
    }

    /// <summary>
    /// Waits until the gate is open and returns a token that is cancelled as soon as it is closed again.
    /// </summary>
    /// <param name="cancellationToken">Ends the waiting.</param>
    public async Task<CancellationToken> EnterAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task opened;

            lock (_lock)
            {
                if (_opened.Task.IsCompleted)
                    return _interruption.Token;

                opened = _opened.Task;
            }

            await opened.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Returns a source that is completed.
    /// </summary>
    private static TaskCompletionSource CreateOpened()
    {
        var result = new TaskCompletionSource();
        result.SetResult();
        return result;
    }
}
