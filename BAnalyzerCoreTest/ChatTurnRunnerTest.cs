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

using System.Runtime.CompilerServices;
using System.Text.Json;
using BAnalyzerCore.Ollama;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="ChatTurnRunner"/>.
/// </summary>
/// <remarks>
/// The runner is exercised against the fakes below, so that the tests need
/// neither an Ollama service nor an exchange to run.
/// </remarks>
[TestClass]
public class ChatTurnRunnerTest
{
    /// <summary>
    /// A single response of a model: what it says and what it asks for.
    /// </summary>
    /// <param name="Usage">What the service reports the response has cost ("null" if nothing).</param>
    /// <param name="Thinking">The reasoning that precedes the response ("null" if none).</param>
    private sealed record Response(string Content, IReadOnlyList<ToolCall> Calls = null, ChatUsage Usage = null,
        string Thinking = null);

    /// <summary>
    /// Builds a usage report of a response to a request of the given size.
    /// </summary>
    private static ChatUsage Usage(int promptTokens, int generatedTokens = 10, string doneReason = "stop") =>
        new(doneReason, promptTokens, generatedTokens, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.FromSeconds(1));

    /// <summary>
    /// A client that replays the pre-defined responses, one per call, and
    /// records the conversation it was given every time.
    /// </summary>
    private sealed class StubClient(params Response[] responses) : IOllamaClient
    {
        /// <summary>
        /// Snapshots of the history as of every streaming call, in order.
        /// </summary>
        public List<List<ChatMessage>> Conversations { get; } = [];

        /// <summary>
        /// The tool sets the client was called with, in order. A "null" entry
        /// means the tools were withheld.
        /// </summary>
        public List<IReadOnlyList<ToolDefinition>> OfferedTools { get; } = [];

        /// <summary>
        /// An exception to throw instead of streaming the response of the given index.
        /// </summary>
        public (int Index, Exception Error)? Failure { get; init; }

        public Task<ModelsResult> TryGetModelsAsync(CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<ModelCaps?> GetModelCapsAsync(string model, CancellationToken ct) => 
            throw new NotSupportedException();

        /// <summary>
        /// What the client reports as the models the service has loaded.
        /// </summary>
        public RunningModelsResult Running { get; init; } = new(true, [], null);

        /// <summary>
        /// The number of times the client was asked about the loaded models.
        /// </summary>
        public int RunningRequests { get; private set; }

        /// <summary>
        /// Called when the client is asked about the loaded models.
        /// </summary>
        public Action OnRunningRequested { get; init; }

        public Task<RunningModelsResult> GetRunningModelsAsync(CancellationToken ct)
        {
            RunningRequests++;
            OnRunningRequested?.Invoke();

            return Task.FromResult(Running);
        }

        public Task<TranscriptionResult> TranscribeAsync(string model, byte[] wavAudio, CancellationToken ct) =>
            throw new NotSupportedException();

        /// <summary>
        /// The options the client was called with, in order.
        /// </summary>
        public List<ChatRequestOptions> Options { get; } = [];

        public async IAsyncEnumerable<ChatChunk> ChatStreamAsync(string model,
            IReadOnlyList<ChatMessage> history, IReadOnlyList<ToolDefinition> tools,
            ChatRequestOptions options, [EnumeratorCancellation] CancellationToken ct)
        {
            var index = Conversations.Count;

            Conversations.Add(history.ToList());
            OfferedTools.Add(tools);
            Options.Add(options);

            if (Failure?.Index == index) throw Failure.Value.Error;

            // Running out of the scripted responses means the runner has looped
            // more times than the test expects, which must not pass silently.
            if (index >= responses.Length)
                throw new InvalidOperationException($"Unexpected request #{index}.");

            var response = responses[index];

            if (response.Thinking != null)
                yield return new ChatChunk(null, response.Thinking, null);

            // The content is delivered in pieces to imitate the actual streaming.
            foreach (var piece in response.Content ?? "")
                yield return new ChatChunk(piece.ToString(), null, null);

            if (response.Calls != null)
                yield return new ChatChunk(null, null, response.Calls);

            if (response.Usage != null)
                yield return new ChatChunk(null, null, null, response.Usage);

            await Task.CompletedTask;
        }

        public void Dispose() { }
    }

