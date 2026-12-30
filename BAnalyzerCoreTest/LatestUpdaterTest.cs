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

using BAnalyzer.Controllers;
using System.Collections.Concurrent;

namespace BAnalyzerCoreTest;

[TestClass]
public class LatestUpdaterTest
{
    /// <summary>
    /// The time after which a test has failed, because an update that should have ended has not.
    /// </summary>
    private const int TimeoutMs = 20000;

    /// <summary>
    /// Carries out what is posted to it on the thread that calls <see cref="Run"/>, like the thread of the user
    /// interface does.
    /// </summary>
    private sealed class OneThreadContext : SynchronizationContext
    {
        private readonly BlockingCollection<Action> _actions = [];

        /// <inheritdoc/>
        public override void Post(SendOrPostCallback d, object state) => _actions.Add(() => d(state));

        /// <summary>
        /// Runs the given asynchronous method to its end on the current thread.
        /// </summary>
        public void Run(Func<Task> method)
        {
            var previous = Current;
            SetSynchronizationContext(this);

            try
            {
                var task = method();
                task.ContinueWith(_ => _actions.CompleteAdding(), TaskScheduler.Default);

                foreach (var action in _actions.GetConsumingEnumerable())
                    action();

                task.GetAwaiter().GetResult();
            }
            finally
            {
                SetSynchronizationContext(previous);
            }
        }
    }

    /// <summary>
    /// The retrievals of an updater, each of which ends when the test says so.
    /// </summary>
    private sealed class Source
    {
        private readonly SemaphoreSlim _started = new(0);
        private TaskCompletionSource<string> _result;

        /// <summary>
        /// Constructor. What an input is about is given by its tens.
        /// </summary>
        public Source() => Updater = new LatestUpdater<int, string>(async (input, isFundamental, token) =>
        {
            Started.Add((input, isFundamental));
            Token = token;
            _result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            _started.Release();
            return await _result.Task;
        }, Shown.Add, input => input / 10, () => Shown.Add(Cleared));

        /// <summary>
        /// Stands among what has been shown for having been cleared.
        /// </summary>
        public const string Cleared = "cleared";

        /// <summary>
        /// The updater under test.
        /// </summary>
        public LatestUpdater<int, string> Updater { get; }

        /// <summary>
        /// The retrievals so far.
        /// </summary>
        public List<(int Input, bool IsFundamental)> Started { get; } = [];

        /// <summary>
        /// What has been shown so far.
        /// </summary>
        public List<string> Shown { get; } = [];

        /// <summary>
        /// The token of the last retrieval.
        /// </summary>
        public CancellationToken Token { get; private set; }

        /// <summary>
        /// Waits for the next retrieval to begin.
        /// </summary>
        public async Task WaitForStart() => Assert.IsTrue(await _started.WaitAsync(TimeSpan.FromSeconds(10)));

        /// <summary>
        /// Ends the running retrieval with the given result.
        /// </summary>
        public void Finish(string result) => _result.SetResult(result);

        /// <summary>
        /// Updates according to the given input; the retrieval ends with the given result.
        /// </summary>
        public async Task Update(int input, string result, bool isFundamental = false)
        {
            var update = Updater.UpdateAsync(input, isFundamental);
            await WaitForStart();
            Finish(result);
            await update;
        }

        /// <summary>
        /// Ends the running retrieval with an error.
        /// </summary>
        public void Fail() => _result.SetException(new InvalidOperationException("No connection"));
    }

    [TestMethod]
    [Timeout(TimeoutMs)]
    public async Task OnlyTheLatestInputThatArrivesMeanwhileIsProcessed()
    {
        // Arrange
        var source = new Source();
        var update = source.Updater.UpdateAsync(1);
        await source.WaitForStart();

        // Act
        await source.Updater.UpdateAsync(2);
        await source.Updater.UpdateAsync(3);
        source.Finish("a");
        await source.WaitForStart();
        source.Finish("b");
        await update;

        // Assert
        CollectionAssert.AreEqual(new[] { (1, false), (3, false) }, source.Started);
        CollectionAssert.AreEqual(new[] { "a", "b" }, source.Shown);
    }

    [TestMethod]
    [Timeout(TimeoutMs)]
    public async Task FundamentalUpdateGivesWayToOneFromTheDataThatIsThere()
    {
        // Arrange
        var source = new Source();
        var update = source.Updater.UpdateAsync(1, isFundamental: true);
        await source.WaitForStart();
        Assert.IsFalse(source.Token.IsCancellationRequested);

        // Act
        await source.Updater.UpdateAsync(2);
        var isCancelled = source.Token.IsCancellationRequested;
        source.Finish("outdated");
        await source.WaitForStart();
        source.Finish("b");
        await update;

        // Assert
        Assert.IsTrue(isCancelled);
        CollectionAssert.AreEqual(new[] { (1, true), (2, false) }, source.Started);
        CollectionAssert.AreEqual(new[] { "b" }, source.Shown);
    }

    [TestMethod]
    [Timeout(TimeoutMs)]
    public async Task FundamentalUpdateIsSkippedWhileAnotherOneIsRunning()
    {
        // Arrange
        var source = new Source();
        var update = source.Updater.UpdateAsync(1, isFundamental: true);
        await source.WaitForStart();

        // Act
        await source.Updater.UpdateAsync(2, isFundamental: true);
        source.Finish("a");
        await update;

        // Assert
        CollectionAssert.AreEqual(new[] { (1, true) }, source.Started);
        CollectionAssert.AreEqual(new[] { "a" }, source.Shown);
    }

