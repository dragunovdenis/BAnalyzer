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

using BAnalyzer.DataStructures;
using BAnalyzerCore.Ollama;
using BAnalyzerCore.Utils;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of the choice of the context size in the AI Helper and of the display of how much of it is used.
/// </summary>
[TestClass]
public class ContextTest
{
    #region Sizes to choose from

    [TestMethod]
    [DataRow(1048576, "8K,16K,32K,64K,128K,256K,512K,1024K")]
    [DataRow(262144, "8K,16K,32K,64K,128K,256K")]
    [DataRow(65536, "8K,16K,32K,64K")]
    [DataRow(500000, "8K,16K,32K,64K,128K,256K,488.3K")]
    [DataRow(128000, "8K,16K,32K,64K,125K")]
    [DataRow(8192, "8K")]
    [DataRow(2048, "2K")]
    [DataRow(0, "8K,16K,32K,64K,128K")]
    [DataRow(-1, "8K,16K,32K,64K,128K")]
    public void SizesGoUpToWhatTheModelCanHandle(int modelTokens, string expected)
    {
        var options = ContextOption.GetFor(modelTokens);

        string.Join(",", options.SkipLast(1)).Should().Be(expected);
        options[^1].Should().Be(new ContextOption(0, "Server default"));

        if (modelTokens > 0)
            options[^2].Tokens.Should().Be(modelTokens, "all the model can handle can be chosen");
    }

    [TestMethod]
    public void HugeModelDoesNotOverflow() =>
        ContextOption.GetFor(long.MaxValue)[^2].Tokens.Should().Be(int.MaxValue);

    [TestMethod]
    [DataRow(65536, 32768, 32768)]
    [DataRow(65536, 0, 0)]
    [DataRow(65536, 262144, 65536)]
    [DataRow(262144, 128000, 65536)]
    [DataRow(262144, 100, 8192)]
    [DataRow(2048, 32768, 2048)]
    public void SizeTheModelDoesNotHaveIsReplacedByTheNextSmallerOne(int modelTokens, int wanted, int expected) =>
        ContextOption.Find(ContextOption.GetFor(modelTokens), wanted).Tokens.Should().Be(expected);

    #endregion

    #region What is remembered

    [TestMethod]
    public void SizeIsRememberedForEachModel()
    {
        var settings = new AiHelperSettings();
        settings.SetContextWindow("large", 1048576);
        settings.SetContextWindow("server", 0);

        var loaded = DataContractSerializationUtils.Deserialize<AiHelperSettings>(
            DataContractSerializationUtils.Serialize(settings));

        loaded.GetContextWindow("large").Should().Be(1048576);
        loaded.GetContextWindow("server").Should().Be(0);
        loaded.GetContextWindow("another").Should().Be(32768);
        loaded.GetContextWindow(null).Should().Be(32768);
    }

    [TestMethod]
    [DataRow("<ChatModel>used</ChatModel><ContextWindow>65536</ContextWindow>", 65536)]
    [DataRow("<ChatModel>used</ChatModel><ContextWindow>0</ContextWindow>", 0)]
    [DataRow("<ChatModel>used</ChatModel>", 32768)]
    public void SizeChosenInAnEarlierVersionIsKeptForTheModelItWasUsedWith(string members, int expected)
    {
        var settings = DataContractSerializationUtils.Deserialize<AiHelperSettings>(
            "<AiHelperSettings xmlns=\"http://schemas.datacontract.org/2004/07/BAnalyzer.DataStructures\">" +
            members + "</AiHelperSettings>");

        settings.GetContextWindow("used").Should().Be(expected);
        settings.GetContextWindow("another").Should().Be(32768);

        // Taken over once: a later choice is not overwritten by the old one.
        settings.SetContextWindow("used", 8192);
        DataContractSerializationUtils.Deserialize<AiHelperSettings>(DataContractSerializationUtils.Serialize(settings))
            .GetContextWindow("used").Should().Be(8192);
    }

    [TestMethod]
    public void SizeChosenInAnEarlierVersionWithoutAModelIsKeptForTheFirstOneSelected()
    {
        // Arrange: an earlier version has stored the model only if the user has chosen one. The size must outlive
        // a session in which no model gets selected, because the server is off.
        var settings = DataContractSerializationUtils.Deserialize<AiHelperSettings>(
            "<AiHelperSettings xmlns=\"http://schemas.datacontract.org/2004/07/BAnalyzer.DataStructures\">" +
            "<ContextWindow>65536</ContextWindow></AiHelperSettings>");
        settings.TakeOverContextWindow(null);
        settings = DataContractSerializationUtils.Deserialize<AiHelperSettings>(
            DataContractSerializationUtils.Serialize(settings));

        // Act
        settings.TakeOverContextWindow("first");
        settings.TakeOverContextWindow("second");

        // Assert
        settings.GetContextWindow("first").Should().Be(65536);
        settings.GetContextWindow("second").Should().Be(32768);
    }