    /// <summary>
    /// An executor that serves every request with a fixed answer.
    /// </summary>
    private sealed class StubExecutor(bool success = true) : IToolExecutor
    {
        /// <summary>
        /// The calls that were actually executed, in order.
        /// </summary>
        public List<ToolCall> Executed { get; } = [];

        public IReadOnlyList<ToolDefinition> GetToolDefinitions() => [SomeTool()];

        /// <summary>
        /// Whether the data is reported as limited by the context.
        /// </summary>
        public bool IsLimited { get; init; }

        /// <summary>
        /// The budgets the calls were executed with, in order.
        /// </summary>
        public List<ToolBudget> Budgets { get; } = [];

        /// <summary>
        /// The data every request is served with.
        /// </summary>
        public string Data { get; init; }

        public Task<ToolCallResult> ExecuteAsync(ToolCall call, ToolBudget budget, CancellationToken ct)
        {
            Executed.Add(call);
            Budgets.Add(budget);

            return Task.FromResult(new ToolCallResult(Data ?? $"Data for {call.Name}",
                $"Summary of {call.Name}", success, IsLimited));
        }
    }

    /// <summary>
    /// An observer that merely records what it is told.
    /// </summary>
    private sealed class RecordingObserver : IChatTurnObserver
    {
        public string Content { get; private set; } = "";
        public string Thinking { get; private set; } = "";
        public int ThinkingBreaks { get; private set; }
        public int ToolCallsStarted { get; private set; }
        public List<(string Tool, string Summary, bool Success)> ToolCallsCompleted { get; } = [];
        public List<ChatTurnUsage> Usages { get; } = [];

        public void OnThinking(string text) => Thinking += text;
        public void OnContent(string text) => Content += text;
        public void OnThinkingBreak() => ThinkingBreaks++;
        public void OnToolCallStarted() => ToolCallsStarted++;

        public void OnToolCallCompleted(string tool, string summary, bool success) =>
            ToolCallsCompleted.Add((tool, summary, success));

        public void OnUsageChanged(ChatTurnUsage usage) => Usages.Add(usage);
    }

    private static ToolDefinition SomeTool() =>
        new("get_candles", "Returns candles.",
            [new ToolParameter("symbol", "string", "Trading pair.")]);

    private static ToolCall SomeCall(string name = "get_candles") =>
        new("call-1", name, JsonDocument.Parse("""{"symbol":"BTCUSDT"}""").RootElement);

    private static List<ChatMessage> Conversation() =>
        [new(ChatRoles.User, "Hi")];

    /// <summary>
    /// Runs a turn with the given client and returns everything it produced.
    /// </summary>
    private static async Task<(ChatTurnResult Result, List<ChatMessage> History, RecordingObserver Observer)>
        RunAsync(StubClient client, IToolExecutor executor = null, IReadOnlyList<ToolDefinition> tools = null,
            ChatRequestOptions options = null)
    {
        var history = Conversation();
        var observer = new RecordingObserver();

        var runner = new ChatTurnRunner(client, executor ?? new StubExecutor());

        var result = await runner.RunAsync("some-model", history,
            tools ?? [SomeTool()], options, observer, CancellationToken.None);

        return (result, history, observer);
    }

    [TestMethod]
    public async Task RunAsync_WithoutToolCalls_ReturnsTheAnswer()
    {
        var client = new StubClient(new Response("Hello there"));

        var (result, history, observer) = await RunAsync(client);

        result.Success.Should().BeTrue();
        result.Answer.Should().Be("Hello there");
        result.Error.Should().BeNull();
        observer.Content.Should().Be("Hello there");

        // A single pass is enough when the model does not ask for anything.
        client.Conversations.Should().HaveCount(1);

        history.Should().HaveCount(2);
        history[^1].Role.Should().Be(ChatRoles.Assistant);
        history[^1].Content.Should().Be("Hello there");
    }