    [TestMethod]
    [Timeout(TimeoutMs)]
    public async Task FundamentalUpdateFollowsARunningOneFromTheDataThatIsThere()
    {
        // Arrange
        var source = new Source();
        var update = source.Updater.UpdateAsync(1);
        await source.WaitForStart();

        // Act
        await source.Updater.UpdateAsync(2, isFundamental: true);
        source.Finish("a");
        await source.WaitForStart();
        source.Finish("b");
        await update;

        // Assert
        CollectionAssert.AreEqual(new[] { (1, false), (2, true) }, source.Started);
        CollectionAssert.AreEqual(new[] { "a", "b" }, source.Shown);
    }

    [TestMethod]
    [Timeout(TimeoutMs)]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ShownOutputStaysWithoutAResultForTheSameSubject(bool isFundamental)
    {
        // Arrange
        var source = new Source();
        await source.Update(11, "a");

        // Act
        await source.Update(12, null, isFundamental);

        // Assert
        CollectionAssert.AreEqual(new[] { "a" }, source.Shown);
    }

    [TestMethod]
    [Timeout(TimeoutMs)]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ShownOutputIsClearedOnceWithoutAResultForAnotherSubject(bool isFundamental)
    {
        // Arrange
        var source = new Source();
        await source.Update(11, "a");

        // Act
        await source.Update(21, null, isFundamental);
        await source.Update(22, null, isFundamental);
        await source.Update(23, "b", isFundamental);
        await source.Update(24, null, isFundamental);
        await source.Update(11, null, isFundamental);

        // Assert
        CollectionAssert.AreEqual(new[] { "a", Source.Cleared, "b", Source.Cleared }, source.Shown);
    }

    [TestMethod]
    [Timeout(TimeoutMs)]
    public async Task OutputOfThePreviousSubjectThatArrivesLateIsClearedAsWell()
    {
        // Arrange
        var source = new Source();
        var update = source.Updater.UpdateAsync(11);
        await source.WaitForStart();

        // Act
        await source.Updater.UpdateAsync(21);
        source.Finish("a");
        await source.WaitForStart();
        source.Finish(null);
        await update;

        // Assert
        CollectionAssert.AreEqual(new[] { "a", Source.Cleared }, source.Shown);
    }

    [TestMethod]
    [Timeout(TimeoutMs)]
    [DataRow("b", "b")]
    [DataRow(null, Source.Cleared)]
    public async Task CancelledUpdateNeitherClearsNorCountsAsShown(string result, string shown)
    {
        // Arrange
        var source = new Source();
        await source.Update(11, "a");
        var update = source.Updater.UpdateAsync(21, isFundamental: true);
        await source.WaitForStart();

        // Act
        await source.Updater.UpdateAsync(22);
        source.Finish(null);
        await source.WaitForStart();
        source.Finish(result);
        await update;

        // Assert
        CollectionAssert.AreEqual(new[] { "a", shown }, source.Shown);
    }

    [TestMethod]
    [Timeout(TimeoutMs)]
    public async Task ClearsAtTheBeginningWithoutAResult()
    {
        // Arrange
        var source = new Source();

        // Act
        await source.Update(11, null);

        // Assert
        CollectionAssert.AreEqual(new[] { Source.Cleared }, source.Shown);
    }

    [TestMethod]
    [Timeout(TimeoutMs)]
    public async Task ShownOutputStaysWithoutAResultIfSubjectsAreNotDistinguished()
    {
        // Arrange
        var shown = new List<string>();
        var updater = new LatestUpdater<string, string>((x, _, _) => Task.FromResult(x), shown.Add);

        // Act
        await updater.UpdateAsync("a");
        await updater.UpdateAsync(null);

        // Assert
        CollectionAssert.AreEqual(new[] { "a" }, shown);
    }

    [TestMethod]
    [Timeout(TimeoutMs)]
    [DataRow(false)]
    [DataRow(true)]
    public async Task UpdatesGoOnAfterAnError(bool isFundamental)
    {
        // Arrange
        var source = new Source();
        var update = source.Updater.UpdateAsync(1, isFundamental);
        await source.WaitForStart();

        // Act
        source.Fail();
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => update);
        update = source.Updater.UpdateAsync(2, isFundamental);
        await source.WaitForStart();
        source.Finish("b");
        await update;

        // Assert
        CollectionAssert.AreEqual(new[] { "b" }, source.Shown);
    }

    [TestMethod]
    [Timeout(TimeoutMs)]
    public void RetrievesInTheBackgroundAndShowsOnTheThreadOfTheCaller()
    {
        // Arrange
        var retrieved = new ConcurrentQueue<int>();
        var shown = new ConcurrentQueue<int>();

        var updater = new LatestUpdater<int, string>(async (_, _, _) =>
        {
            retrieved.Enqueue(Environment.CurrentManagedThreadId);
            await Task.Delay(10);
            return "a";
        }, _ => shown.Enqueue(Environment.CurrentManagedThreadId));

        // Act: the second update is processed by the loop of the first one
        new OneThreadContext().Run(() => Task.WhenAll(updater.UpdateAsync(1), updater.UpdateAsync(2)));

        // Assert
        var caller = Environment.CurrentManagedThreadId;
        Assert.HasCount(2, retrieved);
        Assert.DoesNotContain(caller, retrieved);
        CollectionAssert.AreEqual(new[] { caller, caller }, shown.ToArray());
    }
}
