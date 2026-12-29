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

using BAnalyzerCore.Backtest;
using BAnalyzerCore.Bots;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Utils;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="BotCatalog"/>, of the presets and of the descriptions of their parameters.
/// </summary>
[TestClass]
public class BotCatalogTest
{
    /// <summary>
    /// A market for the bots that need nothing but the prices.
    /// </summary>
    private static readonly BotContext Context = new("Binance", "BTCUSDT", new TimeGranularity("1h", 3600), null);

    /// <summary>
    /// Returns a random walk of closing prices.
    /// </summary>
    private static double[] RandomCloses(int count, int seed = 5)
    {
        var random = new Random(seed);
        var result = new double[count];
        var price = 100.0;

        for (var i = 0; i < count; i++)
            result[i] = price *= Math.Exp(0.05 * (random.NextDouble() - 0.5));

        return result;
    }

    /// <summary>
    /// Returns the decisions of the bot with the given definition for the given prices.
    /// </summary>
    private static bool[] Decide(BotDefinition definition, double[] closes)
    {
        using var bot = BotCatalog.Find(definition).Prepare(definition, Context);
        bot.Problem.Should().BeNull();
        return bot.CreateStrategy([], null).Decide(closes);
    }

    [TestMethod]
    public void EveryPresetAndEveryParameterExplainsItself()
    {
        BotCatalog.Presets.Select(x => x.Id).Should().OnlyHaveUniqueItems().And.NotContain(string.Empty);
        BotCatalog.Presets.Select(x => x.Name).Should().OnlyHaveUniqueItems();

        foreach (var preset in BotCatalog.Presets)
        {
            // An explanation is a few sentences, not a repetition of the name.
            preset.Help.Meaning.Length.Should().BeGreaterThan(80, preset.Name);
            preset.Help.WorksWhen.Length.Should().BeGreaterThan(40, preset.Name);
            preset.Help.FailsWhen.Length.Should().BeGreaterThan(80, preset.Name);
            preset.Parameters.Select(x => x.Key).Should().OnlyHaveUniqueItems(preset.Name);
            preset.Parameters.Select(x => x.Label).Should().OnlyHaveUniqueItems(preset.Name);

            foreach (var parameter in preset.Parameters)
            {
                var name = $"{preset.Name}: {parameter.Label}";
                parameter.Key.Should().NotBeNullOrWhiteSpace(name);
                parameter.Label.Should().NotBeNullOrWhiteSpace(name);
                parameter.Help.Should().NotBeNull(name);
                parameter.Help.Meaning.Length.Should().BeGreaterThan(120, name);
                parameter.Help.HowToChoose.Length.Should().BeGreaterThan(120, name);

                if (!parameter.IsNumeric)
                    continue;

                parameter.Min.Should().BeLessThan(parameter.Max, name);
                parameter.GetProblem(null).Should().BeNull($"the default of {name} must be valid");
                parameter.Help.Typical.Should().NotBeNullOrWhiteSpace(name);
                parameter.DescribeRange().Should().NotBeEmpty(name);
            }
        }
    }

    [TestMethod]
    public void DefaultBotsAreTheStrategiesOfBefore()
    {
        var closes = RandomCloses(400);
        var strategies = BacktestStrategies.CreateStandard();

        var definitions = BotCatalog.CreateDefaultDefinitions();

        definitions.Select(BotCatalog.Describe).Should().Equal(strategies.Select(x => x.Name));

        for (var i = 0; i < definitions.Count; i++)
        {
            var preset = BotCatalog.Find(definitions[i]);
            preset.GetProblem(definitions[i]).Should().BeNull();
            Decide(definitions[i], closes).Should().Equal(strategies[i].Decide(closes), strategies[i].Name);

            using var bot = preset.Prepare(definitions[i], Context);
            bot.WarmUp.Should().Be(strategies[i].WarmUp);
            bot.AuxiliarySymbol.Should().BeNull();
        }
    }

