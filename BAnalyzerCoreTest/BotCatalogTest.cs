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
        return LadderTest.Hold(bot.CreateSetup([], null), closes);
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
        var strategies = ReferenceStrategies.CreateStandard();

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

        var spacing = GridPreset.Spacing;
        spacing.Kind.Should().Be(BotParameterKind.Choice);
        spacing.IsNumeric.Should().BeFalse();
        spacing.GetProblem(null).Should().BeNull("a missing value is the default");
        spacing.GetProblem("geometric").Should().BeNull();
        spacing.GetProblem("Geometric").Should().Contain("select one of the choices");
        spacing.GetChoiceLabel("geometric").Should().Be("equal percentages");
        spacing.GetChoiceLabel(null).Should().Be("equal steps");
        spacing.GetChoiceLabel("unknown").Should().Be("unknown");
        var wrongDefault = () => BotParameter.Choice("k", "l", "c", [new BotChoice("a", "A")], null);
        wrongDefault.Should().Throw<ArgumentException>();

        // A note on the allowed values and a condition are additions to a parameter, not changes of it.
        GridPreset.Lower.AllowedNote.Should().Contain("above -100");
        period.AllowedNote.Should().BeNull();
        period.AppliesTo(null).Should().BeTrue();
        period.When(_ => false).AppliesTo(new BotDefinition()).Should().BeFalse();
        period.When(_ => false).Key.Should().Be(period.Key);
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
        var create = () => bot.CreateSetup([], null);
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
        BotCatalog.Presets.Select(x => x.Id).Should().Equal("hold", "sma", "crossover", "macd", "bollinger", "rsi",
            "grid", "rnn", "custom");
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

    /// <summary>
    /// Returns a definition of the given preset with the given values in place of the default ones.
    /// </summary>
    private static BotDefinition With(BotPreset preset, params (string Key, string Value)[] values)
    {
        var result = preset.CreateDefinition();

        foreach (var (key, value) in values)
            result.SetValue(key, value);

        return result;
    }

    /// <summary>
    /// Returns the bot the preset of the given definition makes of it.
    /// </summary>
    private static LadderSetup Setup(BotDefinition definition)
    {
        using var bot = BotCatalog.Find(definition).Prepare(definition, Context);
        bot.Problem.Should().BeNull(BotCatalog.Describe(definition));
        return bot.CreateSetup([], null);
    }

    /// <summary>
    /// Returns a bot of every kind that needs nothing but the prices, and of the general kind
    /// one on each of its indicators.
    /// </summary>
    private static IEnumerable<BotDefinition> BotsOnPrices()
    {
        foreach (var preset in BotCatalog.Presets.Where(x => x is not NetworkPreset and not CustomPreset))
            yield return preset.CreateDefinition();

        var custom = new CustomPreset();

        foreach (var indicator in CustomPreset.Indicator.Choices.Select(x => x.Key).Where(x => x != "network"))
            yield return With(custom, ("indicator", indicator));

        yield return With(custom, ("indicator", "rsi"), ("direction", "reversion"), ("steps", "4"), ("first", "35"),
            ("last", "20"), ("distance", "40"));
    }

    [TestMethod]
    public void EveryPresetMakesTheBotItDescribes()
    {
        foreach (var definition in BotsOnPrices())
        {
            var preset = BotCatalog.Find(definition);
            preset.GetProblem(definition).Should().BeNull(preset.Name);
            var setup = Setup(definition);

            setup.Name.Should().Be(BotCatalog.Describe(definition));
            setup.Rule.Should().NotBeNullOrWhiteSpace();
            setup.Indicator.Description.Should().NotBeNullOrWhiteSpace();
            setup.AvailableFrom.Should().BeNull();
            using var bot = preset.Prepare(definition, Context);
            bot.WarmUp.Should().Be(setup.WarmUp).And.BeGreaterThanOrEqualTo(0);
            bot.AuxiliarySymbol.Should().BeNull();
        }

        BotsOnPrices().Select(BotCatalog.Describe).Should().OnlyHaveUniqueItems();
    }

    [TestMethod]
    public void EveryIndicatorLooksAtThePastOnlyAndNeedsNoMoreHistoryThanItAsksFor()
    {
        var closes = RandomCloses(3000, seed: 21);

        foreach (var definition in BotsOnPrices())
        {
            var setup = Setup(definition);
            var indicator = setup.Indicator;
            var values = indicator.Compute(closes);
            values.Should().HaveCount(closes.Length, setup.Name);

            // No look-ahead: the values on a part of the history are those on the whole.
            foreach (var length in new[] { 1, 2, 20, 21, 50, 141, 177, 1000 })
                indicator.Compute(closes.Take(length).ToArray()).Should().Equal(values.Take(length), setup.Name);

            // With the candles it asks for before the first decision, the values from that decision on
            // are those of the whole history, as far as it matters to a level.
            foreach (var first in new[] { 1600, 2500 })
            {
                var begin = first - 1 - indicator.WarmUp;
                var shorter = indicator.Compute(closes.Skip(begin).ToArray());

                for (var i = first - 1; i < closes.Length; i++)
                    shorter[i - begin].Should().BeApproximately(values[i], 1e-3 * Math.Max(1, Math.Abs(values[i])),
                        $"{setup.Name}, candle {i}");

                double.IsNaN(shorter[first - 1 - begin]).Should().BeFalse(setup.Name);
            }
        }
    }

    [TestMethod]
    public void EveryDefinitionSurvivesItsWayThroughTheSettings()
    {
        var definitions = BotsOnPrices().Concat([NetworkPreset.CreateDefinition("a_b_20260101-000000.rnnmodel", 0.6,
            0.5)]).ToList();

        var restored = DataContractSerializationUtils.Deserialize<List<BotDefinition>>(
            DataContractSerializationUtils.Serialize(definitions));

        restored.Should().HaveCount(definitions.Count);

        for (var i = 0; i < definitions.Count; i++)
        {
            restored[i].IsSameAs(definitions[i]).Should().BeTrue();
            BotCatalog.Describe(restored[i]).Should().Be(BotCatalog.Describe(definitions[i]));
            BotCatalog.Find(restored[i]).GetProblem(restored[i]).Should().BeNull();
        }
    }

    [TestMethod]
    public void RsiAndGridRefuseValuesThatMakeNoBot()
    {
        var rsi = new RsiPreset();
        rsi.GetProblem(With(rsi, ("buy", "70"), ("sell", "30"))).Should().Contain("must be smaller");
        rsi.GetProblem(With(rsi, ("buy", "50"), ("sell", "50"))).Should().Contain("must be smaller");
        rsi.GetProblem(With(rsi, ("buy", "49.9"), ("sell", "50"))).Should().BeNull();
        rsi.GetProblem(With(rsi, ("buy", "0"))).Should().Contain("Buy below");
        rsi.GetProblem(With(rsi, ("period", "1"))).Should().Contain("2 to 200");
        rsi.Describe(With(rsi, ("period", "7"), ("buy", "25.5"), ("sell", "60"))).Should().Be("RSI(7, 25.5/60)");

        var grid = new GridPreset();
        grid.GetProblem(grid.CreateDefinition()).Should().BeNull();
        grid.Describe(grid.CreateDefinition()).Should().Be("Grid -20 % … +20 %, 10 grids");
        grid.GetProblem(With(grid, ("lower", "20"), ("upper", "20"))).Should().Contain("below the upper bound");
        grid.GetProblem(With(grid, ("lower", "30"))).Should().Contain("below the upper bound");
        grid.GetProblem(With(grid, ("lower", "-100"))).Should().Contain("Lower bound");
        grid.GetProblem(With(grid, ("lower", "-99.555"))).Should().Contain("2 decimals");
        grid.GetProblem(With(grid, ("grids", "0"))).Should().Contain("1 to 100");
        grid.GetProblem(With(grid, ("grids", "101"))).Should().Contain("1 to 100");
        grid.GetProblem(With(grid, ("spacing", "random"))).Should().Contain("select one of the choices");
        grid.GetProblem(With(grid, ("units", "price"))).Should().Contain("above 0");
        grid.GetProblem(With(grid, ("units", "price"), ("lower", "0"), ("upper", "5"))).Should().Contain("above 0");

        var prices = With(grid, ("units", "price"), ("lower", "0.00001234"), ("upper", "0.00002"), ("grids", "1"),
            ("spacing", "geometric"));
        grid.GetProblem(prices).Should().BeNull();
        grid.Describe(prices).Should().Be("Grid 0.00001234 … 0.00002, 1 grid, equal percentages");
        Setup(prices).Steps.Should().Equal(new LadderStep(0.00001234, 0.00002));
        Setup(prices).RelativeToStartPrice.Should().BeFalse();

        // Bounds that differ as they are entered but not as they are calculated with make no grid.
        foreach (var tooFine in new[]
                 {
                     With(grid, ("units", "price"), ("lower", "100000000"), ("upper", "100000000.00000001")),
                     With(grid, ("units", "price"), ("lower", "1000000"), ("upper", "1000000.00000001"),
                         ("grids", "100")),
                 })
        {
            grid.GetProblem(tooFine).Should().Contain("too close to each other");
            grid.Describe(tooFine).Should().Be("Grid");
            BotCatalog.Describe(tooFine).Should().Be("Grid");
            using var unusable = grid.Prepare(tooFine, Context);
            unusable.Problem.Should().Contain("too close to each other");
        }

        // A grid in percent is a ladder of factors of the price at the start.
        var relative = Setup(With(grid, ("lower", "-50"), ("upper", "100"), ("grids", "3")));
        relative.RelativeToStartPrice.Should().BeTrue();
        relative.Direction.Should().Be(LadderDirection.Reversion);
        relative.Indicator.Should().BeOfType<PriceIndicator>();
        relative.Steps.Select(x => x.BuyLevel).Should().Equal(0.5, 1, 1.5);
        relative.Steps.Select(x => x.SellLevel).Should().Equal(1, 1.5, 2);
    }

    [TestMethod]
    public void CustomBotHasOnlyTheParametersOfItsIndicator()
    {
        var custom = new CustomPreset();
        var onAverage = custom.CreateDefinition();
        var onRsi = With(custom, ("indicator", "rsi"));
        var onPrice = With(custom, ("indicator", "price"), ("direction", "reversion"), ("distance", "5"));

        string[] Shown(BotDefinition definition) =>
            custom.Parameters.Where(x => x.AppliesTo(definition)).Select(x => x.Key).ToArray();

        Shown(onAverage).Should().Equal("indicator", "period", "direction", "steps", "first", "distance");
        Shown(onRsi).Should().Equal("indicator", "period", "direction", "steps", "first", "distance");
        Shown(With(custom, ("indicator", "crossover"))).Should().Contain(["short", "long"]).And.NotContain("period");
        Shown(With(custom, ("indicator", "macd"))).Should().Contain(["fast", "slow", "signal"]);
        Shown(With(custom, ("indicator", "band"))).Should().Contain(["period", "width"]);
        Shown(With(custom, ("indicator", "network"))).Should().Contain("network").And.NotContain("period");
        Shown(onPrice).Should().Equal("indicator", "direction", "steps", "first", "distance", "units");
        Shown(With(custom, ("indicator", "price"), ("steps", "3"))).Should().Contain(["last", "spacing", "units"]);
        Shown(With(custom, ("steps", "3"))).Should().Contain("last").And.NotContain("spacing");

        // The number of steps counts, not the way it is written; a bot without a stored indicator has the default.
        Shown(With(custom, ("steps", "01"))).Should().NotContain("last");
        Shown(new BotDefinition { PresetId = custom.Id }).Should().Equal(Shown(onAverage));
        custom.Describe(new BotDefinition { PresetId = custom.Id }).Should().Be("Custom: price / SMA(20), buy above 0");

        // What a bot does not have is not checked and not used, whatever it holds.
        custom.GetProblem(With(custom, ("width", "999"), ("short", "x"), ("network", ""))).Should().BeNull();

        foreach (var indicator in new[] { "price", "crossover", "macd" })
            Setup(With(custom, ("indicator", indicator), ("period", "x"), ("width", "y"))).Steps.Should().HaveCount(1);

        custom.GetProblem(With(custom, ("indicator", "band"), ("width", "999"))).Should().Contain("Width");
        custom.GetProblem(With(custom, ("last", "nonsense"))).Should().BeNull();
        custom.GetProblem(With(custom, ("steps", "2"), ("last", "nonsense"))).Should().Contain("Last buy level");
        custom.GetProblem(With(custom, ("indicator", "network"))).Should().Contain("select a network");
        custom.GetProblem(With(custom, ("indicator", "none"))).Should().Contain("select one of the choices");
    }

    [TestMethod]
    public void CustomBotRefusesValuesThatMakeNoBot()
    {
        var custom = new CustomPreset();

        custom.GetProblem(With(custom, ("indicator", "crossover"), ("short", "50")))
            .Should().Contain("short period must be smaller");
        custom.GetProblem(With(custom, ("indicator", "macd"), ("fast", "26")))
            .Should().Contain("fast period must be smaller");
        // A band the price can't leave is no reason to refuse a bot whose levels may lie inside the band.
        custom.GetProblem(With(custom, ("indicator", "band"), ("period", "5"), ("width", "2"),
            ("direction", "reversion"), ("first", "0.2"), ("distance", "0.6"))).Should().BeNull();
        custom.GetProblem(With(custom, ("steps", "3"), ("first", "1"), ("last", "1"))).Should().Contain("must differ");
        custom.GetProblem(With(custom, ("direction", "reversion"))).Should().Contain("sell distance above 0");
        custom.GetProblem(With(custom, ("direction", "reversion"), ("distance", "0.00000001"))).Should().BeNull();
        custom.GetProblem(With(custom, ("distance", "-1"))).Should().Contain("Sell distance");
        custom.GetProblem(With(custom, ("steps", "51"))).Should().Contain("1 to 50");

        // Levels on the price must be prices.
        var onPrice = With(custom, ("indicator", "price"));
        custom.GetProblem(onPrice).Should().BeNull();
        custom.GetProblem(With(custom, ("indicator", "price"), ("first", "-100"))).Should().Contain("above -100");
        custom.GetProblem(With(custom, ("indicator", "price"), ("first", "5"), ("distance", "105")))
            .Should().Contain("above -100");
        custom.GetProblem(With(custom, ("indicator", "price"), ("first", "5"), ("distance", "104.9")))
            .Should().BeNull();
        custom.GetProblem(With(custom, ("indicator", "price"), ("units", "price"))).Should().Contain("above 0");
        custom.GetProblem(With(custom, ("indicator", "price"), ("units", "price"), ("first", "100"),
            ("distance", "100"))).Should().Contain("above 0");
        custom.GetProblem(With(custom, ("indicator", "price"), ("units", "price"), ("first", "100"),
            ("distance", "99"), ("steps", "2"), ("last", "150"), ("spacing", "geometric"))).Should().BeNull();
        // Levels that differ as they are entered but not as they are calculated with make no steps.
        var tooFine = With(custom, ("indicator", "price"), ("units", "price"), ("direction", "reversion"),
            ("first", "1000000000"), ("distance", "0.00000001"));
        custom.GetProblem(tooFine).Should().Contain("too close to each other");
        custom.Describe(tooFine).Should().Be("Custom");
        using (var unusable = custom.Prepare(tooFine, Context))
            unusable.Problem.Should().Contain("too close to each other");

        // For a bot that buys what fell the sell levels lie above the buy levels, which are checked.
        custom.GetProblem(With(custom, ("indicator", "price"), ("direction", "reversion"), ("first", "-99"),
            ("distance", "500"))).Should().BeNull();
    }

    [TestMethod]
    public void CustomBotWithTheSettingsOfAnotherKindIsThatKind()
    {
        var closes = RandomCloses(900, seed: 4);
        var custom = new CustomPreset();

        // As it comes, the general bot is the SMA bot.
        Decide(custom.CreateDefinition(), closes).Should().Equal(new MovingAverageStrategy(20).Decide(closes));
        custom.Describe(custom.CreateDefinition()).Should().Be("Custom: price / SMA(20), buy above 0");

        Decide(With(custom, ("indicator", "crossover"), ("short", "5"), ("long", "30")), closes)
            .Should().Equal(new CrossoverStrategy(5, 30).Decide(closes));
        Decide(With(custom, ("indicator", "macd")), closes).Should().Equal(new MacdStrategy().Decide(closes));
        Decide(With(custom, ("indicator", "band"), ("direction", "reversion"), ("distance", "1")), closes)
            .Should().Equal(new BollingerStrategy().Decide(closes));
        Decide(With(custom, ("indicator", "rsi"), ("period", "14"), ("direction", "reversion"), ("first", "40"),
            ("distance", "20")), closes).Should().Equal(LadderTest.Hold(RsiPreset.CreateSetup(14, 40, 60), closes));
        Decide(With(custom, ("indicator", "price"), ("first", "-100"), ("units", "price"), ("first", "0.0001")),
            closes).Should().OnlyContain(x => x, "a level far below the price is buy and hold");

        // A grid is the general bot on the price that buys what fell, in several steps.
        var grid = Setup(With(new GridPreset(), ("lower", "-20"), ("upper", "20"), ("grids", "4")));
        var asCustom = Setup(With(custom, ("indicator", "price"), ("direction", "reversion"), ("steps", "4"),
            ("first", "-20"), ("last", "10"), ("distance", "10")));

        asCustom.RelativeToStartPrice.Should().BeTrue();
        asCustom.Steps.Should().HaveCount(4);

        for (var i = 0; i < 4; i++)
        {
            asCustom.Steps[i].BuyLevel.Should().BeApproximately(grid.Steps[i].BuyLevel, 1e-12);
            asCustom.Steps[i].SellLevel.Should().BeApproximately(grid.Steps[i].SellLevel, 1e-12);
        }

        asCustom.Name.Should().Be("Custom: price, buy below -20 % … 10 %, sell 10 % higher, 4 steps");
        Setup(With(custom, ("indicator", "rsi"), ("period", "14"), ("direction", "reversion"), ("steps", "4"),
            ("first", "35"), ("last", "20"), ("distance", "40"))).Name
            .Should().Be("Custom: RSI(14), buy below 35 … 20, sell 40 higher, 4 steps");

        // A trend follower that sells lower than it buys.
        var patient = Setup(With(custom, ("distance", "1.5")));
        patient.Steps.Should().Equal(new LadderStep(0, -1.5));
        patient.Name.Should().Be("Custom: price / SMA(20), buy above 0, sell 1.5 lower");
        LadderTest.Hold(patient, closes).Count(x => x)
            .Should().BeGreaterThan(new MovingAverageStrategy(20).Decide(closes).Count(x => x));
    }

    [TestMethod]
    public void IndicatorsAreInTheUnitsTheirLevelsAreGivenIn()
    {
        var closes = RandomCloses(400, seed: 12);
        var average = BAnalyzerCore.TechnicalAnalysis.TechnicalIndicators.Sma(closes, 20);
        var longAverage = BAnalyzerCore.TechnicalAnalysis.TechnicalIndicators.Sma(closes, 50);
        var macd = BAnalyzerCore.TechnicalAnalysis.TechnicalIndicators.Macd(closes, 12, 26, 9);
        var bands = BAnalyzerCore.TechnicalAnalysis.TechnicalIndicators.BollingerBands(closes, 20, 2);

        var againstAverage = new PriceAgainstAverageIndicator(20).Compute(closes);
        var averages = new AveragesIndicator(20, 50).Compute(closes);
        var histogram = new MacdIndicator(12, 26, 9).Compute(closes);
        var place = new BandPositionIndicator(20, 2).Compute(closes);

        foreach (var i in new[] { 60, 199, 399 })
        {
            // Percent: 2 is "2 % above".
            againstAverage[i].Should().BeApproximately(100 * (closes[i] / average[i] - 1), 1e-9);
            averages[i].Should().BeApproximately(100 * (average[i] / longAverage[i] - 1), 1e-9);
            histogram[i].Should().BeApproximately(100 * (macd.Line[i] - macd.Signal[i]) / closes[i], 1e-12);
            // 0 at the lower band, 1 at the upper one.
            place[i].Should().BeApproximately((closes[i] - bands.Lower[i]) / (bands.Upper[i] - bands.Lower[i]), 1e-9);
        }

        Math.Abs(againstAverage[399]).Should().BeGreaterThan(0.01).And.BeLessThan(50);
        new PriceIndicator().Compute(closes).Should().Equal(closes);
        new PriceIndicator().TradesAtLevel.Should().BeTrue();
        new ProbabilityIndicator([0.1, double.NaN, 0.7], null).Compute([1, 2]).Should().Equal(double.NaN, 0.7);
    }

    [TestMethod]
    public void EveryParameterOfAnIndicatorReachesIt()
    {
        var closes = RandomCloses(600, seed: 13);
        var custom = new CustomPreset();
        var rsi = new RsiPreset();

        double[] Values(BotDefinition definition) => Setup(definition).Indicator.Compute(closes);

        Values(With(rsi, ("period", "7"))).Should().Equal(new RsiIndicator(7).Compute(closes))
            .And.NotEqual(new RsiIndicator(14).Compute(closes));
        Setup(With(rsi, ("period", "7"))).WarmUp.Should().Be(70);
        Values(With(custom, ("indicator", "rsi"), ("period", "9"))).Should().Equal(new RsiIndicator(9).Compute(closes));
        Values(With(custom, ("indicator", "sma"), ("period", "33")))
            .Should().Equal(new PriceAgainstAverageIndicator(33).Compute(closes));
        Values(With(custom, ("indicator", "crossover"), ("short", "7"), ("long", "40")))
            .Should().Equal(new AveragesIndicator(7, 40).Compute(closes));
        Values(With(custom, ("indicator", "macd"), ("fast", "5"), ("slow", "30"), ("signal", "4")))
            .Should().Equal(new MacdIndicator(5, 30, 4).Compute(closes))
            .And.NotEqual(new MacdIndicator(5, 30, 9).Compute(closes));
        Values(With(custom, ("indicator", "band"), ("period", "15"), ("width", "1.5")))
            .Should().Equal(new BandPositionIndicator(15, 1.5).Compute(closes))
            .And.NotEqual(new BandPositionIndicator(15, 2).Compute(closes));

        // The spacing of the levels of a ladder on the price.
        var ladder = With(custom, ("indicator", "price"), ("units", "price"), ("steps", "3"), ("first", "100"),
            ("last", "400"), ("distance", "10"));
        Setup(ladder).Steps.Select(x => x.BuyLevel).Should().Equal(100, 250, 400);
        ladder.SetValue("spacing", "geometric");
        Setup(ladder).Steps.Should().Equal(new LadderStep(100, 90), new LadderStep(200, 190), new LadderStep(400, 390));
        Setup(ladder).RelativeToStartPrice.Should().BeFalse();
    }

    [TestMethod]
    public void NetworkBotSellsWhereItBuysUnlessToldOtherwise()
    {
        var preset = new NetworkPreset();
        var plain = NetworkPreset.CreateDefinition("x_20260101-000000.rnnmodel", 0.6);
        var patient = NetworkPreset.CreateDefinition("x_20260101-000000.rnnmodel", 0.6, 0.5);
        // A bot that was stored before it could sell at another probability.
        var old = plain.Clone();
        old.Values.Remove(NetworkPreset.SellThreshold.Key);

        plain.GetValue(NetworkPreset.SellThreshold.Key).Should().Be("0.6");
        preset.Describe(plain).Should().Be("RNN 20260101-000000 (P(up) > 0.60)");
        preset.Describe(patient).Should().Be("RNN 20260101-000000 (buy > 0.60, sell ≤ 0.50)");
        preset.Describe(old).Should().Be(preset.Describe(plain));
        preset.GetValue(old, NetworkPreset.SellThreshold).Should().Be("0.6");
        preset.GetValue(old, NetworkPreset.Threshold).Should().Be("0.6");
        preset.GetProblem(old).Should().BeNull();

        var reversed = NetworkPreset.CreateDefinition("x.rnnmodel", 0.6, 0.7);
        preset.GetProblem(reversed).Should().Contain("can't be above");
        preset.GetProblem(NetworkPreset.CreateDefinition("x.rnnmodel", 0.6, 0)).Should().Contain("Sell at or below");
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