    [TestMethod]
    public async Task RunAsync_ToolCall_IsServedAndTheAnswerIsResumed()
    {
        var client = new StubClient(
            new Response("", [SomeCall()]),
            new Response("Bitcoin is up."));

        var executor = new StubExecutor();

        var (result, history, observer) = await RunAsync(client, executor);

        result.Success.Should().BeTrue();
        result.Answer.Should().Be("Bitcoin is up.");

        executor.Executed.Should().HaveCount(1);
        observer.ToolCallsStarted.Should().Be(1);
        observer.ToolCallsCompleted.Should().Equal(("get_candles", "Summary of get_candles", true));

        // The reaction to the retrieved data is a new train of thought.
        observer.ThinkingBreaks.Should().Be(1);

        // The request must precede its result, otherwise the model can't tell
        // which answer belongs to which question.
        history.Select(x => x.Role).Should().Equal(ChatRoles.User,
            ChatRoles.Assistant, ChatRoles.Tool, ChatRoles.Assistant);

        history[1].ToolCalls.Should().HaveCount(1);
        history[2].ToolName.Should().Be("get_candles");
        history[2].Content.Should().Be("Data for get_candles");
    }

    [TestMethod]
    public async Task RunAsync_ReportsAFailedToolCallToTheModelAndTheUser()
    {
        var client = new StubClient(
            new Response("", [SomeCall()]),
            new Response("I could not get the data."));

        var executor = new StubExecutor(success: false);

        var (result, _, observer) = await RunAsync(client, executor);

        // A failure of a single request must not cost the user the whole turn.
        result.Success.Should().BeTrue();
        observer.ToolCallsCompleted.Should().Equal(("get_candles", "Summary of get_candles", false));
    }

    [TestMethod]
    public async Task RunAsync_ServesSeveralCallsOfASingleResponse()
    {
        var client = new StubClient(
            new Response("", [SomeCall(), SomeCall()]),
            new Response("Both are up."));

        var executor = new StubExecutor();

        var (result, history, observer) = await RunAsync(client, executor);

        result.Answer.Should().Be("Both are up.");
        executor.Executed.Should().HaveCount(2);
        observer.ToolCallsCompleted.Should().HaveCount(2);

        // One request message, then a result per call.
        history.Where(x => x.Role == ChatRoles.Tool).Should().HaveCount(2);
    }

    [TestMethod]
    public async Task RunAsync_BudgetExhausted_MakesAFinalPassWithoutTools()
    {
        // A model that asks for the data every single time it is given a chance.
        var responses = Enumerable.Range(0, ChatTurnRunner.MaxToolIterations)
            .Select(_ => new Response("", [SomeCall()]))
            .Append(new Response("Enough data.")).ToArray();

        var client = new StubClient(responses);
        var executor = new StubExecutor();

        var (result, history, _) = await RunAsync(client, executor);

        // The turn must terminate with an answer rather than loop forever.
        result.Success.Should().BeTrue();
        result.Answer.Should().Be("Enough data.");

        // Every iteration streams once, plus the final tools-withheld pass.
        client.Conversations.Should().HaveCount(ChatTurnRunner.MaxToolIterations + 1);

        // The last request is the only one made with the tools withheld, which
        // is what makes another request impossible.
        client.OfferedTools[^1].Should().BeNull();
        client.OfferedTools.SkipLast(1).Should().OnlyContain(x => x != null);

        // The budget allows one fewer execution than there are iterations: the
        // last request is answered with the note instead of the data.
        executor.Executed.Should().HaveCount(ChatTurnRunner.MaxToolIterations - 1);

        var lastToolMessage = history.Last(x => x.Role == ChatRoles.Tool);
        lastToolMessage.Content.Should().Contain("limit of the market data requests");
    }

    [TestMethod]
    public async Task RunAsync_StreamingFailure_RestoresTheHistory()
    {
        var client = new StubClient(new Response("Hi"))
        {
            Failure = (0, new HttpRequestException("The service is down."))
        };

        var (result, history, _) = await RunAsync(client);

        result.Success.Should().BeFalse();
        result.Error.Should().Be("The service is down.");

        // A model that sees its own half-produced answer tends to get confused
        // by it, so the turn must leave no trace behind.
        history.Should().HaveCount(1);
        history[0].Role.Should().Be(ChatRoles.User);
    }