    [TestMethod]
    public void ChangedParametersChangeTheBot()
    {
        var closes = RandomCloses(400);
        var average = new MovingAveragePreset().CreateDefinition();
        average.SetValue(MovingAveragePreset.Period.Key, "7");
        var crossover = new CrossoverPreset().CreateDefinition();
        crossover.SetValue(CrossoverPreset.ShortPeriod.Key, "5");
        crossover.SetValue(CrossoverPreset.LongPeriod.Key, "30");
        var macd = new MacdPreset().CreateDefinition();
        macd.SetValue(MacdPreset.FastPeriod.Key, "5");
        macd.SetValue(MacdPreset.SlowPeriod.Key, "13");
        macd.SetValue(MacdPreset.SignalPeriod.Key, "4");
        var bollinger = new BollingerPreset().CreateDefinition();
        bollinger.SetValue(BollingerPreset.Period.Key, "10");
        bollinger.SetValue(BollingerPreset.Width.Key, "1.5");

        BotCatalog.Describe(average).Should().Be("SMA(7)");
        BotCatalog.Describe(crossover).Should().Be("SMA(5/30) crossover");
        BotCatalog.Describe(macd).Should().Be("MACD(5,13,4)");
        BotCatalog.Describe(bollinger).Should().Be("Bollinger(10,1.5)");

        Decide(average, closes).Should().Equal(new MovingAverageStrategy(7).Decide(closes));
        Decide(crossover, closes).Should().Equal(new CrossoverStrategy(5, 30).Decide(closes));
        Decide(macd, closes).Should().Equal(new MacdStrategy(5, 13, 4).Decide(closes));
        Decide(bollinger, closes).Should().Equal(new BollingerStrategy(10, 1.5).Decide(closes));
        Decide(average, closes).Should().NotEqual(new MovingAverageStrategy(20).Decide(closes));
    }

    [TestMethod]
    public void ValuesOfParametersAreChecked()
    {
        var period = MovingAveragePreset.Period;
        var width = BollingerPreset.Width;

        period.GetProblem("20").Should().BeNull();
        period.GetProblem("2").Should().BeNull();
        period.GetProblem("500").Should().BeNull();
        period.GetProblem(null).Should().BeNull("a missing value is the default");
        period.GetProblem("1").Should().Contain("2 to 500");
        period.GetProblem("501").Should().Contain("2 to 500");
        period.GetProblem("20.5").Should().Contain("whole number");
        period.GetProblem("twenty").Should().Contain("number");
        period.GetProblem("").Should().Contain("number");
        period.GetProblem("1e2").Should().Contain("number");
        period.GetProblem("20,5").Should().Contain("number");

        width.GetProblem("2").Should().BeNull();
        width.GetProblem("0.1").Should().BeNull();
        width.GetProblem("2.5").Should().BeNull();
        width.GetProblem("2.55").Should().Contain("decimals");
        width.GetProblem("0").Should().Contain("0.1 to 10");
        width.GetProblem("-2").Should().Contain("0.1 to 10");

        NetworkPreset.Network.GetProblem(null).Should().Contain("select a network");
        NetworkPreset.Network.GetProblem(" ").Should().Contain("select a network");
        NetworkPreset.Network.GetProblem("a.rnnmodel").Should().BeNull();
        NetworkPreset.Network.DescribeRange().Should().BeEmpty();
    }

