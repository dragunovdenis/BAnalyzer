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

namespace RnnPredictor;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    private const string LogFileName = "RnnPredictorExceptionLog.txt";

    /// <summary>
    /// Constructor.
    /// </summary>
    public App()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log((Exception)args.ExceptionObject);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
    }

    /// <summary>
    /// Reports an unhandled UI-thread exception and keeps the application running.
    /// </summary>
    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log(e.Exception);
        MessageBox.Show(e.Exception.Message, "RnnPredictor: unexpected error", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    /// <summary>
    /// Appends the given exception to the log file next to the executable.
    /// </summary>
    private static void Log(Exception e)
    {
        try
        {
            using var sw = File.AppendText(Path.Combine(AppContext.BaseDirectory, LogFileName));
            sw.WriteLine("/--------------------------------/");
            sw.WriteLine($"{DateTime.Now}: Unhandled Exception");
            sw.WriteLine(e);
            sw.WriteLine("/--------------------------------/");
        }
        catch (IOException)
        {
            // Nothing else can be done.
        }
    }
}