    [TestMethod]
    public async Task RunAsync_FailureAfterAToolCall_RemovesTheToolMessagesToo()
    {
        var client = new StubClient(new Response("", [SomeCall()]), new Response("Never sent"))
        {
            Failure = (1, new HttpRequestException("The service is down."))
        };

        var (result, history, _) = await RunAsync(client);

        result.Success.Should().BeFalse();

        // The request of the model and the data it received are both part of
        // the failed turn and must go away with it.
        history.Should().HaveCount(1);
        history[0].Role.Should().Be(ChatRoles.User);
    }

    [TestMethod]
    public async Task RunAsync_EmptyAnswer_IsReportedAsAFailedTurn()
    {
        var client = new StubClient(new Response("   "));

        var (result, history, _) = await RunAsync(client);

        // An answer of whitespace is of no use to the user and must not be
        // remembered as if the model had said something.
        result.Success.Should().BeFalse();
        history.Should().HaveCount(1);
    }

    [TestMethod]
    public async Task RunAsync_Cancellation_IsReportedGracefully()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var client = new StubClient(new Response("Hi"))
        {
            Failure = (0, new OperationCanceledException())
        };

        var history = Conversation();

        var runner = new ChatTurnRunner(client, new StubExecutor());

        var result = await runner.RunAsync("some-model", history,
            [SomeTool()], null, new RecordingObserver(), cts.Token);

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("canceled");
        history.Should().HaveCount(1);
    }

    [TestMethod]
    public async Task RunAsync_TimeOut_IsDistinguishedFromCancellation()
    {
        var client = new StubClient(new Response("Hi"))
        {
            Failure = (0, new OperationCanceledException())
        };

        var (result, _, _) = await RunAsync(client);

        // The user has not asked to stop, so the same exception means the
        // request has run out of time instead.
        result.Error.Should().Contain("timed out");
    }

