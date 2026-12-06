using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using LineSimulator.Model;

namespace LineSimulator.App;

/// Shows and edits the values of the selected element or the run settings.
public sealed class PropertiesPanel : ScrollViewer
{
    private sealed record Choice(string Code, string Label) { public override string ToString() => Label; }

    private readonly Workspace workspace;
    private readonly SimulationView view;
    private readonly Dictionary<string, Control> inputs = [];
    private readonly Dictionary<string, TextBlock> messages = [];
    private bool typing, building;
    private (ModelDoc?, string?, int?, bool) shown;

    public PropertiesPanel(Workspace workspace, SimulationView view)
    {
        (this.workspace, this.view) = (workspace, view);
        (Background, Padding, VerticalScrollBarVisibility) = (Ui.White, new(14, 10, 12, 18), ScrollBarVisibility.Auto);
    }

    /// The field with this key, if it is shown now.
    public Control? Input(string key) => inputs.GetValueOrDefault(key);
    public void FocusField(string key) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        if (Input(key) is not { } c) return;
        c.Focus();
        if (c is TextBox t) t.SelectAll();
    });

    public void Refresh()
    {
        bool locked = workspace.State == RunState.Running;
        var now = (workspace.Doc, view.Selected, view.SelectedExit, locked);
        if (now != shown && !typing)
        {
            string? focused = inputs.FirstOrDefault(i => i.Value.IsKeyboardFocusWithin).Key;
            bool same = shown.Item2 == view.Selected;
            building = true;
            Build();
            building = false;
            if (same && focused != null && Input(focused) is { } c)
            {
                c.Focus();
                if (c is TextBox t) t.CaretIndex = t.Text.Length;
            }
            ((UIElement)Content).IsEnabled = !locked;
        }
        shown = now;
        ShowFaults();
    }

    private void ShowFaults()
    {
        var faults = workspace.Problems.FirstOrDefault(p => p.Id != null && p.Id == view.Selected)?.Faults ?? [];
        foreach (var (key, message) in messages)
        {
            var fault = faults.FirstOrDefault(f => f.Field == key);
            bool wrong = fault is { Missing: false };
            string fix = fault?.Fix ?? "";
            message.Text = fault == null ? "" : fault.Missing && Input(key) is TextBox ? "Needed" : fix.StartsWith('"') ? "E" + fix[(fix.IndexOf("\": e", StringComparison.Ordinal) + 4)..] : fix;
            message.Foreground = wrong ? Ui.Error : Ui.Ink;
            message.Visibility = fault == null ? Visibility.Collapsed : Visibility.Visible;
            if (Input(key) is TextBox box)
                (box.BorderBrush, box.Background, box.BorderThickness) = wrong ? (Ui.Error, Ui.ErrorSoft, new Thickness(2)) : (Ui.Control, Ui.White, new(1));
        }
    }

    private void Build()
    {
        inputs.Clear();
        messages.Clear();
        var doc = workspace.Doc;
        var panel = new StackPanel();
        Content = panel;
        if (view.Selected == Editor.SettingsId)
        {
            panel.Children.Add(Ui.Heading("Run settings"));
            foreach (var f in ElementTypes.SettingsFields) AddField(panel, Editor.SettingsId, f, doc.Settings[f.Key]);
            panel.Children.Add(Ui.Say("The warm-up lets the empty model fill with parts before counting starts. Repeats show how much results vary.", 12, Ui.Muted).With(new(0, 10, 0, 0)));
            return;
        }
        if (doc.Find(view.Selected) is not { } e)
        {
            panel.Children.Add(Ui.Heading("Nothing selected"));
            panel.Children.Add(Ui.Say("Select an element to see and change its values.").With(new(0, 4, 0, 0)));
            return;
        }
        panel.Children.Add(Ui.Heading(e.Kind.Name));
        panel.Children.Add(Ui.Say(e.Kind.Description, 13, Ui.Muted));
        AddInput(panel, "name", "Name", TextField("name", e.Name, 200, 40, t => workspace.Editor.Rename(e.Id, t)));
        foreach (var f in e.ShownFields.Where(f => !IsBreakdown(f) && !IsChangeover(f))) AddField(panel, e.Id, f, e[f.Key]);

        AddLayout(panel, e);
        if (e.To.Length > 0) Section(panel, Ui.Say("Connections", bold: true));
        if (e.Kind.CanBeConnectedTo) AddMessage(panel, "in");
        for (int i = 0; i < e.To.Length; i++)
        {
            int exit = i;
            Choice[] targets = [new("", "Not connected"), .. doc.Elements.Where(t => t.Id != e.Id && t.Kind.CanBeConnectedTo).Select(t => new Choice(t.Id, t.DisplayName))];
            AddInput(panel, $"to{i}", e.Kind.Exits[i] == "" ? "Goes to" : $"{e.Kind.Exits[i]} goes to", Combo(targets, e.To[i] ?? "", c => workspace.Editor.Connect(e.Id, exit, c == "" ? null : c)));
        }
        if (e.Type != ElementTypes.Station) return;
        Attachment("Breakdowns", ElementTypes.Breakdown, e.Breakdowns, IsBreakdown);
        Attachment("Changeovers", ElementTypes.Changeover, e.Changeovers, IsChangeover);

        void Attachment(string label, string type, bool on, Func<Field, bool> belongs)
        {
            var check = new CheckBox { Content = label, IsChecked = on, FontWeight = FontWeights.SemiBold, VerticalContentAlignment = VerticalAlignment.Center };
            check.Click += (_, _) => { workspace.Editor.SetAttached(e.Id, type, check.IsChecked == true); if (check.IsChecked == true) FocusField(type == ElementTypes.Breakdown ? "breakdownEvery" : "changeoverEvery"); };
            inputs[type] = check;
            Section(panel, check);
            foreach (var f in e.ShownFields.Where(belongs)) AddField(panel, e.Id, f, e[f.Key]);
        }
    }
    private void AddLayout(Panel panel, Element e)
    {
        Section(panel, Ui.Say("Block layout", bold: true));
        var fit = new CheckBox { Content = "Auto-fit height to wrapped text", IsChecked = e.Layout.AutoFit, Margin = new(0, 5, 0, 3) };
        inputs["autoFit"] = fit;
        panel.Children.Add(fit);
        var bounds = ModelCanvas.BoxOf(e);
        fit.Checked += Toggle;
        fit.Unchecked += Toggle;
        void Toggle(object sender, RoutedEventArgs args)
        {
            workspace.Editor.EndMerge();
            bool auto = fit.IsChecked == true;
            workspace.Editor.SetBlockLayout(e.Id, e.Layout with
            {
                AutoFit = auto, Height = auto ? null : Math.Min(bounds.Height, BlockLayout.MaxDimension)
            });
            workspace.Editor.EndMerge();
        }
        Dimension("width", "Width (px)", bounds.Width, BlockLayout.MinWidth);
        if (!e.Layout.AutoFit) Dimension("height", "Height (px)", bounds.Height, BlockLayout.MinHeight);
        panel.Children.Add(Ui.Say("Drag the lower-right corner to size this block manually.", 12, Ui.Muted));

        void Dimension(string key, string label, double current, double min)
        {
            var box = new TextBox { Text = current.ToString(CultureInfo.CurrentCulture), Width = 80,
                HorizontalAlignment = HorizontalAlignment.Left, Padding = new(5, 3, 5, 3), IsUndoEnabled = false };
            AddInput(panel, key, label, box);
            void Commit()
            {
                if (building || view.Selected != e.Id || workspace.Doc.Find(e.Id)?.Layout != e.Layout) return;
                if (!double.TryParse(box.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out double value) ||
                    !double.IsFinite(value) || value < min || value > BlockLayout.MaxDimension)
                {
                    box.Text = current.ToString(CultureInfo.CurrentCulture);
                    view.Say($"Enter a size from {min} to {BlockLayout.MaxDimension} pixels.");
                    return;
                }
                if (value == current) return;
                workspace.Editor.EndMerge();
                workspace.Editor.SetBlockLayout(e.Id, key == "width" ? e.Layout with { Width = value } : e.Layout with { Height = value });
                workspace.Editor.EndMerge();
            }
            box.LostKeyboardFocus += (_, _) => Commit();
            box.KeyDown += (_, args) => { if (args.Key == Key.Enter) { args.Handled = true; Commit(); } };
        }
    }

    private static bool IsBreakdown(Field f) => f.Key is "breakdownEvery" or "repair";
    private static bool IsChangeover(Field f) => f.Key.StartsWith("changeover");

    private static void Section(Panel panel, UIElement title) => panel.Children.Add(new Border
        { BorderBrush = Ui.Line, BorderThickness = new(0, 1, 0, 0), Margin = new(0, 12, 0, 0), Padding = new(0, 8, 0, 0), Child = title });

    private void AddField(Panel panel, string id, Field f, Value value)
    {
        var culture = CultureInfo.CurrentCulture;
        if (f.Kind is FieldKind.Choice or FieldKind.Reference)
        {
            Choice[] choices = f.Kind == FieldKind.Choice ? [.. f.Options.Select(o => new Choice(o.Code, o.Label))]
                : [new("", "Choose"), .. workspace.Doc.Elements.Where(e => e.Type == f.ReferenceTo).Select(e => new Choice(e.Id, e.DisplayName))];
            AddInput(panel, f.Key, f.Label, Combo(choices, value.Text, c => workspace.Editor.SetValue(id, f.Key, Value.Choice(c))));
            if (f.Options.FirstOrDefault(o => o.Code == value.Text)?.Hint is { } hint) panel.Children.Add(Ui.Say(hint, 12, Ui.Muted));
            return;
        }
        bool arrivalDistribution = f.Key == "interval" && workspace.Doc.Find(id)?.Choice("arrivals") == "distribution";
        bool formula = arrivalDistribution || workspace.Doc.Find(id)?.Choice(f.Key+"Varies") == "formula";
        if (f.Kind == FieldKind.Script || formula)
        {
            var script = TextField(f.Key, value.Show(CultureInfo.InvariantCulture), 218, 32000,
                t => workspace.Editor.SetValue(id,f.Key,new(null,t,formula ? "s" : "")));
            script.AcceptsReturn = !formula && f.Key != "csvFile";
            script.MinHeight = script.AcceptsReturn ? 80 : 28;
            script.TextWrapping = TextWrapping.Wrap;
            AddInput(panel,f.Key,arrivalDistribution ? "Interarrival distribution (s)" : formula ? f.Label+" formula (s)" : f.Label,script);
            if (arrivalDistribution) return;
            if (f.Key == "resourceMembers")
            {
                var members = workspace.Doc.Elements.Where(e => e.Type == ElementTypes.Resource && e["count"].Number == 1);
                var add = Combo([new("","Append a member"), .. members.Select(e => new Choice(e.Id,$"{e.DisplayName} ({e.Id})"))],"", member => {
                    if (member.Length > 0 && !workspace.Doc.Find(id)!.MemberIds.Contains(member))
                        script.Text = (script.Text.TrimEnd() + "\n" + member).TrimStart();
                });
                add.DropDownOpened += (_,_) => add.SelectedIndex = 0;
                panel.Children.Add(add);
                return;
            }
            if (f.Key == "csvFile") return;
            if (f.Key == "declarations")
                panel.Children.Add(Ui.Say("Examples: attribute Weight number, variable Count number = 0, variable LastType text = \"\". Put each on its own line.",12,Ui.Muted));
            else
            {
                string[] names;
                try { names = ModelFormulas.Names(workspace.Doc).ToArray(); }
                catch (FormatException) { names = []; }
                var insert = Combo([new("","Insert a name"), .. names.Select(n => new Choice(n,n))],"", n => {
                    if (n.Length == 0) return;
                    script.SelectedText = n;
                    script.Focus();
                });
                insert.DropDownOpened += (_,_) => insert.SelectedIndex = 0;
                panel.Children.Add(insert);
            }
            return;
        }
        string unit = value.Unit;
        var box = TextField(f.Key, value.Show(culture), 80, 15, t => workspace.Editor.SetValue(id, f.Key, Value.Parse(t, unit, culture)));
        var row = new DockPanel { LastChildFill = true };
        row.Children.Add(box);
        if (f.Kind == FieldKind.Time)
        {
            var units = Combo([.. ElementTypes.SecondsPerUnit.Keys.Select(u => new Choice(u, u))], unit, u => workspace.Editor.SetValue(id, f.Key, Value.Parse(box.Text, u, culture)));
            (units.Width, units.Margin) = (58, new(6, 0, 0, 0));
            System.Windows.Automation.AutomationProperties.SetName(units, f.Label + ", unit");
            inputs[f.Key + " unit"] = units;
            row.Children.Add(units);
        }
        row.Children.Add(Ui.Say(f.Suffix).With(new(7, 3, 0, 0)));
        AddInput(panel, f.Key, f.Label, box, row);
    }

    private void AddInput(Panel panel, string key, string label, Control input, UIElement? row = null)
    {
        inputs[key] = input;
        System.Windows.Automation.AutomationProperties.SetName(input, label);
        panel.Children.Add(Ui.Say(label).With(new(0, 8, 0, 2)));
        panel.Children.Add(row ?? input);
        AddMessage(panel, key);
    }
    private void AddMessage(Panel panel, string key)
    {
        messages[key] = Ui.Say("", 13, bold: true);
        panel.Children.Add(messages[key]);
    }

    private TextBox TextField(string key, string text, double width, int length, Action<string> changed)
    {
        var box = new TextBox { Text = text, Width = width, MaxLength = Math.Max(length, text.Length), Padding = new(5, 3, 5, 3), HorizontalAlignment = HorizontalAlignment.Left, IsUndoEnabled = false, VerticalAlignment = VerticalAlignment.Top };
        box.TextChanged += (_, _) =>
        {
            if (building) return;
            typing = true;
            try { changed(box.Text); }
            finally { typing = false; }
        };
        box.LostKeyboardFocus += (_, _) => workspace.Editor.EndMerge();
        return box;
    }
    private ComboBox Combo(Choice[] choices, string current, Action<string> chosen)
    {
        var combo = new ComboBox { ItemsSource = choices, SelectedItem = choices.FirstOrDefault(c => c.Code == current), Padding = new(6, 3, 6, 3), VerticalAlignment = VerticalAlignment.Top };
        combo.SelectionChanged += (_, _) => { if (!building && combo.SelectedItem is Choice c) chosen(c.Code); };
        return combo;
    }
}
