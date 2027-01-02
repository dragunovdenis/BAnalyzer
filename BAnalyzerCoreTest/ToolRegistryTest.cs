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

using BAnalyzerCore.Ollama;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="ToolRegistry"/>.
/// </summary>
[TestClass]
public class ToolRegistryTest
{
    /// <summary>
    /// A tool that records the calls it was given and answers them as told.
    /// </summary>
    private sealed class StubTool(string name, Exception failure = null) : ITool
    {
        public int CallCount { get; private set; }

        public ToolDefinition Definition { get; set; } =
            new(name, $"Does {name}.", [new ToolParameter("symbol", "string", "Trading pair.")]);

        public ToolDefinition GetDefinition() => Definition;

        public Task<ToolCallResult> ExecuteAsync(ToolCall call, ToolBudget budget, CancellationToken ct)
        {
            CallCount++;

            if (failure != null)
                throw failure;

            return Task.FromResult(new ToolCallResult($"Data of {name}", $"Summary of {name}", true));
        }
    }

    private static ToolCall Call(string name) =>
        StubToolClient.Call("""{"symbol":"BTCUSDT"}""", name);

    [TestMethod]
    public void GetToolDefinitions_SkipsTheToolsThatCantBeOffered()
    {
        // Arrange
        var unavailable = new StubTool("get_order_book") { Definition = null };
        var registry = new ToolRegistry(new StubTool("get_candles"), unavailable);

        // Act / Assert
        registry.GetToolDefinitions().Select(x => x.Name).Should().Equal(["get_candles"],
            "a tool that can't be served must not be advertised to the model");
    }

    [TestMethod]
    public async Task ExecuteAsync_RoutesTheCallToTheAddressedTool()
    {
        // Arrange
        var candles = new StubTool("get_candles");
        var book = new StubTool("get_order_book");
        var registry = new ToolRegistry(candles, book);
        
        // Act
        var result = await registry.ExecuteAsync(Call("get_order_book"), ToolBudget.Unlimited, CancellationToken.None);

        // Assert
        result.Success.Should().BeTrue();
        result.Content.Should().Contain("get_order_book");

        book.CallCount.Should().Be(1);
        candles.CallCount.Should().Be(0);
    }

    [TestMethod]
    public async Task ExecuteAsync_UnknownTool_ListsTheAvailableOnes()
    {
        // Arrange
        var candles = new StubTool("get_candles");
        var book = new StubTool("get_order_book");
        var registry = new ToolRegistry(candles, book);

        // Act
        var result = await registry.ExecuteAsync(Call("get_the_future"), ToolBudget.Unlimited, CancellationToken.None);

        // Assert
        result.Success.Should().BeFalse();
        result.Content.Should().Contain("get_candles").And.Contain("get_order_book");
    }

    [TestMethod]
    public async Task ExecuteAsync_ThrowingTool_ReportsFailureInsteadOfThrowing()
    {
        // Arrange
        var registry = new ToolRegistry(new StubTool("get_candles", new InvalidOperationException("no network")));

        // Act
        var result = await registry.ExecuteAsync(Call("get_candles"), ToolBudget.Unlimited, CancellationToken.None);
        
        // Assert
        result.Success.Should().BeFalse();
        result.Content.Should().Contain("no network");
    }

    [TestMethod]
    public async Task ExecuteAsync_EmptyCall_ReportsFailure()
    {
        // Arrange
        var registry = new ToolRegistry(new StubTool("get_candles"));
        
        // Act
        var result = await registry.ExecuteAsync(null, ToolBudget.Unlimited, CancellationToken.None);
        
        // Assert
        result.Success.Should().BeFalse();
    }

    [TestMethod]
    public async Task ExecuteAsync_ResultWithinTheBudget_IsReturnedAsIs()
    {
        // Arrange
        var registry = new ToolRegistry(new StubTool("get_candles"));

        // Act
        var result = await registry.ExecuteAsync(Call("get_candles"), new ToolBudget(1000), CancellationToken.None);

        // Assert
        result.Success.Should().BeTrue();
    }

    [TestMethod]
    public async Task ExecuteAsync_ResultBeyondTheBudget_IsReplacedWithAnExplanation()
    {
        // Arrange
        var registry = new ToolRegistry(new StubTool("get_candles"));
        var budget = new ToolBudget(5);

        // Act
        var result = await registry.ExecuteAsync(Call("get_candles"), budget, CancellationToken.None);

        // Assert: a result that does not fit would silently push something
        // out of the sight of the model, so the model is told to ask for less.
        result.Success.Should().BeFalse();
        result.Content.Should().Contain("does not fit").And.Contain("5 tokens");
        result.IsLimitedByContext.Should().BeTrue();
    }

    [TestMethod]
    public void ToolBudget_ByDefault_IsNotLimited()
    {
        default(ToolBudget).IsLimited.Should().BeFalse();
        ToolBudget.Unlimited.Fits(new string('x', 1_000_000)).Should().BeTrue();
        new ToolBudget(3).Fits("abcd").Should().BeFalse();
    }
}
