using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LineSimulator.Model;

namespace LineSimulator.App;

internal sealed class DefinitionsPanel : ScrollViewer
{
    private readonly Workspace workspace;
    private readonly DefinitionRows variables, formulas;
    private readonly TextBlock declarations = Ui.Say("", 13, Ui.Muted);

    internal DefinitionsPanel(Workspace workspace, Func<string, string?> addBlock)
    {
        this.workspace = workspace;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        variables = new(workspace, ElementTypes.Variables, () => addBlock(ElementTypes.Variables));
        formulas = new(workspace, ElementTypes.Formulas, () => addBlock(ElementTypes.Formulas));
        AutomationProperties.SetName(variables, "Variable definitions");
        AutomationProperties.SetName(formulas, "Formula definitions");
        var legacy = new Expander
        {
            Header = "Declarations from Run settings",
            Content = declarations.With(new(4, 5, 0, 0)),
            Margin = new(0, 12, 0, 0)
        };
        Content = Ui.Stack(variables, formulas.With(new(0, 16, 0, 0)), legacy).With(new(16));
    }

    internal void Refresh()
    {
        variables.Refresh();
        formulas.Refresh();
        string text = workspace.Doc.Settings.GetValueOrDefault("declarations", Value.Blank).Text;
        declarations.Text = string.IsNullOrWhiteSpace(text) ? "No legacy variables or entity attributes are declared in Run settings." : text;
    }

    internal void FocusType(string type)
    {
        var section = type == ElementTypes.Variables ? variables : formulas;
        section.BringIntoView();
        section.FocusFirst();
    }

    private sealed class DefinitionRows : StackPanel
    {
        private readonly Workspace workspace;
        private readonly string type;
        private readonly bool isVariables;
        private readonly StackPanel rows = new();
        private readonly TextBlock status = Ui.Say("", 13, Ui.Error);
        private readonly Button add;
        private readonly Button? addSet;
        private (long Revision, string? Id, string? Value) shown;
        private TextBox? focusFirst;
        private bool readable = true;

        internal DefinitionRows(Workspace workspace, string type, Func<string?> addBlock)
        {
            (this.workspace, this.type) = (workspace, type);
            isVariables = type == ElementTypes.Variables;
            add = Ui.Button(isVariables ? "Add variable" : "Add formula",
                () => Add(new("", isVariables ? "number" : "", isVariables ? "0" : "")));
            if (!isVariables)
                addSet = Ui.Button("Add formula set", () => Add(new("", DefinitionBlocks.FormulaSet, "")));

            void Add(ModelDefinition row)
            {
                var id = Block?.Id ?? addBlock();
                if (id == null) return;
                workspace.Editor.EndMerge();
                var block = workspace.Doc.Find(id)!;
                var current = DefinitionBlocks.Read(block);
                workspace.Editor.SetValue(id, DefinitionBlocks.Field, DefinitionBlocks.Write([.. current, row]));
                workspace.Editor.EndMerge();
                rows.Children.OfType<Grid>().LastOrDefault()?.Children.OfType<TextBox>().First().Focus();
            }
            add.HorizontalAlignment = HorizontalAlignment.Left;
            Children.Add(Ui.Heading(isVariables ? "Variables" : "Formulas"));
            Children.Add(Ui.Say(isVariables
                ? "Each repeat starts with these values. Assign can change them. Use a decimal point for numbers."
                : "Each expression is calculated when its name is used. For example, NextCount = Count + 1.", 13, Ui.Muted));
            if (addSet != null)
                Children.Add(Ui.Say("Formula sets list existing formula names, one per line in index order. Use ServiceTime(Mode) to choose a member, where Mode is 1 for the first formula.", 13, Ui.Muted));
            Children.Add(rows);
            Children.Add((addSet == null ? (FrameworkElement)add : Ui.Row(add, addSet.With(new(6, 0, 0, 0)))).With(new(0, 7, 0, 0)));
            Children.Add(status.With(new(0, 4, 0, 0)));
        }

        private Element? Block => workspace.Doc.Elements.Find(e => e.Type == type);
        internal void FocusFirst()
        {
            if (focusFirst is { } name) name.Focus();
            else add.Focus();
        }

