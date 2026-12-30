//Copyright (c) 2024 Denys Dragunov, dragunovdenis@gmail.com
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

namespace BAnalyzer.Controllers;

/// <summary>
/// Keeps something on the screen up to date: retrieves it in the background and shows it. Only one retrieval runs at
/// a time; of the inputs that arrive meanwhile only the latest is processed. To be used from the UI thread.
/// </summary>
/// <param name="retrieve">Retrieves what is to be shown; "null" if there is nothing to show. The second parameter
/// tells whether new data may be requested from the server, the third one whether the result is still needed.</param>
/// <param name="show">Shows what has been retrieved.</param>
/// <param name="getSubject">Returns what the given input is about, for example the coin; needed for
/// <paramref name="clear"/>.</param>
/// <param name="clear">Clears what is shown. Called if there is nothing to show and what is shown is about something
/// else. What is shown of the same subject stays, because the retrieval might succeed the next time.</param>
public sealed class LatestUpdater<TInput, TOutput>(Func<TInput, bool, CancellationToken, Task<TOutput>> retrieve,
    Action<TOutput> show, Func<TInput, object> getSubject = null, Action clear = null) where TOutput : class
{
    /// <summary>
    /// An update that has been asked for.
    /// </summary>
    private sealed class Request(TInput input, bool isFundamental)
    {
        /// <summary>
        /// The input.
        /// </summary>
        public TInput Input { get; } = input;

        /// <summary>
        /// "True" if new data may be requested from the server.
        /// </summary>
        public bool IsFundamental { get; } = isFundamental;

        /// <summary>
        /// Cancels the update.
        /// </summary>
        public CancellationTokenSource Cancellation { get; } = new();
    }

    private Request _latest;

    private bool _isRunning;

    /// <summary>
    /// What the shown output is about.
    /// </summary>
    private object _shownSubject;

    /// <summary>
    /// Shows the given output of the given input; "null" if there is nothing to show.
    /// </summary>
    private void Show(TInput input, TOutput output)
    {
        var subject = getSubject?.Invoke(input);

        if (output != null)
            show(output);
        else if (!Equals(subject, _shownSubject))
            clear?.Invoke();

        _shownSubject = subject;
    }

    /// <summary>
    /// Updates what is shown according to the given input.
    /// </summary>
    /// <param name="input">The input.</param>
    /// <param name="isFundamental">"True" if new data may be requested from the server. Such an update gives way to
    /// one that can be done with the data that is there, and is skipped if another one of its kind is running.</param>
    public async Task UpdateAsync(TInput input, bool isFundamental = false)
    {
        if (_latest is { IsFundamental: true })
        {
            if (!isFundamental)
                _latest.Cancellation.Cancel();
            else if (_isRunning)
                return;
        }

        _latest = new Request(input, isFundamental);

        if (_isRunning)
            return;

        _isRunning = true;

        try
        {
            Request request;

            do
            {
                request = _latest;
                var token = request.Cancellation.Token;
                var output = await Task.Run(() => retrieve(request.Input, request.IsFundamental, token));

                if (!token.IsCancellationRequested)
                    Show(request.Input, output);

            } while (request != _latest);
        }
        finally
        {
            _isRunning = false;
        }
    }
}