    [TestMethod]
    public void ValuesThatDoNotFitTogetherAreRefused()
    {
        var crossover = new CrossoverPreset();
        var equal = crossover.CreateDefinition();
        equal.SetValue(CrossoverPreset.ShortPeriod.Key, "50");
        var macd = new MacdPreset();
        var reversed = macd.CreateDefinition();
        reversed.SetValue(MacdPreset.FastPeriod.Key, "30");
        var outOfRange = crossover.CreateDefinition();
        outOfRange.SetValue(CrossoverPreset.LongPeriod.Key, "5000");

        crossover.GetProblem(equal).Should().Contain("short period must be smaller");
        macd.GetProblem(reversed).Should().Contain("fast period must be smaller");

        var equalAverages = macd.CreateDefinition();
        equalAverages.SetValue(MacdPreset.FastPeriod.Key, "26");
        macd.GetProblem(equalAverages).Should().Contain("fast period must be smaller");
        var closeAverages = macd.CreateDefinition();
        closeAverages.SetValue(MacdPreset.FastPeriod.Key, "25");
        macd.GetProblem(closeAverages).Should().BeNull();
        var almostEqual = crossover.CreateDefinition();
        almostEqual.SetValue(CrossoverPreset.ShortPeriod.Key, "49");
        crossover.GetProblem(almostEqual).Should().BeNull();

        // A signal line of one candle is the MACD line itself: such a bot would never hold the coin.
        MacdPreset.SignalPeriod.GetProblem("1").Should().Contain("2 to 100");
        MacdPreset.SignalPeriod.GetProblem("2").Should().BeNull();

        // Bands that the price can't leave make a bot that can't trade.
        var bollinger = new BollingerPreset();
        BollingerPreset.GetWidthLimit(5).Should().Be(2);
        BollingerPreset.GetWidthLimit(20).Should().BeApproximately(4.3589, 1e-4);

        BotDefinition Bands(string period, string width)
        {
            var result = bollinger.CreateDefinition();
            result.SetValue(BollingerPreset.Period.Key, period);
            result.SetValue(BollingerPreset.Width.Key, width);
            return result;
        }

        bollinger.GetProblem(Bands("5", "1.9")).Should().BeNull();
        bollinger.GetProblem(Bands("5", "2")).Should().Contain("never 2 or more").And.Contain("smaller width");
        bollinger.GetProblem(Bands("20", "4.3")).Should().BeNull();
        bollinger.GetProblem(Bands("20", "4.4")).Should().Contain("could never trade");
        bollinger.GetProblem(Bands("2", "1")).Should().Contain("could never trade");
        bollinger.GetProblem(Bands("2", "0.9")).Should().BeNull();
        bollinger.GetProblem(Bands("500", "10")).Should().BeNull();
        // What is wrong with a single value is said first.
        crossover.GetProblem(outOfRange).Should().Contain("Long period").And.Contain("2 to 1000");
        crossover.GetProblem(macd.CreateDefinition()).Should().Contain("not a");

        // A bot that is not valid has the name of its kind and can't be tested.
        crossover.Describe(equal).Should().Be("SMA crossover");
        crossover.Describe(null).Should().Be("SMA crossover");
        using var bot = crossover.Prepare(equal, Context);
        bot.Problem.Should().Contain("short period must be smaller");
        var create = () => bot.CreateStrategy([], null);
        create.Should().Throw<InvalidOperationException>();
    }

    [TestMethod]
    public void DefinitionsAreCopiedComparedAndStored()
    {
        var definition = new CrossoverPreset().CreateDefinition();
        definition.GetValue(CrossoverPreset.ShortPeriod.Key).Should().Be("20");
        definition.GetValue(CrossoverPreset.LongPeriod.Key).Should().Be("50");
        definition.GetValue("no such key").Should().BeNull();
        definition.GetValue(null).Should().BeNull();

        var copy = definition.Clone();
        copy.IsSameAs(definition).Should().BeTrue();
        copy.SetValue(CrossoverPreset.ShortPeriod.Key, "10");
        copy.IsSameAs(definition).Should().BeFalse();
        definition.GetValue(CrossoverPreset.ShortPeriod.Key).Should().Be("20");
        definition.IsSameAs(null).Should().BeFalse();
        definition.IsSameAs(new MacdPreset().CreateDefinition()).Should().BeFalse();

        var restored = DataContractSerializationUtils.Deserialize<List<BotDefinition>>(
            DataContractSerializationUtils.Serialize(new List<BotDefinition> { definition, copy }));

        restored.Should().HaveCount(2);
        restored[0].IsSameAs(definition).Should().BeTrue();
        restored[1].IsSameAs(copy).Should().BeTrue();

        // A definition that was stored without values has the defaults.
        var bare = new BotDefinition { PresetId = "sma", Values = null };
        bare.GetValue("period").Should().BeNull();
        BotCatalog.Describe(bare).Should().Be("SMA(20)");
        bare.Clone().Values.Should().BeEmpty();
        bare.IsSameAs(new BotDefinition { PresetId = "sma" }).Should().BeTrue();
        bare.SetValue("period", "30");
        BotCatalog.Describe(bare).Should().Be("SMA(30)");
    }

    [TestMethod]
    public void CatalogOffersEveryPresetOnceAndStartsWithTheBotsThatNeedOnlyPrices()
    {
        BotCatalog.Presets.Select(x => x.Id).Should().Equal("hold", "sma", "crossover", "macd", "bollinger", "rnn");
        BotCatalog.Find("macd").Should().BeOfType<MacdPreset>();
        BotCatalog.Find("none").Should().BeNull();
        BotCatalog.Find((string)null).Should().BeNull();
        BotCatalog.Find((BotDefinition)null).Should().BeNull();
        BotCatalog.Describe(new BotDefinition { PresetId = "none" }).Should().Contain("Unknown kind of bot");
        BotCatalog.CreateDefaultDefinitions().Select(x => x.PresetId)
            .Should().Equal("hold", "sma", "crossover", "macd", "bollinger");
        BotCatalog.CreateDefaultDefinitions().Count.Should().BeLessThanOrEqualTo(BotCatalog.MaxBots);
    }

