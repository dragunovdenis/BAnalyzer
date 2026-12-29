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

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BAnalyzer.DataStructures;
using BAnalyzer.Utils;
using BAnalyzerCore.Bots;

namespace BAnalyzer.Controls;

/// <summary>
/// Interaction logic for BotEditorWindow.xaml: the parameters of a bot.
/// </summary>
/// <remarks>
/// The window has no layout of its own for any kind of bot: it shows, for each parameter the preset
/// describes, a label, an input that fits the kind of the value and a "?" button with the explanation.
/// </remarks>
public partial class BotEditorWindow
{
    /// <summary>
    /// A network that can be selected.
    /// </summary>
    /// <param name="FileName">The name of the file of the network: the value that is stored.</param>
    /// <param name="Label">What the list shows.</param>
    public sealed record NetworkChoice(string FileName, string Label)
    {
        /// <inheritdoc/>
        public override string ToString() => Label;
    }

    /// <summary>
    /// A choice of a parameter in its list.
    /// </summary>
    /// <param name="Key">The value that is stored.</param>
    /// <param name="Label">What the list shows.</param>
    private sealed record ChoiceItem(string Key, string Label)
    {
        /// <inheritdoc/>
        public override string ToString() => Label;
    }

    /// <summary>
    /// The preset of the edited bot.
    /// </summary>
    private readonly BotPreset _preset;

    /// <summary>
    /// What is shown of each parameter (the label, the input and the "?" button), by the key of the
    /// parameter. A parameter the bot does not have with the entered values is hidden.
    /// </summary>
    private readonly Dictionary<string, UIElement[]> _rows = new();

    /// <summary>
    /// "True" while the inputs are being built: nothing reacts to their changes yet.
    /// </summary>
    private bool _isBuilding = true;

    /// <summary>
    /// The input of each parameter, by the key of the parameter.
    /// </summary>
    private readonly Dictionary<string, Control> _inputs = new();

    /// <summary>
    /// The title of the window.
    /// </summary>
    public string Header { get; }

    /// <summary>
    /// What the bot does, in one paragraph.
    /// </summary>
    public string Summary { get; }

    /// <summary>
    /// The explanation of the kind of bot.
    /// </summary>
    public HelpTopic PresetHelp { get; }

    /// <summary>
    /// The edited definition: a copy of the given one, with the entered values after "OK".
    /// </summary>
    public BotDefinition Definition { get; }

    /// <summary>
    /// Constructor.
    /// </summary>
    /// <param name="preset">The preset of the bot.</param>
    /// <param name="definition">The definition to edit (it is copied, not changed).</param>
    /// <param name="networks">The networks that can be selected for the market that is tested.</param>
    public BotEditorWindow(BotPreset preset, BotDefinition definition, IReadOnlyList<NetworkChoice> networks)
    {
        _preset = preset ?? throw new ArgumentNullException(nameof(preset));
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(networks);

        Definition = definition.Clone();
        Header = $"{preset.Name} bot";
        Summary = preset.Help.Meaning;
        PresetHelp = BacktestHelp.ForPreset(preset);

        InitializeComponent();

        foreach (var parameter in preset.Parameters)
            AddRow(parameter, preset.GetValue(Definition, parameter), networks);

        _isBuilding = false;
        RefreshRows();

        Loaded += (_, _) => _inputs.Values.FirstOrDefault()?.Focus();
    }

