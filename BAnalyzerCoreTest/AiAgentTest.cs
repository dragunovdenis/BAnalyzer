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
using BAnalyzer.Controllers;
using BAnalyzerCore.Ollama;
using BAnalyzerCore.TradeSim;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="AiAgent"/>.
/// </summary>
/// <remarks>
/// The agent is exercised against the fakes below, so that the tests need
/// neither an Ollama service nor an exchange to run.
/// </remarks>
[TestClass]
public class AiAgentTest
{
    /// <summary>
    /// A client whose behaviour is fully configurable from the tests.
    /// </summary>
    private sealed class StubClient : IOllamaClient
    {
        public ModelsResult ModelsResult { get; init; } = new(true, [], null);

        /// <summary>
        /// Capabilities returned for a given model name, or "null" if the
        /// model is not known.
        /// </summary>
        public Dictionary<string, ModelCaps?> Caps { get; } = new();

        /// <summary>
        /// The tool sets the client was called with, in order. A "null" entry
        /// means the tools were withheld.
        /// </summary>
        public List<IReadOnlyList<ToolDefinition>> OfferedTools { get; } = new();

        /// <summary>
        /// Snapshots of the history as of every streaming call, in order.
        /// </summary>
        public List<List<ChatMessage>> Conversations { get; } = new();

        /// <summary>
        /// The response to stream back, or "null" to block until the given
        /// cancellation token is triggered (used to simulate a turn that is
        /// terminated by the user).
        /// </summary>
        public string Answer { get; set; } = "Hello there";

        /// <summary>
        /// What the client reports the response has cost ("null" if nothing).
        /// </summary>
        public ChatUsage Usage { get; set; }

        public Task<ModelsResult> TryGetModelsAsync(CancellationToken ct) =>
            Task.FromResult(ModelsResult);

        public Task<ModelCaps?> GetModelCapsAsync(string model, CancellationToken ct) =>
            Task.FromResult(Caps.GetValueOrDefault(model));

        /// <summary>
        /// The options the client was called with, in order.
        /// </summary>
        public List<ChatRequestOptions> Options { get; } = [];

        /// <summary>
        /// The result of a transcription, or "null" to block until the given
        /// cancellation token is triggered.
        /// </summary>
        public TranscriptionResult Transcription { get; set; } = new(true, "Hello", null);

        /// <summary>
        /// The (model, audio) pairs the client was asked to transcribe, in order.
        /// </summary>
        public List<(string Model, byte[] Audio)> Transcribed { get; } = [];

        /// <summary>
        /// What the client reports as the models the service has loaded.
        /// </summary>
        public RunningModelsResult Running { get; set; } = new(true, [], null);

        public Task<RunningModelsResult> GetRunningModelsAsync(CancellationToken ct) =>
            Task.FromResult(Running);

        public async Task<TranscriptionResult> TranscribeAsync(string model, byte[] wavAudio, CancellationToken ct)
        {
            Transcribed.Add((model, wavAudio));

            if (Transcription != null)
                return Transcription;

            try
            {
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Mimics the real client, which reports rather than throws.
            }

            return new TranscriptionResult(false, string.Empty, "The request was canceled.", true);
        }

        public async IAsyncEnumerable<ChatChunk> ChatStreamAsync(string model,
            IReadOnlyList<ChatMessage> history, IReadOnlyList<ToolDefinition> tools,
            ChatRequestOptions options, [EnumeratorCancellation] CancellationToken ct)
        {
            Conversations.Add(history.ToList());
            OfferedTools.Add(tools);
            Options.Add(options);

            if (Answer == null)
            {
                // Blocks until cancelled, so that a turn can be terminated
                // mid-flight, just like a real streaming call would be.
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
                yield break;
            }

            foreach (var piece in Answer)
                yield return new ChatChunk(piece.ToString(), null, null);

            if (Usage != null)
                yield return new ChatChunk(null, null, null, Usage);

            await Task.CompletedTask;
        }

        public void Dispose() { }
    }

    /// <summary>
    /// An executor that serves every request with a fixed answer.
    /// </summary>
    private sealed class StubExecutor : IToolExecutor
    {
        public ToolDefinition Definition { get; set; } =
            new("get_candles", "Returns candles.",
                [new ToolParameter("symbol", "string", "Trading pair.")]);

        public IReadOnlyList<ToolDefinition> GetToolDefinitions() =>
            Definition == null ? [] : [Definition];

