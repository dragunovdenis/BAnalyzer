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

namespace BAnalyzerCore.Prediction.Search;

/// <summary>
/// Position of a candidate in the ranking of a search.
/// </summary>
/// <param name="Id">Index of the candidate.</param>
/// <param name="Candidate">The candidate.</param>
/// <param name="Stage">How thoroughly the candidate has been examined: 1 - on some of the folds, 2 - on all the folds,
/// 3 - on all the folds with several seeds.</param>
/// <param name="Skill">Mean log-loss skill over the folds and the seeds.</param>
/// <param name="VersusBaseline">Comparison with the current settings over the folds both were trained on.</param>
public sealed record RankedCandidate(int Id, Candidate Candidate, int Stage, double Skill, PairedComparison VersusBaseline);

/// <summary>
/// Interprets the results of a search.
/// </summary>
public static class SearchRanking
{
    /// <summary>
    /// Returns the trainings (candidate, fold, seed index) of each round, as far as they are determined by the
    /// completed trainings: a round is planned only when the previous one is complete.
    /// </summary>
    internal static IReadOnlyList<(int Candidate, int Fold, int SeedIndex)[]> PlanRounds(SearchState state) =>
        Plan(state).Rounds;

    /// <summary>
    /// Returns the planned rounds (see <see cref="PlanRounds"/>), the candidates of the second round and the finalists
    /// ("null" if they are not known yet).
    /// </summary>
    private static (IReadOnlyList<(int Candidate, int Fold, int SeedIndex)[]> Rounds, int[] SecondRound, int[] Finalists) Plan(SearchState state)
    {
        var options = state.Options;
        var folds = Enumerable.Range(0, options.FoldCount).ToArray();
        var ids = Enumerable.Range(0, state.InitialCandidateCount).ToArray();
        // The first round uses the most recent period.
        var rounds = new List<(int, int, int)[]> { ids.Select(x => (x, folds[^1], 0)).ToArray() };

        if (!IsComplete(state, rounds[^1]))
            return (rounds, null, null);

        ids = WithBaseline(SelectBest(state, rounds, ids, options.SecondRoundCount));
        var secondRound = ids;
        rounds.Add(ids.SelectMany(x => folds[..^1].Select(fold => (x, fold, 0))).ToArray());

        if (!IsComplete(state, rounds[^1]) || !state.IsRefined)
            return (rounds, secondRound, null);

        var refined = Enumerable.Range(state.InitialCandidateCount, state.Candidates.Length - state.InitialCandidateCount).ToArray();
        rounds.Add(refined.SelectMany(x => folds.Select(fold => (x, fold, 0))).ToArray());

        if (!IsComplete(state, rounds[^1]))
            return (rounds, secondRound, null);

        ids = WithBaseline(SelectBest(state, rounds, [.. ids, .. refined], options.FinalistCount));
        rounds.Add(ids.SelectMany(x => folds.SelectMany(fold =>
            Enumerable.Range(1, options.SeedCount - 1).Select(seed => (x, fold, seed)))).ToArray());
        return (rounds, secondRound, ids);
    }

    /// <summary>
    /// Returns "true" if all the given trainings have been completed.
    /// </summary>
    internal static bool IsComplete(SearchState state, IEnumerable<(int Candidate, int Fold, int SeedIndex)> trainings)
    {
        var completed = state.Trials.Select(x => (x.Candidate, x.Fold, x.SeedIndex)).ToHashSet();
        return trainings.All(completed.Contains);
    }

    /// <summary>
    /// Returns the candidates to refine; the first two rounds must be complete.
    /// </summary>
    internal static int[] SelectParents(SearchState state)
    {
        // With a single fold the second round has no trainings, but it still has candidates.
        var (rounds, secondRound, _) = Plan(state);
        return SelectBest(state, rounds.Take(2), secondRound, state.Options.FinalistCount);
    }

    /// <summary>
    /// Adds the current settings, which always stay in the search.
    /// </summary>
    private static int[] WithBaseline(int[] ids) => ids.Append(0).Distinct().ToArray();

