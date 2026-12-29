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

using BAnalyzer.Utils;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="UnexpectedErrorReporter"/>.
/// </summary>
[TestClass]
public class UnexpectedErrorReporterTest
{
    private string _folder;
    private DateTime _now;
    private readonly List<string> _shown = [];

    private string LogFile => Path.Combine(_folder, "Log.txt");

    /// <summary>
    /// Creates the folder of the log file.
    /// </summary>
    [TestInitialize]
    public void Initialize()
    {
        _folder = Directory.CreateTempSubdirectory("UnexpectedErrorReporterTest").FullName;
        _now = new DateTime(2026, 1, 1);
    }

    /// <summary>
    /// Deletes the folder of the log file.
    /// </summary>
    [TestCleanup]
    public void Cleanup() => Directory.Delete(_folder, recursive: true);

    /// <summary>
    /// Returns an error of the first place in the code.
    /// </summary>
    private static Exception ErrorA(string message = "A")
    {
        try { throw new InvalidOperationException(message); }
        catch (Exception e) { return e; }
    }

    /// <summary>
    /// Returns an error of the second place in the code.
    /// </summary>
    private static Exception ErrorB(string message = "B")
    {
        try { throw new InvalidOperationException(message); }
        catch (Exception e) { return e; }
    }

    /// <summary>
    /// Returns the number of errors in the log file.
    /// </summary>
    private int LoggedErrorsCount => File.ReadAllText(LogFile).Split("Unhandled Exception").Length - 1;

    /// <summary>
    /// Creates the reporter to be tested.
    /// </summary>
    private UnexpectedErrorReporter CreateReporter(Action<Exception> show = null) =>
        new(LogFile, show ?? (e => _shown.Add(e.Message)), () => _now);

    /// <summary>
    /// An error that keeps coming back must not bury the user under messages, whatever its text is.
    /// </summary>
    [TestMethod]
    public void RepeatedErrorIsReportedOnceInAWhile()
    {
        var reporter = CreateReporter();

        for (var i = 0; i < 59; i++)
        {
            reporter.Report(ErrorA($"A{i}"));
            _now += TimeSpan.FromSeconds(1);
        }

        CollectionAssert.AreEqual(new[] { "A0" }, _shown);
        Assert.AreEqual(1, LoggedErrorsCount);

        _now += TimeSpan.FromSeconds(1);
        reporter.Report(ErrorA("again"));

        CollectionAssert.AreEqual(new[] { "A0", "again" }, _shown);
        Assert.AreEqual(2, LoggedErrorsCount);
    }

    /// <summary>
    /// Errors of different places in the code are independent of each other.
    /// </summary>
    [TestMethod]
    public void DifferentErrorsAreAllReported()
    {
        var reporter = CreateReporter();
        reporter.Report(ErrorA());
        reporter.Report(ErrorB());
        reporter.Report(ErrorA());

        CollectionAssert.AreEqual(new[] { "A", "B" }, _shown);
    }

    /// <summary>
    /// The same text is not shown twice in a row, even if the stack trace differs; it is logged, though.
    /// </summary>
    [TestMethod]
    public void SameTextIsShownOnceInAWhile()
    {
        var reporter = CreateReporter();
        reporter.Report(ErrorB());
        reporter.Report(ErrorA("B"));

        CollectionAssert.AreEqual(new[] { "B" }, _shown);
        Assert.AreEqual(2, LoggedErrorsCount);
    }

    /// <summary>
    /// Errors of two places with the same text must not keep each other from being shown again.
    /// </summary>
    [TestMethod]
    public void AlternatingErrorsWithTheSameTextAreShownAgain()
    {
        var reporter = CreateReporter();

        for (var i = 0; i < 20; i++) // ten minutes
        {
            reporter.Report(i % 2 == 0 ? ErrorA("same") : ErrorB("same"));
            _now += TimeSpan.FromSeconds(30);
        }

        Assert.AreEqual(10, _shown.Count);
    }

    /// <summary>
    /// Errors wrapped in the same way are told apart by their causes.
    /// </summary>
    [TestMethod]
    public void WrappedErrorsAreToldApart()
    {
        var reporter = CreateReporter();
        reporter.Report(new InvalidOperationException("Wrapped A", ErrorA()));
        reporter.Report(new InvalidOperationException("Wrapped B", ErrorB()));
        reporter.Report(new InvalidOperationException("Wrapped again", ErrorA()));

        CollectionAssert.AreEqual(new[] { "Wrapped A", "Wrapped B" }, _shown);
    }

    /// <summary>
    /// While the user reads a message, other errors are only written to the file, and the time
    /// till the same error is reported again begins when the message is closed.
    /// </summary>
    [TestMethod]
    public void OnlyOneMessageIsShownAtATime()
    {
        UnexpectedErrorReporter reporter = null;
        reporter = CreateReporter(e =>
        {
            _shown.Add(e.Message);
            reporter.Report(ErrorA());
            reporter.Report(ErrorB());
            _now += TimeSpan.FromMinutes(10);
        });

        reporter.Report(ErrorA());
        CollectionAssert.AreEqual(new[] { "A" }, _shown);
        Assert.AreEqual(2, LoggedErrorsCount);

        reporter.Report(ErrorA());
        CollectionAssert.AreEqual(new[] { "A" }, _shown);
    }

    /// <summary>
    /// A file that can't be written must not keep the message from the user.
    /// </summary>
    [TestMethod]
    public void ErrorIsShownIfItCannotBeLogged()
    {
        Directory.CreateDirectory(LogFile);
        CreateReporter().Report(ErrorA());

        CollectionAssert.AreEqual(new[] { "A" }, _shown);
    }
}