    [TestMethod]
    public void NetworkBotIsNamedByItsNetworkAndThresholdAndStoresOnlyTheNameOfTheFile()
    {
        var definition = NetworkPreset.CreateDefinition(Path.Combine("C:", "somewhere", "net.rnnmodel"), 0.6);

        definition.PresetId.Should().Be(new NetworkPreset().Id);
        definition.GetValue(NetworkPreset.Network.Key).Should().Be("net.rnnmodel");
        definition.GetValue(NetworkPreset.Threshold.Key).Should().Be("0.6");
        BotCatalog.Describe(definition).Should().Be("RNN net (P(up) > 0.60)");

        // Two networks of a market differ in the moment they were saved at, which ends the name of the file.
        const string saved = "SOLUSDT+BTCUSDT_OneHour_Binance_20261227-095029.rnnmodel";
        NetworkPreset.GetTag(saved).Should().Be("20261227-095029");
        NetworkPreset.GetTag(Path.Combine("C:", "somewhere", saved)).Should().Be("20261227-095029");
        NetworkPreset.GetTag("net.rnnmodel").Should().Be("net");
        NetworkPreset.GetTag("ends_with_.rnnmodel").Should().Be("ends_with_");
        NetworkPreset.GetTag(new string('a', 40) + ".rnnmodel").Should().Be(new string('a', 24) + "…");
        NetworkPreset.GetTag(null).Should().BeEmpty();
        NetworkPreset.GetName(saved, 0.55).Should().Be("RNN 20261227-095029 (P(up) > 0.55)");
        BotCatalog.Describe(NetworkPreset.CreateDefinition(saved, 0.7))
            .Should().NotBe(BotCatalog.Describe(NetworkPreset.CreateDefinition(saved.Replace("0950", "1050"), 0.7)));
        new NetworkPreset().CreateDefinition().GetValue(NetworkPreset.Threshold.Key).Should().Be("0.55");

        using var withoutFolder = new NetworkPreset().Prepare(definition, Context);
        withoutFolder.Problem.Should().Contain("folder");
        using var context = Context with { ModelsFolder = Path.GetTempPath() };
        using var missing = new NetworkPreset().Prepare(definition, context);
        missing.Problem.Should().Contain("could not be loaded");
    }

    /// <summary>
    /// Something that knows whether it was released.
    /// </summary>
    private sealed class Resource : IDisposable
    {
        public int Released { get; private set; }
        public void Dispose() => Released++;
    }

    [TestMethod]
    public void WhatBotsShareIsCreatedOnceAndReleasedWithTheContext()
    {
        var created = 0;
        var context = Context with { Symbol = "ETHUSDT" };

        var first = context.Share("a", () => { created++; return new Resource(); });
        var again = context.Share("A", () => { created++; return new Resource(); });
        var other = context.Share("b", () => { created++; return new Resource(); });

        again.Should().BeSameAs(first);
        other.Should().NotBeSameAs(first);
        created.Should().Be(2);

        // A copy describes the same market and shares nothing with the original.
        var copy = context with { };
        copy.Symbol.Should().Be("ETHUSDT");
        var ofCopy = copy.Share("a", () => new Resource());
        ofCopy.Should().NotBeSameAs(first);

        // What could not be created is not remembered.
        var failing = () => context.Share<Resource>("c", () => throw new IOException("no such file"));
        failing.Should().Throw<IOException>();
        context.Share("c", () => new Resource()).Released.Should().Be(0);
        var asOtherType = () => context.Share("a", () => new MemoryStream());
        asOtherType.Should().Throw<InvalidOperationException>();

        context.Dispose();
        context.Dispose();
        first.Released.Should().Be(1);
        other.Released.Should().Be(1);
        ofCopy.Released.Should().Be(0);
        copy.Dispose();
        ofCopy.Released.Should().Be(1);
    }

    [TestMethod]
    public void NumbersAreWrittenIndependentlyOfTheCulture()
    {
        BotParameter.Format(20m, 0).Should().Be("20");
        BotParameter.Format(2.50m, 1).Should().Be("2.5");
        BotParameter.Format(0.55m, 2).Should().Be("0.55");
        BotParameter.Format(0.555m, 2).Should().Be("0.56");
        BotParameter.Format(2m, 1).Should().Be("2");
        BollingerPreset.Width.Default.Should().Be("2");
        BollingerPreset.Width.DescribeRange().Should().Be("0.1 to 10");
    }
}
