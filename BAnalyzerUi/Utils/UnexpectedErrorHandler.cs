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
using System.Windows;
using System.Windows.Threading;

namespace BAnalyzer.Utils;

/// <summary>
/// Keeps an application running after an unexpected error in the thread of its user interface.
/// </summary>
public static class UnexpectedErrorHandler
{
    /// <summary>
    /// Takes over the unexpected errors of the given application. Has to be called before its first window is created.
    /// </summary>
    public static void Attach(Application application, string applicationName, string logFilePath)
    {
        // Without a main window (e.g. if it could not be created or is just closed) there is nothing to go on with.
        bool CanContinue() => application.MainWindow is { IsLoaded: true } window &&
                              PresentationSource.FromVisual(window) != null;

        void Show(Exception error)
        {
            var canContinue = CanContinue();

            MessageBox.Show($"Something unexpected has gone wrong: {error.Message}" + Environment.NewLine +
                Environment.NewLine + (canContinue
                    ? $"{applicationName} goes on running, but what has failed may not work correctly " +
                      "until it is restarted."
                    : $"{applicationName} has to be closed.") + Environment.NewLine +
                $"The details are in {Path.GetFileName(logFilePath)}.",
                $"{applicationName}: unexpected error", MessageBoxButton.OK, MessageBoxImage.Error);

            if (!canContinue)
                Environment.Exit(1);
        }

        var reporter = new UnexpectedErrorReporter(logFilePath, Show, () => DateTime.Now);

        AppDomain.CurrentDomain.UnhandledException += (_, e) => reporter.Log((Exception)e.ExceptionObject);
        application.DispatcherUnhandledException += (_, e) =>
        {
            reporter.Report(e.Exception);
            e.Handled = true;
        };
    }
}