    /// <summary>
    /// Returns the given number of the best candidates (ties are resolved by index). Only the trainings of the given (completed) rounds count: otherwise the
    /// selection would change while the next round is running.
    /// </summary>
    private static int[] SelectBest(SearchState state, IEnumerable<(int, int, int)[]> rounds, int[] ids, int count)
    {
        var trainings = rounds.SelectMany(x => x).ToHashSet();
        var trials = state.Trials.Where(x => trainings.Contains((x.Candidate, x.Fold, x.SeedIndex))).ToArray();
        return ids.OrderByDescending(id => Skill(trials, id)).ThenBy(id => id).Take(count).ToArray();
    }

    /// <summary>
    /// Returns the candidates ranked from the best to the worst; those that got further in the search go first,
    /// since their scores are more reliable.
    /// </summary>
    public static IReadOnlyList<RankedCandidate> Rank(SearchState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var folds = Enumerable.Range(0, state.Options.FoldCount).ToArray();

        int Stage(int id) => !IsComplete(state, folds.Select(x => (id, x, 0))) ? 1
            : !IsComplete(state, folds.SelectMany(x => Enumerable.Range(0, state.Options.SeedCount).Select(seed => (id, x, seed)))) ? 2 : 3;

        return Enumerable.Range(0, state.Candidates.Length).Where(id => state.Trials.Any(x => x.Candidate == id))
            .Select(id => new RankedCandidate(id, state.Candidates[id], Stage(id), Skill(state.Trials, id), Compare(state, id, 0)))
            .OrderByDescending(x => x.Stage).ThenByDescending(x => x.Skill).ThenBy(x => x.Id).ToArray();
    }

    /// <summary>
    /// Returns the index of the winner or "null" if the search is not complete. The winner is the smallest net
    /// among the finalists that are within one standard error of the best one.
    /// </summary>
    public static int? FindWinner(SearchState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var (rounds, _, finalists) = Plan(state);

        if (finalists == null || !IsComplete(state, rounds[^1]))
            return null;

        var best = finalists.OrderByDescending(id => Skill(state.Trials, id)).ThenBy(id => id).First();

        return finalists.Where(id => id == best || Compare(state, best, id) is var c && c.Difference <= c.StandardError)
            .OrderBy(id => state.Candidates[id].WeightCount).ThenBy(id => state.Candidates[id].Depth)
            .ThenByDescending(id => Skill(state.Trials, id)).First();
    }

    /// <summary>
    /// Returns the mean skill of the given candidate over the folds (negative infinity if some training has diverged).
    /// </summary>
    private static double Skill(IEnumerable<TrialResult> trials, int id) =>
        trials.Where(x => x.Candidate == id).GroupBy(x => x.Fold).Select(x => x.Average(y => y.Skill))
            .DefaultIfEmpty(double.NegativeInfinity).Average();

    /// <summary>
    /// Compares two candidates over the folds and the seeds that both of them were trained with.
    /// </summary>
    internal static PairedComparison Compare(SearchState state, int first, int second)
    {
        var trials = state.Trials.Where(x => x.Candidate == first).Join(state.Trials.Where(x => x.Candidate == second),
            x => (x.Fold, x.SeedIndex), x => (x.Fold, x.SeedIndex), (x, y) => (First: x, Second: y)).ToArray();

        if (first == second || trials.Length == 0 || trials.Any(x => x.First.BlockSkills == null || x.Second.BlockSkills == null))
            return new PairedComparison(first == second ? 0 : Skill(state.Trials, first) - Skill(state.Trials, second), 0);

        var folds = trials.GroupBy(x => x.First.Fold).OrderBy(x => x.Key).ToArray();
        return PairedComparison.Create(
            folds.SelectMany(x => AverageBlocks(x.Select(y => y.First.BlockSkills))).ToArray(),
            folds.SelectMany(x => AverageBlocks(x.Select(y => y.Second.BlockSkills))).ToArray(),
            folds.Sum(x => PairedComparison.Variance(x.Select(y => y.First.Skill - y.Second.Skill).ToArray()) / x.Count())
            / (folds.Length * folds.Length));
    }

    /// <summary>
    /// Returns block-wise averages of the given arrays.
    /// </summary>
    internal static double[] AverageBlocks(IEnumerable<double[]> blocks)
    {
        var all = blocks.ToArray();
        return Enumerable.Range(0, all[0].Length).Select(i => all.Average(x => x[i])).ToArray();
    }
}
