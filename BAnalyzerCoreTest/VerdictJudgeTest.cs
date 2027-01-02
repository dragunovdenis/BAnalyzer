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

using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Ollama;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="VerdictJudge"/> and of scoring a journal from two places at once.
/// </summary>
[TestClass]
public class VerdictJudgeTest
{
    private static readonly TimeGranularity Minute = new("1m", 60);

    /// <summary>
    /// The moment the outlooks are stated.
    /// </summary>
    private static readonly DateTime Start = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly string _folder =
        Path.Combine(Path.GetTempPath(), "BAnalyzerVerdictJudgeTest-" + Guid.NewGuid().ToString("N"));

    private readonly ManualTimeProvider _time = new(Start);
    private VerdictJournal _journal;

    /// <summary>
    /// "True" if the test exchange does not answer.
    /// </summary>
    private bool _isDown;

    /// <summary>
    /// What the test exchange waits for before it answers.
    /// </summary>
    private Task _answer = Task.CompletedTask;

    /// <summary>
    /// The number of requests the test exchange has got.
    /// </summary>
    private int _requests;

    /// <summary>
    /// The test exchange: every price is 110.
    /// </summary>
    private StubToolClient _client;

    [TestInitialize]
    public void Initialize()
    {
        _journal = VerdictJournal.Load(Path.Combine(_folder, "verdicts.xml"), out _);
        _client = new StubToolClient([], granularities: [Minute, new TimeGranularity("1h", 3600)])
        {
            Symbols = ["BTCUSDT"],
            KLinesHandler = async (_, granularity, _, to) =>
            {
                Interlocked.Increment(ref _requests);
                var isDown = _isDown;
                await _answer;

                return isDown ? ([], false) : ([new KLine
                {
                    OpenTime = to - 2 * granularity.Span, CloseTime = to - granularity.Span, OpenPrice = 110,
                    ClosePrice = 110, HighPrice = 110, LowPrice = 110, Volume = 1,
                }], true);
            },
        };
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    /// <summary>
    /// Records an "up" for the given number of hours at a price of 100.
    /// </summary>
    private void Add(int hours)
    {
        var verdict = new Verdict("BTCUSDT", VerdictDirection.Up, 0.4, TimeSpan.FromHours(hours), $"{hours} hours");
        _journal.Add("model-a", Start, "?", new VerdictReading("?", [new VerdictLine("?", verdict, null)]),
            new Dictionary<string, double> { ["BTCUSDT"] = 100 });
    }

    /// <summary>
    /// Creates the judge.
    /// </summary>
    private VerdictJudge CreateJudge() => new(() => _journal, _client, _time);

    [TestMethod]
    public async Task OutlooksAreScoredWhenTheirTimeHasPassed()
    {
        Add(1);
        Add(2);
        var judge = CreateJudge();

        // Nothing is due: the exchange is not asked.
        await judge.JudgeAsync(CancellationToken.None);
        _requests.Should().Be(0);

        _time.UtcNow = Start.AddHours(2).AddMinutes(-2);
        await judge.JudgeAsync(CancellationToken.None);
        _journal.Records.Select(x => x.Result).Should().Equal(VerdictResult.Right, VerdictResult.Pending);
        VerdictJournal.Load(_journal.FilePath, out _).Records.Should().Equal(_journal.Records);

        // What is scored is not scored again, and the next one is scored as soon as its time has passed.
        var requests = _requests;
        _time.UtcNow = Start.AddHours(2).AddMinutes(-1);
        await judge.JudgeAsync(CancellationToken.None);
        _requests.Should().Be(requests);

        _time.UtcNow = Start.AddHours(2);
        await judge.JudgeAsync(CancellationToken.None);
        _journal.Records.Should().OnlyContain(x => x.Result == VerdictResult.Right);
    }

    [TestMethod]
    public async Task ExchangeThatDoesNotAnswerIsLeftAloneForAWhile()
    {
        Add(1);
        var judge = CreateJudge();
        _isDown = true;
        _time.UtcNow = Start.AddHours(2);
        await judge.JudgeAsync(CancellationToken.None);
        _journal.Records.Single().Result.Should().Be(VerdictResult.Pending);

        _isDown = false;
        var requests = _requests;
        _time.UtcNow += VerdictJudge.RetryDelay - TimeSpan.FromSeconds(1);
        await judge.JudgeAsync(CancellationToken.None);
        _requests.Should().Be(requests);

        _time.UtcNow += TimeSpan.FromSeconds(1);
        await judge.JudgeAsync(CancellationToken.None);
        _journal.Records.Single().Result.Should().Be(VerdictResult.Right);
    }

    [TestMethod]
    public async Task WhatCouldNotBeSavedIsSavedLater()
    {
        // Arrange: the outlook is scored, but a folder is where the file of the journal should be.
        Add(1);
        var judge = CreateJudge();
        Directory.CreateDirectory(_journal.FilePath);
        _time.UtcNow = Start.AddHours(1);
        await VerdictScorer.ScoreAsync(_journal, _client, _time.UtcNow, null, CancellationToken.None);
        await judge.JudgeAsync(CancellationToken.None);
        _journal.HasUnsavedChanges.Should().BeTrue();
        judge.IsRunning.Should().BeFalse();
        Directory.Delete(_journal.FilePath);

        // Act
        _time.UtcNow += VerdictJudge.RetryDelay;
        await judge.JudgeAsync(CancellationToken.None);

        // Assert
        VerdictJournal.Load(_journal.FilePath, out _).Records.Single().Result.Should().Be(VerdictResult.Right);
    }

    [TestMethod]
    public async Task SecondCallDoesNothingWhileTheFirstOneIsAtItAndACancellationIsNoError()
    {
        Add(1);
        Add(1);
        var judge = CreateJudge();
        var answer = new TaskCompletionSource();
        _answer = answer.Task;
        _time.UtcNow = Start.AddHours(2);
        using var cancellation = new CancellationTokenSource();

        var first = judge.JudgeAsync(cancellation.Token);
        judge.IsRunning.Should().BeTrue();
        judge.JudgeAsync(CancellationToken.None).IsCompletedSuccessfully.Should().BeTrue();

        await cancellation.CancelAsync();
        answer.SetResult();
        await first;
        judge.IsRunning.Should().BeFalse();

        // The cancellation is no failure of the exchange, so nothing keeps the next call from scoring the rest.
        await judge.JudgeAsync(CancellationToken.None);
        _journal.Records.Should().OnlyContain(x => x.Result == VerdictResult.Right);
    }

    [TestMethod]
    public async Task RoundThatFailsDoesNotUndoWhatAnotherOneHasScored()
    {
        // Arrange: the first round is given its prices late. The second one begins meanwhile, and gets none.
        Add(1);
        var answer = new TaskCompletionSource();
        _answer = answer.Task;
        var now = Start.AddHours(2);

        // Act
        var first = Task.Run(() => VerdictScorer.ScoreAsync(_journal, _client, now, null, CancellationToken.None));
        SpinWait.SpinUntil(() => Volatile.Read(ref _requests) == 1, TimeSpan.FromSeconds(10)).Should().BeTrue();
        _isDown = true;
        var second = VerdictScorer.ScoreAsync(_journal, _client, now, null, CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        var third = VerdictScorer.ScoreAsync(_journal, _client, now, null, cancellation.Token);
        await cancellation.CancelAsync();
        answer.SetResult();

        // Assert: the second round finds nothing left to do; the third one has been given up while it waited.
        (await first).Should().Be(new VerdictScoringOutcome(1, 0, 0, null));
        (await second).Should().Be(new VerdictScoringOutcome(0, 0, 0, null));
        await third.Invoking(x => x).Should().ThrowAsync<OperationCanceledException>();
        _requests.Should().Be(1);
        _journal.Records.Single().Result.Should().Be(VerdictResult.Right);
    }
}