    /// <summary>
    /// Adds the label, the input and the "?" button of the given parameter.
    /// </summary>
    private void AddRow(BotParameter parameter, string value, IReadOnlyList<NetworkChoice> networks)
    {
        var row = ParametersGrid.RowDefinitions.Count;
        ParametersGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var label = new TextBlock { Text = parameter.Label, Style = (Style)FindResource("LabelStyle") };
        Control input = parameter.Kind switch
        {
            BotParameterKind.Network => CreateNetworkInput(value, networks),
            BotParameterKind.Choice => CreateChoiceInput(parameter, value),
            _ => CreateNumberInput(parameter, value),
        };
        var help = new HelpButton { Topic = BacktestHelp.ForParameter(_preset, parameter) };

        input.ToolTip = !parameter.IsNumeric ? null :
            parameter.AllowedNote != null ? $"Allowed: {parameter.AllowedNote}" : $"From {parameter.DescribeRange()}";
        _inputs[parameter.Key] = input;
        _rows[parameter.Key] = [label, input, help];

        foreach (var (element, column) in new (UIElement, int)[] { (label, 0), (input, 1), (help, 2) })
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            ParametersGrid.Children.Add(element);
        }
    }

    /// <summary>
    /// Returns the input of a numeric parameter.
    /// </summary>
    private TextBox CreateNumberInput(BotParameter parameter, string value)
    {
        var result = new TextBox { Style = (Style)FindResource("InputBoxStyle"), MinWidth = 90 };
        NumericTextBoxBehavior.Attach(result, parameter.Decimals, allowNegative: parameter.Min < 0);
        result.Text = value;
        // Which parameters a bot has may depend on a number too (a bot with one step has no last level).
        result.TextChanged += (_, _) => RefreshRows();
        return result;
    }

    /// <summary>
    /// Returns the input of a parameter that is one of a few choices.
    /// </summary>
    private ComboBox CreateChoiceInput(BotParameter parameter, string value)
    {
        var result = new ComboBox { Style = (Style)FindResource("ComboBoxStyle"), Margin = new Thickness(3) };

        foreach (var choice in parameter.Choices)
            result.Items.Add(new ChoiceItem(choice.Key, choice.Label));

        // A choice this version does not know is replaced by the default one.
        result.SelectedItem = result.Items.Cast<ChoiceItem>().FirstOrDefault(x => x.Key == value) ??
                              result.Items.Cast<ChoiceItem>().First(x => x.Key == parameter.Default);
        result.SelectionChanged += (_, _) => RefreshRows();
        return result;
    }

    /// <summary>
    /// Returns a copy of the edited definition with the values the inputs hold.
    /// </summary>
    private BotDefinition ReadInputs()
    {
        var entered = Definition.Clone();

        foreach (var parameter in _preset.Parameters)
        {
            var value = ReadValue(_inputs[parameter.Key], parameter);

            // Without a network for the selected market there is nothing to choose: a new bot stays
            // without one and is refused when it is taken over.
            if (parameter.Kind != BotParameterKind.Network || value.Length > 0)
                entered.SetValue(parameter.Key, value);
        }

        var result = Definition.Clone();

        // What is entered for a parameter the bot does not have is not taken over: the input is hidden,
        // so whatever it holds was not entered for this bot.
        foreach (var parameter in _preset.Parameters.Where(x => x.AppliesTo(entered)))
            if (entered.GetValue(parameter.Key) is { } value)
                result.SetValue(parameter.Key, value);

        return result;
    }

    /// <summary>
    /// Shows the parameters the bot has with the entered values and hides the others.
    /// </summary>
    private void RefreshRows()
    {
        if (_isBuilding)
            return;

        var entered = ReadInputs();

        foreach (var parameter in _preset.Parameters)
        {
            var visibility = parameter.AppliesTo(entered) ? Visibility.Visible : Visibility.Collapsed;

            foreach (var element in _rows[parameter.Key])
                element.Visibility = visibility;
        }
    }

    /// <summary>
    /// Returns the input of a network: the list of the networks of the tested market.
    /// </summary>
    private ComboBox CreateNetworkInput(string value, IReadOnlyList<NetworkChoice> networks)
    {
        var result = new ComboBox { Style = (Style)FindResource("ComboBoxStyle"), Margin = new Thickness(3) };

        foreach (var network in networks)
            result.Items.Add(network);

        var selected = networks.FirstOrDefault(x =>
            string.Equals(x.FileName, value, StringComparison.OrdinalIgnoreCase));

        // A network of another market stays what the bot has until another one is selected,
        // and it is shown, so that it can be seen what the bot follows.
        if (selected == null && !string.IsNullOrEmpty(value))
        {
            selected = new NetworkChoice(value,
                $"{NetworkPreset.GetTag(value)} · not a network of the selected market");
            result.Items.Add(selected);
        }

        if (result.Items.Count == 0)
        {
            result.Items.Add(new NetworkChoice(string.Empty, "No network for the selected market"));
            result.IsEnabled = false;
        }

        result.SelectedItem = selected ?? result.Items[0];
        return result;
    }

    /// <summary>
    /// Returns the value the given input holds, written the way the values are stored.
    /// </summary>
    private static string ReadValue(Control input, BotParameter parameter)
    {
        if (input is ComboBox list)
            return (list.SelectedItem as NetworkChoice)?.FileName ?? (list.SelectedItem as ChoiceItem)?.Key ??
                   string.Empty;

        var text = ((TextBox)input).Text;

        // What the box accepts is a number in the notation of the user, or nothing.
        return NumericTextBoxBehavior.Parse(text) is { } number
            ? BotParameter.Format(number, Math.Max(parameter.Decimals, 10))
            : text?.Trim() ?? string.Empty;
    }

    /// <summary>
    /// "OK" click handler: takes the values over if they are valid, and says what is wrong otherwise.
    /// </summary>
    private void Ok_OnClick(object sender, RoutedEventArgs e)
    {
        var edited = ReadInputs();

        if (_preset.GetProblem(edited) is { } problem)
        {
            ProblemText.Text = "✖ " + problem;
            ProblemText.Visibility = Visibility.Visible;
            return;
        }

        foreach (var (key, value) in edited.Values)
            Definition.SetValue(key, value);

        DialogResult = true;
    }

    /// <summary>
    /// Moves the window.
    /// </summary>
    private void Header_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragMove();
}