        internal void Refresh()
        {
            var block = Block;
            var model = (workspace.Editor.LoadRevision, block?.Id, block?.Choice(DefinitionBlocks.Field));
            if (shown != model)
            {
                shown = model;
                rows.Children.Clear();
                focusFirst = null;
                readable = true;
                try
                {
                    var definitions = DefinitionBlocks.Read(block);
                    if (block != null && definitions.Length > 0)
                    {
                        var head = new Grid();
                        Columns(head);
                        Cell(head, Ui.Say("Name", 12, bold: true), 0);
                        if (isVariables) Cell(head, Ui.Say("Type", 12, bold: true), 1);
                        Cell(head, Ui.Say(isVariables ? "Initial value" : "Expression or set members", 12, bold: true), 2);
                        rows.Children.Add(head.With(new(0, 6, 0, 2)));
                        for (int i = 0; i < definitions.Length; i++) AddRow(block.Id, definitions[i], i);
                    }
                }
                catch (FormatException)
                {
                    readable = false;
                }
            }
            status.Text = workspace.Problems.FirstOrDefault(problem => problem.Id != null && problem.Id == block?.Id)?
                .Faults.FirstOrDefault(fault => fault.Field == DefinitionBlocks.Field)?.Fix ?? "";
            rows.IsEnabled = add.IsEnabled = readable && !workspace.Editor.Locked;
            if (addSet != null) addSet.IsEnabled = add.IsEnabled;
        }

        private void Columns(Grid grid)
        {
            grid.ColumnDefinitions.Add(new() { Width = new(155) });
            grid.ColumnDefinitions.Add(new() { Width = new(isVariables ? 84 : 0) });
            grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        }
        private static void Cell(Grid grid, UIElement item, int column)
        {
            Grid.SetColumn(item, column);
            grid.Children.Add(item);
        }

        private void AddRow(string id, ModelDefinition row, int index)
        {
            var grid = new Grid();
            Columns(grid);
            bool isSet = !isVariables && row.Type == DefinitionBlocks.FormulaSet;
            var name = Field(isSet ? "Formula set name" : "Name", row.Name, (prior, text) => prior with { Name = text });
            focusFirst ??= name;
            Cell(grid, name, 0);
            var value = Field(isVariables ? "Initial value" : isSet ? "Ordered formula names" : "Expression",
                row.Value, (prior, text) => prior with { Value = text });
            if (isSet)
            {
                value.AcceptsReturn = true;
                value.MinLines = 2;
                value.MaxLines = 6;
                value.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                value.ToolTip = "One existing formula name per line. The first formula has index 1.";
            }
            Cell(grid, value, 2);
            if (isVariables)
            {
                var kind = new ComboBox { ItemsSource = new[] { "Number", "Text" }, SelectedIndex = row.Type == "text" ? 1 : 0 };
                AutomationProperties.SetName(kind, $"Type, row {index + 1}");
                kind.SelectionChanged += (_, _) => Change(prior => prior with { Type = kind.SelectedIndex == 1 ? "text" : "number" });
                Cell(grid, kind.With(new(0, 0, 6, 0)), 1);
            }
            var remove = Ui.Button("Remove", () =>
            {
                if (workspace.Doc.Find(id) is not { } block) return;
                var current = DefinitionBlocks.Read(block);
                workspace.Editor.EndMerge();
                workspace.Editor.SetValue(id, DefinitionBlocks.Field, DefinitionBlocks.Write([.. current.Where((_, at) => at != index)]));
                workspace.Editor.EndMerge();
            });
            AutomationProperties.SetName(remove, $"Remove row {index + 1}");
            Cell(grid, remove, 3);
            rows.Children.Add(grid.With(new(0, 2, 0, 0)));

            TextBox Field(string label, string text, Func<ModelDefinition, string, ModelDefinition> replace)
            {
                var box = new TextBox { Text = text, Padding = new(4, 2, 4, 2), IsUndoEnabled = false };
                AutomationProperties.SetName(box, $"{label}, row {index + 1}");
                box.TextChanged += (_, _) => Change(prior => replace(prior, box.Text));
                box.LostKeyboardFocus += (_, _) => workspace.Editor.EndMerge();
                return box.With(new(0, 0, 6, 0));
            }
            void Change(Func<ModelDefinition, ModelDefinition> update)
            {
                if (workspace.Editor.Locked || workspace.Doc.Find(id) is not { } block) return;
                var current = DefinitionBlocks.Read(block);
                if (index >= current.Length) return;
                current[index] = update(current[index]);
                var value = DefinitionBlocks.Write(current);
                shown = (workspace.Editor.LoadRevision, id, value.Text);
                workspace.Editor.SetValue(id, DefinitionBlocks.Field, value);
            }
        }
    }
}