        public Task<ToolCallResult> ExecuteAsync(ToolCall call, ToolBudget budget, CancellationToken ct) =>
            Task.FromResult(new ToolCallResult($"Data for {call.Name}", $"Summary of {call.Name}", true));
    }

    /// <summary>
    /// An observer that merely records what it is told.
    /// </summary>
    private sealed class RecordingTurnObserver : IChatTurnObserver
    {
        public string Content { get; private set; } = "";

        public void OnThinking(string text) { }
        public void OnContent(string text) => Content += text;
        public void OnThinkingBreak() { }
        public void OnToolCallStarted() { }
        public void OnToolCallCompleted(string tool, string summary, bool success) { }
        public void OnUsageChanged(ChatTurnUsage usage) { }
    }

    /// <summary>
    /// An observer that records every activity it is told about, in order.
    /// </summary>
    private sealed class RecordingAgentObserver : IAiAgentObserver
    {
        public List<(AiAgentActivity Activity, string Model)> Activities { get; } = [];

        public void OnActivityChanged(AiAgentActivity activity, string model) =>
            Activities.Add((activity, model));
    }

    private const string SystemPrompt = "You are a helpful assistant.";

    /// <summary>
    /// Capabilities of a model that can request the data it needs.
    /// </summary>
    private static readonly ModelCaps ToolCaps = new(0, false, true, false, true);

    /// <summary>
    /// Builds an agent for a client that knows a single tool-capable model.
    /// </summary>
    private static AiAgent BuildAgent(StubClient client, string model = "some-model")
    {
        client.Caps[model] = ToolCaps;

        return new AiAgent(client, new StubExecutor(), SystemPrompt);
    }

    [TestMethod]
    public async Task ConnectAsync_ReturnsWhateverTheClientReports()
    {
        // Arrange
        var client = new StubClient
        {
            ModelsResult = new ModelsResult(false, [], "boom")
        };

        var observer = new RecordingAgentObserver();
        var agent = new AiAgent(client, new StubExecutor(), SystemPrompt, observer);

        // Act
        var result = await agent.ConnectAsync(CancellationToken.None);

        // Assert
        result.Available.Should().BeFalse();
        result.Error.Should().Be("boom");
        observer.Activities.Should().ContainSingle()
            .Which.Activity.Should().Be(AiAgentActivity.Connecting);
    }

    /// <summary>
    /// Builds the description of a model with the given capabilities.
    /// </summary>
    private static ModelInfo Model(string name, ModelCaps? caps) =>
        new(name, null, null, null, 0, caps);

    [TestMethod]
    public async Task ConnectAsync_SortsTheModelsByTheirRoles()
    {
        // Arrange
        var client = new StubClient
        {
            ModelsResult = new ModelsResult(true,
            [
                Model("chat", new ModelCaps(0, Thinking: true, true, false, Tools: true)),
                Model("tools-only", new ModelCaps(0, Thinking: false, true, false, Tools: true)),
                Model("thinking-only", new ModelCaps(0, Thinking: true, true, false, Tools: false)),
                Model("voice", new ModelCaps(0, false, true, false, Tools: true, Audio: true)),
                Model("both", new ModelCaps(0, true, true, false, true, Audio: true)),
                Model("unknown", null)
            ], null)
        };

        var agent = new AiAgent(client, new StubExecutor(), SystemPrompt);

        // Act
        var result = await agent.ConnectAsync(CancellationToken.None);

        // Assert
        result.Available.Should().BeTrue();
        result.ChatModels.Select(x => x.Name).Should().Equal("chat", "both");
        result.VoiceModels.Select(x => x.Name).Should().Equal("voice", "both");
    }

    [TestMethod]
    public async Task SendAsync_ForwardsTheThinkingLevel()
    {
        // Arrange
        var client = new StubClient();
        var agent = BuildAgent(client);

        // Act
        await agent.SendAsync("some-model", "Hello", new ChatRequestOptions(ThinkingLevel.Low), new RecordingTurnObserver());

        // Assert
        client.Options.Should().ContainSingle().Which.Thinking.Should().Be(ThinkingLevel.Low);
    }

