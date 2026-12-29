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

using System.IO;

namespace BAnalyzer.Utils;

/// <summary>
/// Writes the errors nobody has handled to a log file and shows them to the user. An error that keeps coming back
/// (e.g. with each tick of a timer) is reported once in a while only, so that the program remains usable.
/// </summary>
/// <param name="logFilePath">The file the errors are appended to.</param>
/// <param name="show">Shows an error and returns when the user has seen it.</param>
/// <param name="now">The clock.</param>
public sealed class UnexpectedErrorReporter(string logFilePath, Action<Exception> show, Func<DateTime> now)
{
    /// <summary>
    /// For how long an error is not reported again after the user has seen it.
    /// </summary>
    public static readonly TimeSpan RepeatPeriod = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The places in the code and the texts of the errors reported so far and when it was.
    /// </summary>
    private readonly Dictionary<string, DateTime> _reported = [];

    private bool _isShowing;

    /// <summary>
    /// Returns "true" if an error of the given place or with the given text has been reported recently.
    /// </summary>
    private bool IsRecent(string key) => _reported.TryGetValue(key, out var time) && now() - time < RepeatPeriod;

    /// <summary>
    /// Reports the given error. One that occurs while another one is being shown is only written to the file.
    /// </summary>
    public void Report(Exception error)
    {
        // Neither the place nor the text alone is enough to recognize an error that keeps coming back: the text can
        // contain details that differ, and so can the stack trace, because the runtime optimizes the code on the way.
        var cause = error.GetBaseException();
        var text = $"{cause.GetType()}: {cause.Message}";
        var place = $"{cause.GetType()}{cause.StackTrace ?? cause.Message}";

        if (IsRecent(place))
            return;

        var isShown = !_isShowing && !IsRecent(text);
        _reported[place] = now();
        Log(error);

        if (!isShown)
            return;

        _isShowing = true;

        try
        {
            show(error);
        }
        finally
        {
            _isShowing = false;
            _reported[place] = _reported[text] = now();
        }
    }

    /// <summary>
    /// Appends the given error to the log file.
    /// </summary>
    public void Log(Exception error)
    {
        try
        {
            using var writer = File.AppendText(logFilePath);
            writer.WriteLine("/--------------------------------/");
            writer.WriteLine($"{now()}: Unhandled Exception");
            writer.WriteLine(error);
            writer.WriteLine("/--------------------------------/");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Nothing else can be done.
        }
    }
}