    [TestMethod]
    public async Task RunAsync_WithoutHistory_Throws()
    {
        var runner = new ChatTurnRunner(new StubClient(), new StubExecutor());

        var act = async () => await runner.RunAsync("some-model", null,
            [SomeTool()], null, new RecordingObserver(), CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentNullException>();
    }

    [TestMethod]
    public async Task RunAsync_WithoutObserver_Throws()
    {
        var runner = new ChatTurnRunner(new StubClient(), new StubExecutor());

        var act = async () => await runner.RunAsync("some-model", Conversation(),
            [SomeTool()], null, null, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentNullException>();
    }

    [TestMethod]
    public async Task RunAsync_ForwardsTheOptionsToEveryRequest()
    {
        // Arrange: a data request, then (after the budget is spent) the forced
        // final answer, so that both kinds of requests are covered.
        var responses = Enumerable.Range(0, ChatTurnRunner.MaxToolIterations)
            .Select(_ => new Response(null, [SomeCall()]))
            .Append(new Response("Done"))
            .ToArray();

        var client = new StubClient(responses);
        var options = new ChatRequestOptions(ThinkingLevel.High);

        // Act
        var (result, _, _) = await RunAsync(client, options: options);

        // Assert
        result.Success.Should().BeTrue();
        client.Options.Should().HaveCount(ChatTurnRunner.MaxToolIterations + 1)
            .And.OnlyContain(x => ReferenceEquals(x, options));
        client.OfferedTools.Last().Should().BeNull();
    }

    [TestMethod]
    public async Task RunAsync_ReportsWhatTheTurnHasCost()
    {
        // Arrange
        var client = new StubClient(
            new Response("", [SomeCall()], Usage(promptTokens: 500, generatedTokens: 20)),
            new Response("Bitcoin is up.", Usage: Usage(promptTokens: 900, generatedTokens: 60)));

        // Act
        var (result, _, _) = await RunAsync(client, options: new ChatRequestOptions(ContextWindow: 8192));

        // Assert: the size of the conversation is the one of the last request
        // together with the answer to it, whereas the generated tokens add up.
        result.Usage.Should().NotBeNull();
        result.Usage.ContextTokens.Should().Be(960);
        result.Usage.ContextWindow.Should().Be(8192);
        result.Usage.GeneratedTokens.Should().Be(80);
        result.Usage.TokensPerSecond.Should().Be(40);
        result.Usage.CutOff.Should().BeFalse();
    }

    [TestMethod]
    public async Task RunAsync_ServiceReportingNoUsage_ReportsNone()
    {
        var (result, _, _) = await RunAsync(new StubClient(new Response("Hello there")));

        result.Success.Should().BeTrue();
        result.Usage.Should().BeNull();
    }

    [TestMethod]
    public async Task RunAsync_WithoutAContextWindow_DoesNotLimitTheData()
    {
        // Arrange
        var client = new StubClient(new Response("", [SomeCall()], Usage(500)), new Response("Done"));
        var executor = new StubExecutor();

        // Act
        await RunAsync(client, executor);

        // Assert
        executor.Budgets.Should().ContainSingle().Which.IsLimited.Should().BeFalse();
    }

    [TestMethod]
    public async Task RunAsync_LimitsTheDataToWhatIsLeftOfTheContext()
    {
        // Arrange: two requests in a row, the first of which is served with a
        // considerable amount of data.
        const int window = 10000;

        var client = new StubClient(
            new Response("", [SomeCall(), SomeCall()], Usage(promptTokens: 4990, generatedTokens: 10)),
            new Response("Done"));

        var executor = new StubExecutor { Data = new string('1', 1000) };

        // Act
        await RunAsync(client, executor, options: new ChatRequestOptions(ContextWindow: window));

        // Assert: what is left is the window less the conversation so far and
        // the room reserved for the answer; the data received in the meantime
        // (estimated, as the service has not counted it yet) reduces it further.
        var room = window - ChatTurnRunner.AnswerReserve(window) - 5000;

        executor.Budgets.Select(x => x.MaxTokens).Should().Equal(room, room - 1000);
    }

    [TestMethod]
    public async Task RunAsync_ReportsHowMuchOfTheContextIsUsedWhileItGoesOn()
    {
        // Arrange
        var client = new StubClient(
            new Response("", [SomeCall(), SomeCall()], Usage(promptTokens: 1990, generatedTokens: 10)),
            new Response("Done", Usage: Usage(promptTokens: 3900, generatedTokens: 5)));
        var executor = new StubExecutor { Data = new string('1', 1000) };

        // Act
        var (result, _, observer) = await RunAsync(client, executor,
            options: new ChatRequestOptions(ContextWindow: 16384));

        // Assert: after the request of the model, after each of the results (estimated) and after the answer.
        observer.Usages.Select(x => x.ContextTokens).Should().Equal(2000, 3000, 4000, 3905);
        observer.Usages.Should().OnlyContain(x => x.ContextWindow == 16384 && x.DataLimit == DataLimit.None);
        observer.Usages[^1].Should().Be(result.Usage);
    }

    [TestMethod]
    public async Task RunAsync_ServiceWithoutFigures_ReportsNoUsage()
    {
        var (result, _, observer) = await RunAsync(new StubClient(new Response("", [SomeCall()]),
            new Response("Done")));

        result.Success.Should().BeTrue();
        observer.Usages.Should().BeEmpty();
    }

    [TestMethod]
    public async Task RunAsync_DataThatDoesNotFitOnce_IsReportedUntilTheEndOfTheTurnOnly()
    {
        // Arrange
        var client = new StubClient(new Response("", [SomeCall()], Usage(1000)),
            new Response("Done", Usage: Usage(1500)), new Response("Hello", Usage: Usage(1600)));
        var history = Conversation();
        var observer = new RecordingObserver();
        var runner = new ChatTurnRunner(client, new StubExecutor { IsLimited = true });
        var options = new ChatRequestOptions(ContextWindow: 16384);

        // Act
        var first = await runner.RunAsync("some-model", history, [SomeTool()], options, observer,
            CancellationToken.None);
        var second = await runner.RunAsync("some-model", history, [SomeTool()], options, observer,
            CancellationToken.None);

        // Assert
        observer.Usages.Select(x => x.DataLimit).Should().Equal(DataLimit.None, DataLimit.Request, DataLimit.Request,
            DataLimit.None);
        first.Usage.DataLimit.Should().Be(DataLimit.Request);
        second.Usage.DataLimit.Should().Be(DataLimit.None);
    }

    [TestMethod]
    [DataRow(4000, 0, DataLimit.Request)]
    [DataRow(4001, 0, DataLimit.Conversation)]
    [DataRow(3000, 1000, DataLimit.Request)]
    [DataRow(3000, 1001, DataLimit.Conversation)]
    public async Task RunAsync_DataThatDoesNotFit_IsReportedWithTheReason(int conversation, int firstResult,
        DataLimit expected)
    {
        // Arrange: of 10,000 tokens 2,500 are kept for the answer, and a request can have 4,000. So the conversation
        // (and what the first of two requests has brought) is the reason once it takes more than 3,500.
        conversation -= 500;
        var client = new StubClient(new Response("", firstResult > 0 ? [SomeCall(), SomeCall()] : [SomeCall()],
            Usage(conversation, generatedTokens: 0)), new Response("Done", Usage: Usage(5000)));

        // Act
        var (result, _, _) = await RunAsync(client, new StubExecutor
        {
            IsLimited = true, Data = new string('1', firstResult)
        }, options: new ChatRequestOptions(ContextWindow: 10000));

        // Assert
        result.Usage.DataLimit.Should().Be(expected);
    }

    [TestMethod]
    public async Task RunAsync_NeverGivesASingleRequestMoreThanItsShareOfTheContext()
    {
        // Arrange
        const int window = 100000;

        var client = new StubClient(new Response("", [SomeCall()], Usage(1000)), new Response("Done"));
        var executor = new StubExecutor();

        // Act
        await RunAsync(client, executor, options: new ChatRequestOptions(ContextWindow: window));

        // Assert
        executor.Budgets.Should().ContainSingle()
            .Which.MaxTokens.Should().Be((int)(window * ChatTurnRunner.MaxToolShare));
    }

    [TestMethod]
    public async Task RunAsync_ContextAlmostFull_WithholdsTheToolsAndMakesTheModelAnswer()
    {
        // Arrange: the conversation occupies nearly everything that is not
        // reserved for the answer.
        const int window = 8192;
        var occupied = window - ChatTurnRunner.AnswerReserve(window) - ChatTurnRunner.MinToolTokens + 1;

        var client = new StubClient(
            new Response("", [SomeCall()], Usage(promptTokens: occupied, generatedTokens: 0)),
            new Response("This is what I have."));

        var executor = new StubExecutor();

        // Act
        var (result, history, _) = await RunAsync(client, executor,
            options: new ChatRequestOptions(ContextWindow: window));

        // Assert
        result.Success.Should().BeTrue();
        executor.Executed.Should().BeEmpty("the data would not fit anyway");

        history[2].Role.Should().Be(ChatRoles.Tool);
        history[2].Content.Should().Be(ChatTurnRunner.ContextExhaustedNote);
        result.Usage.DataLimit.Should().Be(DataLimit.Conversation);

        client.OfferedTools.Last().Should().BeNull("the model must not be able to ask again");
    }

    [TestMethod]
    public async Task RunAsync_RoomRunningOutWithinABatch_AnswersTheRemainingRequestsWithoutServingThem()
    {
        // Arrange: there is room for the first request of the batch only.
        const int window = 8192;
        var occupied = window - ChatTurnRunner.AnswerReserve(window) - 1000;

        var client = new StubClient(
            new Response("", [SomeCall(), SomeCall()], Usage(promptTokens: occupied, generatedTokens: 0)),
            new Response("Done"));

        var executor = new StubExecutor { Data = new string('1', 900) };

        // Act
        var (result, history, observer) = await RunAsync(client, executor,
            options: new ChatRequestOptions(ContextWindow: window));

        // Assert: a model must get a reply to everything it has asked for.
        result.Success.Should().BeTrue();
        executor.Executed.Should().HaveCount(1);

        history.Where(x => x.Role == ChatRoles.Tool).Select(x => x.Content)
            .Should().Equal(executor.Data, ChatTurnRunner.ContextExhaustedNote);

        observer.ToolCallsCompleted.Select(x => x.Success).Should().Equal(true, false);
        result.Usage.DataLimit.Should().Be(DataLimit.Conversation);
    }

    [TestMethod]
    public async Task RunAsync_AnswerCutOff_IsReportedWithTheAnswer()
    {
        var client = new StubClient(new Response("Bitcoin is", Usage: Usage(8000, doneReason: "length")));

        var (result, _, _) = await RunAsync(client);

        // Whatever has been said is still an answer, but the user must be
        // able to learn that it is not a complete one.
        result.Success.Should().BeTrue();
        result.Usage.CutOff.Should().BeTrue();
    }

    [TestMethod]
    public async Task RunAsync_CutOffBeforeTheAnswer_ExplainsTheFailure()
    {
        var client = new StubClient(new Response("", Usage: Usage(8000, doneReason: "length")));

        var (result, history, _) = await RunAsync(client);

        result.Success.Should().BeFalse();
        result.Error.Should().Be(ChatTurnRunner.CutOffError);
        history.Should().HaveCount(1);
    }

    /// <summary>
    /// Builds a report of the service having loaded the given model with the given context window.
    /// </summary>
    private static RunningModelsResult Loaded(string model, long contextLength) =>
        new(true, [new RunningModel(model, 0, 0, null, contextLength)], null);

    [TestMethod]
    public async Task RunAsync_WindowLeftToTheService_LimitsTheDataToTheWindowTheModelIsLoadedWith()
    {
        // Arrange: nothing is requested of the service, which has loaded the
        // model with a small window of its own.
        const int window = 4096;

        var client = new StubClient(
            new Response("", [SomeCall()], Usage(promptTokens: 990, generatedTokens: 10)),
            new Response("", [SomeCall()], Usage(promptTokens: 1100, generatedTokens: 10)),
            new Response("Done", Usage: Usage(1200)))
        {
            Running = Loaded("some-model", window)
        };

        var executor = new StubExecutor();

        // Act
        var (result, _, _) = await RunAsync(client, executor);

        // Assert: without that the data would not be limited at all, and a
        // small window would lose it without a trace.
        executor.Budgets[0].MaxTokens.Should().Be((int)(window * ChatTurnRunner.MaxToolShare));
        executor.Budgets[1].IsLimited.Should().BeTrue();

        result.Usage.ContextWindow.Should().Be(window);
        client.RunningRequests.Should().Be(1, "asking once per turn is enough");
    }

    [TestMethod]
    public async Task RunAsync_WindowLeftToTheService_IsReportedAlsoIfNoDataIsRequested()
    {
        var client = new StubClient(new Response("Done", Usage: Usage(3000))) { Running = Loaded("some-model", 4096) };

        var (result, _, observer) = await RunAsync(client);

        // Otherwise nobody could tell how full the window is.
        result.Usage.ContextWindow.Should().Be(4096);
        observer.Usages.Should().ContainSingle().Which.ContextWindow.Should().Be(4096);
    }

    [TestMethod]
    public async Task RunAsync_NoRoomForTheData_IsReportedBeforeTheAnswer()
    {
        var client = new StubClient(new Response("", [SomeCall()], Usage(9000)), new Response("Done"));

        // Reported after the request, once it is turned down, and after the answer.
        var (_, _, observer) = await RunAsync(client, options: new ChatRequestOptions(ContextWindow: 10000));

        observer.Usages.Select(x => x.DataLimit).Should().Equal(DataLimit.None, DataLimit.Conversation,
            DataLimit.Conversation);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RunAsync_CancelledWhileTheWindowIsLookedUp_KeepsOnlyACompleteAnswer(bool requestsData)
    {
        // Arrange
        using var cts = new CancellationTokenSource();

        var client = new StubClient(new Response("Said", requestsData ? [SomeCall()] : null, Usage(500)))
        {
            OnRunningRequested = cts.Cancel
        };

        var executor = new StubExecutor();

        // Act
        var result = await new ChatTurnRunner(client, executor).RunAsync("some-model", Conversation(), [SomeTool()],
            null, new RecordingObserver(), cts.Token);

        // Assert
        result.Success.Should().Be(!requestsData);
        result.Answer.Should().Be("Said");
        executor.Budgets.Should().BeEmpty();
    }

    [TestMethod]
    public async Task RunAsync_WindowGivenExplicitly_DoesNotAskTheService()
    {
        var client = new StubClient(new Response("", [SomeCall()], Usage(500)), new Response("Done"))
        {
            Running = Loaded("some-model", 4096)
        };

        var (result, _, _) = await RunAsync(client, options: new ChatRequestOptions(ContextWindow: 16384));

        result.Success.Should().BeTrue();
        client.RunningRequests.Should().Be(0);
    }

    [TestMethod]
    public async Task RunAsync_WindowOfAnotherModel_IsNotMistakenForTheOneInUse()
    {
        var client = new StubClient(new Response("", [SomeCall()], Usage(500)), new Response("Done"))
        {
            Running = Loaded("another-model", 4096)
        };

        var executor = new StubExecutor();

        await RunAsync(client, executor);

        executor.Budgets.Should().ContainSingle().Which.IsLimited.Should().BeFalse();
    }

    [TestMethod]
    public async Task RunAsync_NonPositiveWindow_StandsForAnUnknownOne()
    {
        var client = new StubClient(new Response("", [SomeCall()], Usage(500)), new Response("Done"));
        var executor = new StubExecutor();

        var (result, _, _) = await RunAsync(client, executor, options: new ChatRequestOptions(ContextWindow: 0));

        // The client does not send such a window, so the data must not be
        // budgeted against it either.
        result.Success.Should().BeTrue();
        executor.Executed.Should().HaveCount(1);
        executor.Budgets.Should().ContainSingle().Which.IsLimited.Should().BeFalse();
    }

    [TestMethod]
    public async Task RunAsync_DoesNotCountTheReasoningAsAPartOfTheConversation()
    {
        // Arrange: the reasoning is three times as long as what is kept (the
        // request for the data), and the service reports them as one figure.
        const int window = 10000;

        var call = SomeCall();
        var keptLength = call.Name.Length + call.Arguments.GetRawText().Length;

        var client = new StubClient(
            new Response("", [call], Usage(promptTokens: 3000, generatedTokens: 4000),
                Thinking: new string('t', 3 * keptLength)),
            new Response("Done"));

        var executor = new StubExecutor();

        // Act
        await RunAsync(client, executor, options: new ChatRequestOptions(ContextWindow: window));

        // Assert: the reasoning is never sent back to the model, so it does
        // not take the room of the data: a quarter of the 4000 tokens stays.
        var room = window - ChatTurnRunner.AnswerReserve(window) - 3000 - 1000;

        executor.Budgets.Should().ContainSingle().Which.MaxTokens.Should().Be(room);
    }

    [TestMethod]
    public async Task RunAsync_ReasoningOfTheAnswer_IsNotReportedAsOccupiedContext()
    {
        var client = new StubClient(new Response("Done", Usage: Usage(promptTokens: 1000, generatedTokens: 500),
            Thinking: new string('t', 4 * "Done".Length)));

        var (result, _, _) = await RunAsync(client);

        result.Usage.ContextTokens.Should().Be(1100);
        result.Usage.GeneratedTokens.Should().Be(500, "the speed is about everything that was generated");
    }

    [TestMethod]
    public async Task RunAsync_UsageWithoutTheSizeOfTheRequest_DoesNotForgetTheConversation()
    {
        // Arrange: the second report lacks the size of the request (a service
        // is free to leave a figure out).
        const int window = 10000;

        var client = new StubClient(
            new Response("", [SomeCall()], Usage(promptTokens: 4000, generatedTokens: 10)),
            new Response("", [SomeCall()], Usage(promptTokens: 0, generatedTokens: 10)),
            new Response("Done"));

        var executor = new StubExecutor { Data = new string('1', 500) };

        // Act
        await RunAsync(client, executor, options: new ChatRequestOptions(ContextWindow: window));

        // Assert: what was known before the incomplete report stays in force.
        var room = window - ChatTurnRunner.AnswerReserve(window) - 4010;

        executor.Budgets.Select(x => x.MaxTokens).Should().Equal(room, room - 500 - 10);
    }
}