    [TestMethod]
    public async Task TranscribeAsync_ReturnsTheTextAndLeavesTheHistoryAlone()
    {
        // Arrange
        var client = new StubClient { Transcription = new TranscriptionResult(true, "What about BTC?", null) };
        var observer = new RecordingAgentObserver();
        var agent = new AiAgent(client, new StubExecutor(), SystemPrompt, observer);
        byte[] audio = [1, 2, 3];

        // Act
        var result = await agent.TranscribeAsync("voice-model", audio);

        // Assert
        result.Success.Should().BeTrue();
        result.Text.Should().Be("What about BTC?");
        client.Transcribed.Should().ContainSingle().Which.Should().Be(("voice-model", audio));
        agent.History.Should().ContainSingle().Which.Role.Should().Be(ChatRoles.System);
        observer.Activities.Should().ContainSingle()
            .Which.Should().Be((AiAgentActivity.Transcribing, "voice-model"));
    }

    [TestMethod]
    public async Task TranscribeAsync_CanBeCancelled()
    {
        // Arrange
        var client = new StubClient { Transcription = null };
        var agent = new AiAgent(client, new StubExecutor(), SystemPrompt);

        // Act
        var task = agent.TranscribeAsync("voice-model", [1, 2, 3]);
        agent.Cancel();
        var result = await task.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert
        result.Success.Should().BeFalse();
        result.Cancelled.Should().BeTrue();
        agent.History.Should().ContainSingle();
    }

    [TestMethod]
    public async Task SendAsync_AppendsTheUserMessageAndRunsTheTurn()
    {
        // Arrange
        var client = new StubClient { Answer = "Hi there" };
        client.Caps["some-model"] = ToolCaps;

        var executor = new StubExecutor();
        var agentObserver = new RecordingAgentObserver();
        var agent = new AiAgent(client, executor, SystemPrompt, agentObserver);
        var turnObserver = new RecordingTurnObserver();

        // Act
        var result = await agent.SendAsync("some-model", "Hello", new ChatRequestOptions(ThinkingLevel.Medium), turnObserver);

        // Assert
        result.Success.Should().BeTrue();
        result.Answer.Should().Be("Hi there");
        result.Cancelled.Should().BeFalse();
        result.ToolsUnavailable.Should().BeFalse();
        turnObserver.Content.Should().Be("Hi there");

        agent.History.Select(x => x.Role).Should().Equal(
            ChatRoles.System, ChatRoles.User, ChatRoles.Assistant);
        agent.History[1].Content.Should().Be("Hello");

        // The tools the agent has resolved are the ones the model is offered.
        client.OfferedTools.Should().ContainSingle()
            .Which.Should().ContainSingle().Which.Should().BeSameAs(executor.Definition);

        agentObserver.Activities.Should().Equal(
            (AiAgentActivity.CheckingModelCapabilities, "some-model"),
            (AiAgentActivity.WaitingForModel, "some-model"));
    }

    [TestMethod]
    public async Task SendAsync_ReadsTheVerdictsOfTheAnswer()
    {
        // Arrange: an answer with an outlook that can be used and one that contradicts itself.
        const string answer = "BTC is weak.\nVERDICT: BTCUSDT; direction=down; confidence=-0.35; horizon=7 days\n" +
                              "VERDICT: ETHUSDT; direction=up; confidence=-0.8; horizon=7 days";
        var client = new StubClient { Answer = answer };
        client.Caps["some-model"] = ToolCaps;
        var agent = new AiAgent(client, new StubExecutor(), SystemPrompt, new RecordingAgentObserver());

        // Act
        var result = await agent.SendAsync("some-model", "Outlook?", new ChatRequestOptions(ThinkingLevel.Medium),
            new RecordingTurnObserver());

        // Assert: the answer is kept as the model gave it, also in the history; the verdicts come with it.
        result.Answer.Should().Be(answer);
        agent.History[^1].Content.Should().Be(answer);
        result.Verdicts.Answer.Should().Be("BTC is weak.");
        result.Verdicts.Verdicts.Should().ContainSingle().Which.Describe().Should()
            .Be("BTCUSDT over 7 days: down, confidence -0.35");
        result.Verdicts.Lines.Should().HaveCount(2);
        result.Verdicts.Lines[1].Problem.Should().StartWith("It contradicts itself");
    }

    [TestMethod]
    public async Task SendAsync_AnswerWithoutAnOutlookHasNoVerdicts_AndATurnWithoutAnAnswerHasNoReading()
    {
        // Arrange
        var answering = new StubClient { Answer = "The spread is 0.01 USDT." };
        answering.Caps["some-model"] = ToolCaps;
        var withoutTools = new StubClient { Answer = "Never asked" };
        withoutTools.Caps["some-model"] = ToolCaps with { Tools = false };

        // Act
        var answered = await new AiAgent(answering, new StubExecutor(), SystemPrompt, new RecordingAgentObserver())
            .SendAsync("some-model", "Spread?", null, new RecordingTurnObserver());
        var refused = await new AiAgent(withoutTools, new StubExecutor(), SystemPrompt, new RecordingAgentObserver())
            .SendAsync("some-model", "Spread?", null, new RecordingTurnObserver());

        // Assert
        answered.Verdicts.Lines.Should().BeEmpty();
        answered.Verdicts.Answer.Should().Be("The spread is 0.01 USDT.");
        refused.Success.Should().BeFalse();
        refused.Verdicts.Should().BeNull();
    }

