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

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using BAnalyzer.DataStructures;

namespace BAnalyzer.Controls;

/// <summary>
/// Interaction logic for OptimizationResultWindow.xaml: shows what an optimization has found for the bots of
/// the Backtester and lets the user take it over, bot by bot or all at once.
/// </summary>
/// <remarks>
/// The window changes nothing but its model: the Backtester asks the model for the list of bots when the
/// window is closed.
/// </remarks>
public partial class OptimizationResultWindow : INotifyPropertyChanged
{
    /// <summary>
    /// What is shown, and what is to be done with it.
    /// </summary>
    private readonly OptimizationResultModel _model;

    /// <summary>
    /// Constructor.
    /// </summary>
    /// <param name="model">What to show.</param>
    /// <param name="market">The market the bots were optimized on, in words.</param>
    public OptimizationResultWindow(OptimizationResultModel model, string market)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        Header = $"Optimization result: {market}";
        InitializeComponent();

        TuningColumn.Header = _model.TuningHeader;
        TradesColumn.Header = _model.TradesHeader;
        // Without a check part there is nothing to show in its column.
        CheckColumn.Visibility = _model.IsSplit ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// The heading of the window.
    /// </summary>
    public string Header { get; }

    /// <summary>
    /// Says which part of the period the parameters were tuned on.
    /// </summary>
    public string PartsText => _model.PartsText;

    /// <summary>
    /// What to keep in mind about the results, or "null".
    /// </summary>
    public string Warning => _model.Warning != null ? "⚠ " + _model.Warning : null;

    /// <summary>
    /// "True" if there is something to keep in mind about the results.
    /// </summary>
    public bool HasWarning => _model.Warning != null;

    /// <summary>
    /// What the figures are worth, in short.
    /// </summary>
    public string Reminder => _model.IsSplit
        ? "What was found is the best of thousands of tries on the tuning part, and it is good there by luck to " +
          "a large part. The check part is the fair figure: the search has not seen it."
        : "What was found is the best of thousands of tries on the whole period, and it is good there by luck to " +
          "a large part. With no part set aside for checking, nothing here shows what it is worth.";

    /// <summary>
    /// The lines: each bot as it is and, below it, what was found for it.
    /// </summary>
    public IReadOnlyList<OptimizationLine> Lines => _model.Lines;

    /// <summary>
    /// "True" if there is a bot "Apply all" would apply.
    /// </summary>
    public bool CanApplyAll => _model.ApplyAllCount > 0;

    /// <summary>
    /// The text of the button that applies all that can be applied without a warning.
    /// </summary>
    public string ApplyAllText => CanApplyAll ? $"Apply all ({_model.ApplyAllCount})" : "Apply all";

    /// <summary>
    /// The tool-tip of the button that applies all that can be applied without a warning.
    /// </summary>
    public string ApplyAllToolTip => CanApplyAll
        ? "Replace the parameters of every bot by those found for it, except where the check part got worse (⚠); " +
          "asks first"
        : "Nothing is left to apply: what was found is applied or added already, or its check part got worse (⚠)";

    /// <summary>
    /// Brings what is shown up to date after the model was changed.
    /// </summary>
    private void Refresh()
    {
        OnPropertyChanged(nameof(Lines));
        OnPropertyChanged(nameof(CanApplyAll));
        OnPropertyChanged(nameof(ApplyAllText));
        OnPropertyChanged(nameof(ApplyAllToolTip));
    }

    /// <summary>
    /// Returns the line the given button belongs to.
    /// </summary>
    private static OptimizationLine GetLine(object sender) =>
        (sender as FrameworkElement)?.DataContext as OptimizationLine;

    /// <summary>
    /// "Apply" click handler: the found parameters replace those of the bot.
    /// </summary>
    private void Apply_OnClick(object sender, RoutedEventArgs e)
    {
        if (GetLine(sender) is { } line && _model.Apply(line.Bot))
            Refresh();
    }

    /// <summary>
    /// "Copy" click handler: a bot with the found parameters is added below the bot.
    /// </summary>
    private void Copy_OnClick(object sender, RoutedEventArgs e)
    {
        if (GetLine(sender) is { } line && _model.Copy(line.Bot))
            Refresh();
    }

    /// <summary>
    /// "Apply all" click handler: applies what can be applied without a warning, if the user means it.
    /// </summary>
    private void ApplyAll_OnClick(object sender, RoutedEventArgs e)
    {
        var count = _model.ApplyAllCount;

        if (count == 0)
            return;

        var question = (count == 1
                           ? "Replace the parameters of 1 bot by those found for it?"
                           : $"Replace the parameters of {count} bots by those found for them?") +
                       " The parameters they have now will be gone.";

        if (MessageBox.Show(this, question, "Backtester", MessageBoxButton.OKCancel, MessageBoxImage.Question,
                MessageBoxResult.Cancel) != MessageBoxResult.OK)
            return;

        _model.ApplyAll();
        Refresh();
    }

    /// <summary>
    /// Lets the user move the window by its header.
    /// </summary>
    private void Header_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragMove();

    /// <inheritdoc/>
    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>
    /// Raises the "property changed" event.
    /// </summary>
    private void OnPropertyChanged([CallerMemberName] string propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
