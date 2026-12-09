using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using LineSimulator.Model;
using Microsoft.Win32;

namespace LineSimulator.App;

/// Shows and edits the values of the selected element or the run settings.
public sealed class PropertiesPanel : ScrollViewer
{
    private sealed record Choice(string Code, string Label) { public override string ToString() => Label; }

    private readonly Workspace workspace;
    private readonly SimulationView view;
    private readonly Dictionary<string, Control> inputs = [];
    private readonly Dictionary<string, TextBlock> messages = [];
    private CollectionEntriesPanel? entries;
    private TextBlock? trip; // the calculated time of a Route that moves by distance
    private bool typing, building;
    private (ModelDoc?, string?, int?, bool, int, string?) shown;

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
        if (key == "columns") entries?.SelectFirstWrong();
        c.Focus();
        if (c is TextBox t) t.SelectAll();
    });

    public void Refresh()
    {
        bool locked = workspace.State == RunState.Running;
        var now = (workspace.Doc, view.Selected, view.SelectedExit, locked, view.SelectedGroupCount, view.SelectedNote);
        if (now != shown && !typing)
        {
            string? focused = inputs.FirstOrDefault(i => i.Value.IsKeyboardFocusWithin).Key;
            bool same = shown.Item2 == view.Selected && shown.Item6 == view.SelectedNote;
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
        if (trip != null)
            trip.Text = workspace.Doc.Find(view.Selected) is { } route && RouteBlock.Seconds(route) is { } seconds
                ? $"Takes {Value.ShowNumber(Math.Round(seconds, 6), CultureInfo.CurrentCulture)} s per trip" : "";
        var faults = workspace.Problems.FirstOrDefault(p => p.Id != null && p.Id == view.Selected)?.Faults ?? [];
        entries?.ShowFaults(faults.Where(f => f.Field == "columns"));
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
        trip = null;
        var before = entries;
        entries = null;
        var doc = workspace.Doc;
        var panel = new StackPanel();
        Content = panel;
        if (doc.FindNote(view.SelectedNote) is { } note)
        {
            panel.Children.Add(Ui.Heading("Model note"));
            var body = TextField("noteText", note.Text, 230, ModelNote.MaxTextLength, text =>
            {
                if (workspace.Doc.FindNote(note.Id) is { } current)
                    workspace.Editor.UpdateModelNote(current with { Text = text }, "text");
            });
            body.AcceptsReturn = true;
            body.TextWrapping = TextWrapping.Wrap;
            body.MinHeight = 128;
            body.MaxHeight = 380;
            body.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            AddInput(panel, "noteText", "Title and text", body);
            panel.Children.Add(Ui.Say("The first line is the title. Drag the note on the canvas to move it.", 12, Ui.Muted).With(new(0, 6, 0, 0)));
            return;
        }
        if (view.Selected == Editor.SettingsId)
        {
            panel.Children.Add(Ui.Heading("Run settings"));
            foreach (var f in ElementTypes.SettingsFields)
                AddField(panel,Editor.SettingsId,f,doc.Settings.GetValueOrDefault(f.Key,f.MissingValue ?? Value.Blank));
            panel.Children.Add(Ui.Say("The warm-up lets the empty model fill with parts before counting starts. Repeats show how much results vary.", 12, Ui.Muted).With(new(0, 10, 0, 0)));
            return;
        }
        if (doc.Find(view.Selected) is not { } e)
        {
            if (view.SelectedGroupCount > 0)
            {
                panel.Children.Add(Ui.Heading($"{view.SelectedGroupCount} blocks selected"));
                panel.Children.Add(Ui.Say("Drag a selected block to move the group. Click a single block to edit its values.").With(new(0, 4, 0, 0)));
                return;
            }
            panel.Children.Add(Ui.Heading("Nothing selected"));
            panel.Children.Add(Ui.Say("Select an element to see and change its values.").With(new(0, 4, 0, 0)));
            return;
        }
        panel.Children.Add(Ui.Heading(e.Kind.Name));
        panel.Children.Add(Ui.Say(e.Kind.Description, 13, Ui.Muted));
        if (e.Kind.Arena is { } arena) panel.Children.Add(Ui.Say($"In Arena: {arena}", 12, Ui.Muted).With(new(0, 4, 0, 0)));
        AddInput(panel, "name", "Name", TextField("name", e.Name, 200, 40, t => workspace.Editor.Rename(e.Id, t)));
        if (DefinitionBlocks.IsDefinition(e.Type))
        {
            panel.Children.Add(Ui.Button("Edit " + e.Kind.Name.ToLowerInvariant(), () => view.ShowDefinitions(e.Type)).With(new(0, 8, 0, 0)));
            AddMessage(panel, DefinitionBlocks.Field);
            return;
        }
        foreach (var f in e.ShownFields.Where(f => !IsBreakdown(f) && !IsChangeover(f)))
            if (e.Type == "collection" && f.Key == "columns") AddEntries(panel, e.Id, before);
            else AddField(panel, e.Id, f, e[f.Key]);

        AddLayout(panel, e);
        if (e.To.Length > 0) Section(panel, Ui.Say("Connections", bold: true));
        if (e.Kind.CanBeConnectedTo) AddMessage(panel, "in");
        for (int i = 0; i < e.To.Length; i++)
        {
            int exit = i;
            Choice[] targets = [new("", "Not connected"), .. doc.Elements.Where(t => t.Id != e.Id && t.Kind.CanBeConnectedTo).Select(t => new Choice(t.Id, t.DisplayName))];
            string label = e.ExitLabels.ElementAtOrDefault(i) ?? "";
            AddInput(panel, $"to{i}", label == "" ? "Goes to" : $"{label} goes to", Combo(targets, e.To[i] ?? "", c => workspace.Editor.Connect(e.Id, exit, c == "" ? null : c)));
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
    private void AddEntries(Panel panel, string id, CollectionEntriesPanel? before)
    {
        entries = before?.IsFor(id) == true ? before : new(workspace, id, Keep);
        (entries.Parent as Panel)?.Children.Remove(entries);
        panel.Children.Add(entries);
        foreach (var (key, input) in entries.Inputs) inputs[key] = input;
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

    private static bool IsBreakdown(Field f) => f.Key is "breakdownEvery" or "repair" or "breakdownEveryVaries" or "repairVaries";
    private static bool IsChangeover(Field f) => f.Key.StartsWith("changeover");

    private static void Section(Panel panel, UIElement title) => panel.Children.Add(new Border
        { BorderBrush = Ui.Line, BorderThickness = new(0, 1, 0, 0), Margin = new(0, 12, 0, 0), Padding = new(0, 8, 0, 0), Child = title });

    // Labels that depend on other choices.
    private static string LabelFor(Element? e, Field f) => (e, f.Key) switch
    {
        ({ Type: ElementTypes.Process } p, "resource") when ProcessActions.Of(p) == ProcessActions.DelayRelease => "Give back",
        ({ Type: ElementTypes.Process } p, "units") when ProcessActions.Of(p) == ProcessActions.DelayRelease => "Units given back",
        ({ } p, "priority") when ProcessActions.HighestFirst(p) => "Queue priority formula (higher goes first)",
        _ => f.Label
    };

    private void AddField(Panel panel, string id, Field f, Value value)
    {
        f = f with { Label = LabelFor(workspace.Doc.Find(id), f) };
        var culture = CultureInfo.CurrentCulture;
        if (f.Kind == FieldKind.Distribution)
        {
            bool arrival = workspace.Doc.Find(id)?.Type == ElementTypes.Create;
            var all = workspace.Doc.Distributions;
            var choices = all.Where(fit => !arrival || fit.IsValidForCreate).Select(fit => new Choice(fit.Id, fit.Name)).ToArray();
            AddReference(choices, "Choose a saved distribution", choice =>
            {
                var error = workspace.Editor.SelectDistribution(id, choice);
                if (error != null) view.Say(error);
            });
            if (all.FirstOrDefault(fit => fit.Id == value.Text) is { } fit)
            {
                panel.Children.Add(Ui.Say(DistributionCatalog.Describe(fit), 12, Ui.Muted));
                if (!arrival && fit.ServiceWarning.Length > 0) panel.Children.Add(Ui.Say(fit.ServiceWarning, 12, Ui.Error));
            }
            if (choices.Length == 0) panel.Children.Add(Ui.Say(arrival && all.Length > 0
                ? "Save a fit with a positive arrival gap in Data Analysis."
                : "Save a fit to this model from Data Analysis.", 12, Ui.Muted));
            return;
        }
        if (f.Key == "shiftSet")
        {
            AddReference(workspace.Doc.ShiftSets.Select(set => new Choice(set.Id, set.Name)).ToArray(), "Choose a shift set", SaveChoice);
            panel.Children.Add(Ui.Say("Updates Clock.Hour and Clock.Shift even when no parts arrive. Set the starting time in Run settings.", 12, Ui.Muted));
            if (workspace.Doc.ShiftSets.Count == 0) panel.Children.Add(Ui.Say("Add a shift set in the Sets tab.", 12, Ui.Muted));
            return;
        }
        if (f.Key == "shiftMember")
        {
            string? setId = workspace.Doc.Elements.FirstOrDefault(e => e.Type == ElementTypes.ShiftClock)?.Choice("shiftSet");
            var set = workspace.Doc.ShiftSets.Find(item => item.Id == setId);
            AddReference(set?.Members.Select(member => new Choice(member.Id, member.Name)).ToArray() ?? [], "Choose a shift", SaveChoice);
            if (set == null) panel.Children.Add(Ui.Say("Choose a set on the Shift Clock first.", 12, Ui.Muted));
            return;
        }
        if (f.Kind is FieldKind.Choice or FieldKind.Reference)
        {
            Choice[] choices = f.Kind == FieldKind.Choice ? [.. f.Options.Select(o => new Choice(o.Code, o.Label))]
                : [new("", f.MissingValue is { IsBlank: true } ? "None" : "Choose"),
                    .. workspace.Doc.Elements.Where(e => ElementTypes.Fits(f, e)).Select(e => new Choice(e.Id, e.DisplayName))];
            AddInput(panel, f.Key, f.Label, Combo(choices, value.Text, c => workspace.Editor.SetValue(id, f.Key, Value.Choice(c))), tip: ArenaTip(f));
            if (f.Options.FirstOrDefault(o => o.Code == value.Text)?.Hint is { } hint) panel.Children.Add(Ui.Say(hint, 12, Ui.Muted));
            return;
        }
        bool arrivalDistribution = f.Key == "interval" && workspace.Doc.Find(id)?.Choice("arrivals") == "distribution";
        bool arrivalFormula = f.Key == "interval" && workspace.Doc.Find(id)?.Choice("arrivals") == CreateArrivals.Formula;
        bool formula = arrivalDistribution || arrivalFormula || workspace.Doc.Find(id)?.Choice(f.Key+"Varies") == "formula";
        if (f.Kind == FieldKind.Script || formula)
        {
            var script = TextField(f.Key, value.Show(CultureInfo.InvariantCulture), 218, 32000,
                t => workspace.Editor.SetValue(id,f.Key,new(null,t,formula ? "s" : "")));
            script.AcceptsReturn = !formula && ModuleTable.TakesLines(f);
            script.MinHeight = script.AcceptsReturn ? 80 : 28;
            script.TextWrapping = TextWrapping.Wrap;
            if (f.Key == "csvFile")
            {
                var browse = Ui.Button("Browse…", () => BrowseOutputFile(script)).With(new(6, 0, 0, 0));
                var output = new DockPanel();
                DockPanel.SetDock(browse, Dock.Right);
                output.Children.Add(browse);
                script.Width = double.NaN;
                script.HorizontalAlignment = HorizontalAlignment.Stretch;
                output.Children.Add(script);
                AddInput(panel, f.Key, f.Label, script, output);
                return;
            }
            AddInput(panel,f.Key,arrivalDistribution ? "Interarrival distribution (s)" : arrivalFormula ? "Time between arrivals, formula (s)"
                : formula ? f.Label+" formula (s)" : f.Label,script,tip: ArenaTip(f));
            if (arrivalDistribution) return;
            if (f.Key == CreateArrivals.ScheduleField)
            {
                panel.Children.Add(Ui.Say("One period per line, for example 08:00-12:00 30 for 30 arrivals an hour, or 22:00-06:00 5. Periods that overlap add up, and there are no arrivals outside them. Every day is the same, starting from the clock time in Run settings.",12,Ui.Muted));
                return;
            }
            if (f.Key is CreateArrivals.EntityType or "batchEntityType")
            {
                panel.Children.Add(Ui.Say("Plain text, such as Rush. Formulas read it as Entity.Type.",12,Ui.Muted));
                return;
            }
            if (f.Key == "staffingSchedule")
            {
                panel.Children.Add(Ui.Say("One shift per line, for example 07:00-15:00 3 or 23:00-07:00 2. Overlaps add to always-available units. Work already underway keeps its units until it finishes.",12,Ui.Muted));
                return;
            }
            if (f.Key == "scheduleClockStart")
            {
                panel.Children.Add(Ui.Say("Leave blank for 00:00. The Shift Clock and resource staffing use this start time, including during warm-up.",12,Ui.Muted));
                return;
            }
            // The stop condition also gets the list of names below.
            if (f.Key == ElementTypes.StopWhen)
                panel.Children.Add(Ui.Say("A formula checked after every event, such as NC(Done) >= 100 or TNOW >= 8 * 3600. Leave blank to run the full time. "
                    + "A repeat also ends when nothing is left to happen. Rates are then per hour of the time measured.",12,Ui.Muted));
            if (f.Key == "resourceMembers")
            {
                var members = workspace.Doc.Elements.Where(e => e.Type == ElementTypes.Resource);
                var add = Combo([new("","Append a member"), .. members.Select(e => new Choice(e.Id,$"{e.DisplayName} ({e.Id})"))],"", member => {
                    if (member.Length > 0 && !workspace.Doc.Find(id)!.MemberIds.Contains(member))
                        script.Text = (script.Text.TrimEnd() + "\n" + member).TrimStart();
                });
                add.DropDownOpened += (_,_) => add.SelectedIndex = 0;
                panel.Children.Add(add);
                return;
            }
            if (f.Key == "declarations")
                panel.Children.Add(Ui.Say("Examples: attribute Weight number, variable Count number = 0, variable LastType text = \"\", "
                    + "variable Demand(3) number = 10, 20, 30, expression Work = TRIA(5, 8, 12). Put each on its own line. An array has its rows, "
                    + "or rows and columns, after its name; formulas read Demand(2). An expression is worked out each time it is used.",12,Ui.Muted));
            else
            {
                string[] names;
                try { names = ModelFormulas.Names(workspace.Doc).ToArray(); }
                catch (FormatException) { names = []; }
                if (formula || f.Key is "lines" or "condition" or "priority")
                {
                    var expressions = workspace.Doc.Elements.Where(e => e.Type == ElementTypes.Resource)
                        .Select(e => $"ResourceUtilization(\"{e.Name.Replace("\"", "\"\"")}\")");
                    names = [.. names, .. expressions];
                    panel.Children.Add(Ui.Say("ResourceUtilization(\"Staff\") gives percent busy since warm-up. Add a model clock hour, e.g. ResourceUtilization(\"Staff\", 18), for 18:00–19:00 across measured days so far. No staffed time gives a blank CSV value. In arithmetic, COALESCE(value, 0) supplies a fallback.",12,Ui.Muted));
                }
                var insert = Combo([new("","Insert a name"), .. names.Select(n => new Choice(n,n))],"", n => {
                    if (n.Length == 0) return;
                    script.SelectedText = n;
                    script.Focus();
                });
                insert.DropDownOpened += (_,_) => insert.SelectedIndex = 0;
                panel.Children.Add(insert);
                if (formula && f.Key == "cycle" && workspace.Doc.Distributions.Length > 0)
                {
                    var fits = workspace.Doc.Distributions;
                    var insertFit = Combo([new("", "Insert a fitted distribution"), .. fits.Select(fit => new Choice(fit.Id, fit.Name))], "", selected =>
                    {
                        if (fits.FirstOrDefault(fit => fit.Id == selected) is not { } fit) return;
                        script.SelectedText = fit.TimingExpression;
                        script.Focus();
                    });
                    insertFit.ToolTip = "Insert the fitted parameters in seconds at the cursor, including inside an IF branch.";
                    insertFit.DropDownOpened += (_, _) => insertFit.SelectedIndex = 0;
                    panel.Children.Add(insertFit);
                }
            }
            return;
        }
        string unit = value.Unit;
        var box = TextField(f.Key, value.Show(culture), 80, 15, t => workspace.Editor.SetValue(id, f.Key, Value.Parse(t, unit, culture)));
        var row = new DockPanel { LastChildFill = true };
        row.Children.Add(box);
        if (f.Units != null)
        {
            var units = Combo([.. f.Units.Keys.Select(u => new Choice(u, u))], unit, u => workspace.Editor.SetValue(id, f.Key, Value.Parse(box.Text, u, culture)));
            (units.Width, units.Margin) = (f.Key == RouteBlock.Speed ? 76 : 58, new(6, 0, 0, 0));
            System.Windows.Automation.AutomationProperties.SetName(units, f.Label + ", unit");
            inputs[f.Key + " unit"] = units;
            row.Children.Add(units);
        }
        row.Children.Add(Ui.Say(f.Suffix).With(new(7, 3, 0, 0)));
        AddInput(panel, f.Key, f.Key == "count" ? "Always available" : f.Label, box, row, ArenaTip(f));
        if (f.Key == RouteBlock.Speed) panel.Children.Add((trip = Ui.Say("")).With(new(0, 8, 0, 0)));
        if (f.Key == ElementTypes.BatchMaximumWait)
            panel.Children.Add(Ui.Say("Leave blank to wait for a full batch. The time starts with the first part in each group. A part arriving at the deadline can complete a full batch.", 12, Ui.Muted));
        if (f.Key == "hourEnd") panel.Children.Add(Ui.Say("End before start to wrap through midnight. For example, 22 to 6 covers 22:00 through 05:59.", 12, Ui.Muted));

        void SaveChoice(string choice) => workspace.Editor.SetValue(id, f.Key, Value.Choice(choice));

        void AddReference(Choice[] choices, string prompt, Action<string> chosen)
        {
            Choice[] options = [new("", prompt), .. choices];
            if (!string.IsNullOrEmpty(value.Text) && !choices.Any(choice => choice.Code == value.Text))
                options = [.. options, new(value.Text, "Unavailable selection")];
            var picker = Combo(options, value.Text ?? "", choice =>
            {
                if (choice.Length > 0 && choices.Any(item => item.Code == choice)) chosen(choice);
                else if (choice.Length == 0 && f.Kind == FieldKind.Distribution) workspace.Editor.SelectDistribution(id, null);
                else if (choice.Length == 0) SaveChoice(choice);
            });
            picker.IsEnabled = choices.Length > 0;
            AddInput(panel, f.Key, f.Label, picker, tip: ArenaTip(f));
        }
    }

    private void BrowseOutputFile(TextBox field)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Choose Data Collection output file",
            Filter = "CSV files (*.csv)|*.csv",
            DefaultExt = ".csv",
            InitialDirectory = workspace.CsvDirectory,
            CheckPathExists = true
        };
        try
        {
            var path = field.Text.Trim();
            if (path.Length > 0)
            {
                var fullPath = Path.GetFullPath(path, workspace.CsvDirectory);
                dialog.FileName = Path.GetFileName(fullPath);
                var directory = Path.GetDirectoryName(fullPath);
                if (Directory.Exists(directory)) dialog.InitialDirectory = directory;
            }
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException)
        {
            // Let users replace an invalid manually typed destination using the picker.
        }
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        workspace.Editor.EndMerge();
        field.Text = dialog.FileName;
        workspace.Editor.EndMerge();
    }

    /// Arena's name for a field, for people who know Arena.
    private static string? ArenaTip(Field f) => f.Arena is { } arena ? $"In Arena: {arena}" : null;

    /// <param name="tip">Shown when the pointer rests on the label or the input.</param>
    private void AddInput(Panel panel, string key, string label, Control input, UIElement? row = null, string? tip = null)
    {
        inputs[key] = input;
        System.Windows.Automation.AutomationProperties.SetName(input, label);
        var heading = Ui.Say(label).With(new(0, 8, 0, 2));
        if (tip != null)
        {
            heading.ToolTip = input.ToolTip = tip;
            System.Windows.Automation.AutomationProperties.SetHelpText(input, tip);
        }
        panel.Children.Add(heading);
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
            if (!building) Keep(() => changed(box.Text));
        };
        box.LostKeyboardFocus += (_, _) => workspace.Editor.EndMerge();
        return box;
    }
    /// Makes a change without rebuilding the panel.
    private void Keep(Action change)
    {
        typing = true;
        try { change(); }
        finally { typing = false; }
    }
    private ComboBox Combo(Choice[] choices, string current, Action<string> chosen)
    {
        var combo = new ComboBox { ItemsSource = choices, SelectedItem = choices.FirstOrDefault(c => c.Code == current), Padding = new(6, 3, 6, 3), VerticalAlignment = VerticalAlignment.Top };
        combo.SelectionChanged += (_, _) => { if (!building && combo.SelectedItem is Choice c) chosen(c.Code); };
        return combo;
    }
}