    #endregion

    #region How much is used

    private const string DidNotFit = "Some of the data the model asked for did not fit into the context. ";
    private const string GettingFull = "The context is getting full. ";
    private const string CanGrow = "Choose a larger context or press \"Clear context\".";
    private const string CannotGrow = "This model can't have a larger context: press \"Clear context\", or choose a " +
                                      "model that can.";

    [TestMethod]
    [DataRow(0, 32768, 0, 0, ContextFillLevel.Normal, "empty")]
    [DataRow(12698, 32768, 38, 38, ContextFillLevel.Normal, "38 % · 12.4K of 32K tokens")]
    [DataRow(7499, 10000, 74, 74, ContextFillLevel.Normal, "74 % · 7.3K of 9.8K tokens")]
    [DataRow(7500, 10000, 75, 75, ContextFillLevel.High, "75 % · 7.3K of 9.8K tokens")]
    [DataRow(8999, 10000, 89, 89, ContextFillLevel.High, "89 % · 8.8K of 9.8K tokens")]
    [DataRow(9000, 10000, 90, 90, ContextFillLevel.Full, "90 % · 8.8K of 9.8K tokens")]
    [DataRow(65536, 32768, 200, 100, ContextFillLevel.Full, "200 % · 64K of 32K tokens")]
    [DataRow(1000000, 1048576, 95, 95, ContextFillLevel.Full, "95 % · 976.6K of 1024K tokens")]
    public void FillIsGivenInPercentAndInTokens(int used, int window, int percent, int bar, ContextFillLevel level,
        string text)
    {
        var fill = new ContextFill(used, window, CanGrow: true);

        fill.Percent.Should().Be(percent);
        fill.BarPercent.Should().Be(bar);
        fill.Level.Should().Be(level);
        fill.Text.Should().Be(text);
    }

    [TestMethod]
    [DataRow(68, DataLimit.None, ContextFillLevel.Normal)]
    [DataRow(68, DataLimit.Request, ContextFillLevel.Normal)]
    [DataRow(68, DataLimit.Conversation, ContextFillLevel.High)]
    [DataRow(95, DataLimit.Conversation, ContextFillLevel.Full)]
    public void ConversationThatLeavesNoRoomForTheDataRaisesTheLevel(int percent, DataLimit limit,
        ContextFillLevel expected) =>
        new ContextFill(percent * 100, 10000, CanGrow: true, limit).Level.Should().Be(expected);

    [TestMethod]
    [DataRow(65536, true)]
    [DataRow(131072, false)]
    [DataRow(null, true)]
    public void LargerContextIsAdvisedUnlessTheModelIsKnownToHaveNone(int? window, bool expected) =>
        ContextFill.Create(1000, window, ContextOption.GetFor(131072)).CanGrow.Should().Be(expected);

    [TestMethod]
    public void WithoutAKnownWindowOnlyTheTokensAreGiven()
    {
        var fill = new ContextFill(12698, null, CanGrow: false);

        fill.Percent.Should().BeNull();
        fill.BarPercent.Should().Be(0);
        fill.Level.Should().Be(ContextFillLevel.Normal);
        fill.Text.Should().Be("12.4K tokens");
        fill.Advice.Should().BeNull();
    }

    [TestMethod]
    [DataRow(74, true, DataLimit.None, null)]
    [DataRow(75, true, DataLimit.None, GettingFull + CanGrow)]
    [DataRow(75, false, DataLimit.None, GettingFull + CannotGrow)]
    [DataRow(90, true, DataLimit.None, "The context is almost full. " + CanGrow)]
    [DataRow(101, true, DataLimit.None, "The conversation is larger than the context. " + CanGrow)]
    [DataRow(40, true, DataLimit.Request, DidNotFit + "Choose a larger one to let the model see more.")]
    [DataRow(40, false, DataLimit.Request, DidNotFit + "This model can't have a larger one: ask for a shorter period " +
        "or longer candles, or choose a model that can.")]
    [DataRow(80, true, DataLimit.Request, DidNotFit + GettingFull + CanGrow)]
    [DataRow(68, true, DataLimit.Conversation, DidNotFit + GettingFull + CanGrow)]
    [DataRow(68, false, DataLimit.Conversation, DidNotFit + GettingFull + CannotGrow +
        " It also helps to ask for a shorter period or longer candles.")]
    public void AdviceDependsOnWhatCanBeDone(int percent, bool canGrow, DataLimit dataLimit, string expected) =>
        new ContextFill(percent * 100, 10000, canGrow, dataLimit).Advice.Should().Be(expected);

    #endregion
}