    [TestMethod]
    public async Task SendAsync_ModelWithoutToolsCapability_ReportsItAndLeavesTheHistoryAlone()
    {
        // Arrange
        var client = new StubClient();
        client.Caps["no-tools-model"] = new ModelCaps(0, false, true, false, false);

        var agent = new AiAgent(client, new StubExecutor(), SystemPrompt);

        // Act
        var result = await agent.SendAsync("no-tools-model", "Hello", new ChatRequestOptions(ThinkingLevel.Medium), new RecordingTurnObserver());

        // Assert
        result.ToolsUnavailable.Should().BeTrue();
        result.Success.Should().BeFalse();
        client.Conversations.Should().BeEmpty();
        agent.History.Should().ContainSingle();
    }

    [TestMethod]
    public async Task SendAsync_ExecutorWithoutADefinition_ReportsTheToolsAsUnavailable()
    {
        // Arrange
        var client = new StubClient();
        client.Caps["some-model"] = ToolCaps;

        // The model is perfectly capable, but there is nothing to offer it.
        var agent = new AiAgent(client, new StubExecutor { Definition = null }, SystemPrompt);

        // Act
        var result = await agent.SendAsync("some-model", "Hello", new ChatRequestOptions(ThinkingLevel.Medium), new RecordingTurnObserver());

        // Assert
        result.ToolsUnavailable.Should().BeTrue();
        client.Conversations.Should().BeEmpty();
        agent.History.Should().ContainSingle();
    }

    [TestMethod]
    public async Task SendAsync_FailedTurn_RestoresTheHistory()
    {
        // Arrange
        var client = new StubClient { Answer = "" }; // empty answer => the turn fails
        var agent = BuildAgent(client);

        // Act
        var result = await agent.SendAsync("some-model", "Hello", new ChatRequestOptions(ThinkingLevel.Medium), new RecordingTurnObserver());

        // Assert
        result.Success.Should().BeFalse();
        result.Cancelled.Should().BeFalse();
        result.Verdicts.Should().BeNull("a turn without an answer has nothing to read");

        // The user message is kept (ChatTurnRunner only rolls back what a
        // failed turn itself produced), so the user can still see what was
        // asked and retry.
        agent.History.Select(x => x.Role).Should().Equal(ChatRoles.System, ChatRoles.User);
    }

    [TestMethod]
    public async Task Cancel_TerminatesTheInProgressTurn()
    {
        // Arrange
        var client = new StubClient { Answer = null }; // blocks until cancelled
        var agent = BuildAgent(client);

        // Act
        var sendTask = agent.SendAsync("some-model", "Hello", new ChatRequestOptions(ThinkingLevel.Medium), new RecordingTurnObserver());

        // Give the turn a chance to actually start before it is cancelled.
        while (client.Conversations.Count == 0)
            await Task.Delay(10);

        // Act
        agent.Cancel();

        var result = await sendTask;

        result.Success.Should().BeFalse();
        result.Cancelled.Should().BeTrue();
        result.Verdicts.Should().BeNull("a terminated turn has no answer to read");
    }

    [TestMethod]
    public async Task SendAsync_CancelledThroughTheGivenToken_IsNotReportedAsTerminatedByTheUser()
    {
        // Arrange
        var client = new StubClient { Answer = null }; // blocks until cancelled
        var agent = BuildAgent(client);
        using var cts = new CancellationTokenSource();

        // Act
        var sendTask = agent.SendAsync("some-model", "Hello", new ChatRequestOptions(ThinkingLevel.Medium), new RecordingTurnObserver(), cts.Token);

        while (client.Conversations.Count == 0)
            await Task.Delay(10);

        await cts.CancelAsync();

        var result = await sendTask;

        // Assert
        result.Success.Should().BeFalse();
        result.Cancelled.Should().BeFalse();
    }

    [TestMethod]
    public void Cancel_WithoutAnInProgressTurn_DoesNothing()
    {
        // Arrange
        var agent = new AiAgent(new StubClient(), new StubExecutor(), SystemPrompt);

        // Act
        var act = agent.Cancel;
        
        // Assert
        act.Should().NotThrow();
    }

    [TestMethod]
    public async Task ClearHistory_ResetsToJustTheSystemPrompt()
    {
        // Arrange
        var client = new StubClient { Answer = "Hi" };
        var agent = BuildAgent(client);

        await agent.SendAsync("some-model", "Hello", new ChatRequestOptions(ThinkingLevel.Medium), new RecordingTurnObserver());
        agent.History.Should().HaveCount(3);

        // Act
        agent.ClearHistory();

        // Assert
        agent.History.Should().ContainSingle();
        agent.History[0].Role.Should().Be(ChatRoles.System);
        agent.History[0].Content.Should().Be(SystemPrompt);
    }

    [TestMethod]
    public async Task SendAsync_ForwardsTheContextWindow()
    {
        // Arrange
        var client = new StubClient();
        var agent = BuildAgent(client);

        // Act
        await agent.SendAsync("some-model", "Hello", new ChatRequestOptions(ContextWindow: 16384),
            new RecordingTurnObserver());

        // Assert
        client.Options.Should().ContainSingle().Which.ContextWindow.Should().Be(16384);
    }

    [TestMethod]
    public async Task SendAsync_ContextWindowLargerThanTheOneOfTheModel_IsReduced()
    {
        // Arrange
        var client = new StubClient();
        var agent = BuildAgent(client);
        client.Caps["some-model"] = ToolCaps with { ContextWindow = 8192 };

        // Act
        await agent.SendAsync("some-model", "Hello", new ChatRequestOptions(ThinkingLevel.Low, 32768),
            new RecordingTurnObserver());

        // Assert: the amount of the market data is derived from the window,
        // so it must be the one the model is really run with.
        var options = client.Options.Should().ContainSingle().Subject;

        options.ContextWindow.Should().Be(8192);
        options.Thinking.Should().Be(ThinkingLevel.Low);
    }

    [TestMethod]
    public async Task SendAsync_WithoutOptions_LeavesEverythingToTheService()
    {
        // Arrange
        var client = new StubClient();
        var agent = BuildAgent(client);

        // Act
        var result = await agent.SendAsync("some-model", "Hello", null, new RecordingTurnObserver());

        // Assert
        result.Success.Should().BeTrue();

        var options = client.Options.Should().ContainSingle().Subject;

        options.ContextWindow.Should().BeNull();
        options.Thinking.Should().BeNull();
    }

    [TestMethod]
    public async Task SendAsync_ReportsWhatTheTurnHasCost()
    {
        // Arrange
        var client = new StubClient
        {
            Usage = new ChatUsage("stop", 100, 20, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.FromSeconds(2))
        };

        var agent = BuildAgent(client);

        // Act
        var result = await agent.SendAsync("some-model", "Hello", new ChatRequestOptions(ContextWindow: 4096),
            new RecordingTurnObserver());

        // Assert
        result.Usage.Should().Be(new ChatTurnUsage(120, 4096, 20, TimeSpan.FromSeconds(2), false));
    }

    [TestMethod]
    public async Task ToolsForTradingAreOnlyOfferedByTheHelperAndOnlyWhileTradingIsOn()
    {
        string[] trading = [AccountTool.ToolName, OrderTool.ToolName];
        var client = new StubClient();
        client.Caps["some-model"] = ToolCaps;
        var market = new StubToolClient([]);
        var desk = new TradingDesk(new ModelAccountFileStore(Path.GetRandomFileName()), market, "Binance",
            (_, _) => Task.FromResult(false), TimeProvider.System);
        var helper = AiHelperAgent.Create(client, market, desk: desk);
        // This is how the regular run of outlooks creates its agent.
        var regular = AiHelperAgent.Create(client, market);

        desk.BeginAnswer("some-model", "Hi", TradingMode.AskUser);
        (await Ask(helper)).Should().Contain(trading);
        (await Ask(regular)).Should().NotContain(trading).And.HaveCount(4);
        desk.EndAnswer();
        (await Ask(helper)).Should().NotContain(trading).And.HaveCount(4);

        async Task<string[]> Ask(AiAgent agent)
        {
            await agent.SendAsync("some-model", "Hi", new ChatRequestOptions(ThinkingLevel.Medium, 8192),
                new RecordingTurnObserver());
            return client.OfferedTools[^1].Select(x => x.Name).ToArray();
        }
    }
}
