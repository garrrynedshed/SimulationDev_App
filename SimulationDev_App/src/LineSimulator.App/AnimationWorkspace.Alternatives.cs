using System.IO;
using System.Windows;
using System.Windows.Controls;
using LineSimulator.Model;
using Microsoft.Win32;

namespace LineSimulator.App;

internal sealed partial class AnimationWorkspace
{
    private LayoutAlternatives? alternatives;
    private string? alternativesPath, studyInputPath;
    private bool alternativesDirty, updatingAlternatives;
    private Expander alternativesPanel = null!;
    private Button duplicateBaseline = null!, saveSuggestion = null!, renameAlternative = null!, archiveAlternative = null!,
        saveAlternatives = null!, refreshAlternatives = null!, approveArea = null!;
    private readonly ComboBox optionChoice = new() { Width = 146 }, departmentChoice = new() { Width = 148 },
        slotChoice = new() { Width = 150 };
    private readonly TextBox optionName = new() { Width = 120, MaxLength = 80 };
    private readonly CheckBox pinDepartment = new() { Content = "Pin department" }, baselineOutline = new() { Content = "Baseline outlines" };
    private readonly TextBlock optionFileStatus = Ui.Say("",12,Ui.Muted), optionStatus = Ui.Say("",12,Ui.Muted);
    private readonly ListBox optionScores = new() { MaxHeight = 74 };
    private readonly Dictionary<string,(LayoutScore? Score,string? Error)> scoredOptions = new(StringComparer.Ordinal);

    private Expander BuildAlternativesTools()
    {
        NameControl(optionChoice,"Layout alternative");
        NameControl(optionName,"Alternative name");
        NameControl(departmentChoice,"Alternative department");
        NameControl(slotChoice,"Approved slot assignment");
        NameControl(optionScores,"Alternative scores");
        NameControl(optionFileStatus,"Alternatives file status");
        NameControl(optionStatus,"Alternative validation");
        duplicateBaseline = Button("Duplicate baseline",DuplicateBaseline);
        saveSuggestion = Button("Save suggestion",KeepSuggestion);
        renameAlternative = Button("Rename",RenameOption);
        archiveAlternative = Button("Archive",ToggleArchive);
        saveAlternatives = Button("Save alternatives…",SaveAlternativeFile);
        refreshAlternatives = Button("Refresh comparison",() =>
        {
            if (alternatives is not {} current) return;
            try { SetAlternativeDocument(current,studyInputPath,alternativesPath,alternativesDirty); }
            catch (FormatException ex) { NoteOption(ex.Message,true); }
        });
        approveArea = Button("Approve selected area",ApproveArea);
        var actions = new WrapPanel();
        Add(actions,optionChoice,optionName,duplicateBaseline,saveSuggestion,renameAlternative,archiveAlternative,saveAlternatives,refreshAlternatives);
        var placements = new WrapPanel();
        Add(placements,departmentChoice,slotChoice,pinDepartment,approveArea,baselineOutline,
            Button("Show baseline",() => SelectOption(null)));
        optionChoice.SelectionChanged += (_,_) =>
        {
            if (!updatingAlternatives && optionChoice.SelectedItem is Choice option) SelectOption(option.Id=="" ? null : option.Id);
        };
        departmentChoice.SelectionChanged += (_,_) => { if (!updatingAlternatives) RefreshAlternativesTools(); };
        slotChoice.SelectionChanged += (_,_) => { if (!updatingAlternatives && slotChoice.SelectedItem is Choice slot) AssignOptionSlot(slot.Id); };
        pinDepartment.Click += (_,_) => PinOptionDepartment();
        baselineOutline.Click += (_,_) => ShowStudyOverlay(canvas.IsProposedStudy);
        alternativesPanel = new Expander { Header = "Layout alternatives",
            Content = new ScrollViewer { MaxHeight = 185, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = Ui.Stack(actions,placements,optionFileStatus.With(new(4,1,4,1)),optionStatus.With(new(4,1,4,1)),optionScores) } };
        RefreshAlternativesTools();
        return alternativesPanel;
    }

    private void NoteOption(string text,bool error = false)
    {
        optionStatus.Text = text;
        optionStatus.Foreground = error ? Ui.Error : Ui.Muted;
    }

    private void SetAlternativeDocument(LayoutAlternatives document,string? inputPath,string? savePath,bool dirty)
    {
        document.Validate();
        var solver = StudySolver(document.Study);
        studySearch?.Cancel();
        alternatives = document;
        studyInputPath = inputPath;
        alternativesPath = savePath;
        alternativesDirty = dirty;
        activeStudy = document.Study;
        activeSolver = solver;
        studyPlan = StudyPlanContext();
        studyResult = null;
        ScoreOptions();
        optionName.Text = document.Active?.Name ?? "";
        RefreshAlternativesTools();
        PresentOption();
    }

    private void ScoreOptions()
    {
        scoredOptions.Clear();
        if (alternatives == null || activeSolver == null) return;
        foreach (var option in alternatives.Alternatives)
        {
            try { scoredOptions.Add(option.Id,(activeSolver.EvaluateAssignment(option.Assignments),null)); }
            catch (FormatException ex) { scoredOptions.Add(option.Id,(null,ex.Message)); }
        }
    }

    private LayoutScore? ActiveOptionScore => alternatives?.ActiveId is {} id
        ? scoredOptions.GetValueOrDefault(id).Score : activeSolver?.Current;

    private void PresentOption()
    {
        if (activeSolver is not {} solver) return;
        var option = alternatives?.Active;
        var score = ActiveOptionScore;
        studyStatus.Text = $"{activeStudy!.Name} · {solver.Metric.Source}. " +
            (solver.HasTrips ? "Score uses directed trips and rectilinear distance between room centers." :
                "Add directed trips in Edit inputs to compare assignments.");
        if (score != null)
        {
            studyCosts.Text = option == null ? $"Current {FormatCost(score.Cost)} {solver.Metric.CostUnit}"
                : $"Baseline {FormatCost(solver.Current.Cost)}  →  {option.Name} {FormatCost(score.Cost)} {solver.Metric.CostUnit}  ·  " +
                    $"Reduction {Reduction(solver.Current,score):0.##}%";
            studyMoves.Text = DescribeMoves(solver.Current,score);
            ShowStudyFlows(solver.Metric,solver.Describe(solver.Current,score),option!=null);
            NoteOption(option == null ? "Baseline is protected. Duplicate it to edit assignments." :
                option.Archived ? "Archived alternative. Restore it to edit its placement." : "Assignment passes the layout study checks.");
        }
        else
        {
            studyCosts.Text = $"Baseline {FormatCost(solver.Current.Cost)} {solver.Metric.CostUnit}  ·  {option!.Name} is not scored.";
            studyMoves.Text = "";
            studyFlows.Visibility = Visibility.Collapsed;
            NoteOption(scoredOptions.GetValueOrDefault(option.Id).Error ?? "Resolve the assignment before comparing it.",true);
        }
        ShowStudyOverlay(false);
        UpdateStudyControls();
    }

    private static decimal Reduction(LayoutScore baseline,LayoutScore option) => baseline.Cost == 0
        ? 0 : (baseline.Cost-option.Cost)/baseline.Cost*100;

    private static string DescribeMoves(LayoutScore baseline,LayoutScore proposal) => string.Join("  ·  ",
        proposal.Placements.Zip(baseline.Placements).Where(p=>p.First.Slot.Id!=p.Second.Slot.Id)
            .Select(p=>$"{p.First.Department.Name}: {p.Second.Slot.Name} → {p.First.Slot.Name}"));

    private void RefreshAlternativesTools()
    {
        updatingAlternatives = true;
        var doc = alternatives;
        var option = doc?.Active;
        string? selectedDepartment = (departmentChoice.SelectedItem as Choice)?.Id;
        Choice[] options = doc == null ? [] :
            [new("","Baseline"),..doc.Alternatives.Select(a=>new Choice(a.Id,a.Name+(a.Archived ? " (archived)" : "")))];
        optionChoice.ItemsSource = options;
        PickChoice(optionChoice,option?.Id ?? "");
        Choice[] departments = doc == null ? [] :
            [..doc.Study.Departments.Where(d=>!d.Fixed).Select(d=>new Choice(d.Id,d.Name))];
        departmentChoice.ItemsSource = departments;
        departmentChoice.SelectedItem = departments.FirstOrDefault(d=>d.Id==selectedDepartment) ?? departments.FirstOrDefault();
        var department = doc?.Study.Departments.FirstOrDefault(d=>d.Id==(departmentChoice.SelectedItem as Choice)?.Id);
        Choice[] slots = department == null || activeSolver == null ? [] :
            [..activeSolver.ApprovedSlots(department.Id).Select(s=>new Choice(s.Id,s.Name))];
        slotChoice.ItemsSource = slots;
        if (department != null) PickChoice(slotChoice,option?.Assignments.GetValueOrDefault(department.Id,department.CurrentSlot) ?? department.CurrentSlot);
        pinDepartment.IsChecked = option != null && department != null && option.Pins.Contains(department.Id);
        bool enabled = activeSolver != null && studySearch == null;
        bool canEdit = enabled && option is { Archived:false };
        duplicateBaseline.IsEnabled = enabled && doc!.Alternatives.Length < 100;
        saveSuggestion.IsEnabled = enabled && studyResult != null && doc!.Alternatives.Length < 100;
        renameAlternative.IsEnabled = archiveAlternative.IsEnabled = enabled && option != null;
        archiveAlternative.Content = option is { Archived:true } ? "Restore" : "Archive";
        pinDepartment.IsEnabled = canEdit && department != null;
        slotChoice.IsEnabled = pinDepartment.IsEnabled && pinDepartment.IsChecked != true;
        approveArea.IsEnabled = slotChoice.IsEnabled && scene.Areas.Any(a=>a.Id==floorSelected);
        saveAlternatives.IsEnabled = doc != null && activeSolver != null;
        refreshAlternatives.IsEnabled = doc != null && activeSolver == null;
        optionFileStatus.Text = doc == null ? "Open a layout study to manage alternatives." :
            $"{alternativesPath ?? studyInputPath ?? "Unsaved study"} · {(alternativesDirty ? "Unsaved alternatives" : "No unsaved alternatives")}";
        if (activeSolver is {} solver)
        {
            optionScores.ItemsSource = new[] { $"Baseline · protected · {FormatCost(solver.Current.Cost)} {solver.Metric.CostUnit}" }
                .Concat(doc!.Alternatives.Select(a=>
                {
                    var score = scoredOptions.GetValueOrDefault(a.Id).Score;
                    string price = score == null ? "Invalid assignment" :
                        $"{FormatCost(score.Cost)} {solver.Metric.CostUnit} · reduction {Reduction(solver.Current,score):0.##}%";
                    string proof = a.ProvedOptimal switch { true => " · proved when found", false => " · bounded search", _ => "" };
                    return $"{a.Name} · {a.Source}{proof}{(a.Archived ? " · archived" : "")} · {price}";
                })).ToArray();
        }
        else optionScores.ItemsSource = null;
        updatingAlternatives = false;
    }

    private void SelectOption(string? id)
    {
        if (alternatives == null || alternatives.ActiveId == id) return;
        studySearch?.Cancel();
        alternatives = alternatives with { ActiveId = id };
        alternativesDirty = true;
        optionName.Text = alternatives.Active?.Name ?? "";
        studyResult = null;
        RefreshAlternativesTools();
        PresentOption();
    }

    private void ApplyOption(LayoutAlternative option,bool select)
    {
        if (alternatives == null) return;
        try
        {
            var updated = alternatives.Put(option) with { ActiveId = select ? option.Id : alternatives.ActiveId };
            updated.Validate();
            alternatives = updated;
            alternativesDirty = true;
            studyResult = null;
            ScoreOptions();
            optionName.Text = alternatives.Active?.Name ?? "";
            RefreshAlternativesTools();
            PresentOption();
        }
        catch (FormatException ex) { NoteOption(ex.Message,true); }
    }

    private string NewOptionName(string template)
    {
        string entered = optionName.Text.Trim();
        if (entered.Length > 0 && entered != alternatives?.Active?.Name) return entered;
        int i = 1;
        while (alternatives!.Alternatives.Any(a=>a.Name.Equals($"{template} {i}",StringComparison.CurrentCultureIgnoreCase))) i++;
        return $"{template} {i}";
    }

    private void DuplicateBaseline() => ApplyOption(new(NewId(),NewOptionName("Manual"),new(StringComparer.Ordinal),[]),true);

    private void KeepSuggestion()
    {
        if (studyResult is not {} result) return;
        // A search's current slots are from the active option. Translate back to protected baseline overrides.
        var assignments = result.Proposed.Placements.Where(p=>p.Slot.Id!=alternatives!.Study.Departments.Single(d=>d.Id==p.Department.Id).CurrentSlot)
            .ToDictionary(p=>p.Department.Id,p=>p.Slot.Id,StringComparer.Ordinal);
        ApplyOption(new(NewId(),NewOptionName("Solver"),assignments,alternatives?.Active?.Pins ?? [],"solver",
            ProvedOptimal:result.ProvedOptimal),true);
    }

    private void RenameOption()
    {
        if (alternatives?.Active is {} option) ApplyOption(option with { Name = optionName.Text.Trim() },false);
    }

    private void ToggleArchive()
    {
        if (alternatives?.Active is {} option) ApplyOption(option with { Archived = !option.Archived },false);
    }

    private void AssignOptionSlot(string id)
    {
        if (alternatives?.Active is not { Archived:false } option || departmentChoice.SelectedItem is not Choice key ||
            option.Pins.Contains(key.Id)) return;
        var department = alternatives.Study.Departments.Single(d=>d.Id==key.Id);
        var assignments = new Dictionary<string,string>(option.Assignments,StringComparer.Ordinal);
        if (id == department.CurrentSlot) assignments.Remove(key.Id); else assignments[key.Id] = id;
        ApplyOption(option with { Assignments = assignments, Source = "manual", ProvedOptimal = null },false);
    }

    private void PinOptionDepartment()
    {
        if (alternatives?.Active is not { Archived:false } option || departmentChoice.SelectedItem is not Choice d) return;
        string[] pins = pinDepartment.IsChecked == true ? [..option.Pins.Where(p=>p!=d.Id),d.Id] : [..option.Pins.Where(p=>p!=d.Id)];
        ApplyOption(option with { Pins = pins, ProvedOptimal = null },false);
    }

    private void ApproveArea()
    {
        if (alternatives?.Active is not { Archived:false } option ||
            departmentChoice.SelectedItem is not Choice department || scene.Areas.FirstOrDefault(a=>a.Id==floorSelected) is not {} area) return;
        if (option.Pins.Contains(department.Id)) return;
        decimal x = Math.Min((decimal)area.First.X,(decimal)area.Second.X), y = Math.Min((decimal)area.First.Y,(decimal)area.Second.Y);
        var slot = new LayoutSlot(NewId(),area.Name,x,y,Math.Abs((decimal)area.First.X-(decimal)area.Second.X),
            Math.Abs((decimal)area.First.Y-(decimal)area.Second.Y));
        try
        {
            var approved = alternatives.ApproveFootprint(department.Id,slot);
            var solver = StudySolver(approved.Study);
            if (!solver.ApprovedSlots(department.Id).Any(s=>s.Id==slot.Id))
                throw new FormatException($"The area '{area.Name}' is smaller than the selected department's minimum width, height, or area.");
            var assignments = new Dictionary<string,string>(option.Assignments,StringComparer.Ordinal) { [department.Id] = slot.Id };
            var revised = approved.Put(option with { Assignments = assignments, Source = "manual", ProvedOptimal = null });
            SetAlternativeDocument(revised,studyInputPath,alternativesPath,true);
        }
        catch (FormatException ex) { NoteOption(ex.Message,true); }
    }

    private void SaveAlternativeFile()
    {
        if (alternatives is not {} document || activeSolver is not {} solver) return;
        var dialog = new SaveFileDialog { Title = "Save layout alternatives", Filter = "Layout alternatives (*.layout-alternatives.json)|*.layout-alternatives.json",
            DefaultExt = ".layout-alternatives.json", AddExtension = true,
            FileName = Path.GetFileName(alternativesPath ?? "") };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { SaveLayoutAlternatives(dialog.FileName); }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        { NoteOption(ex.Message,true); }
    }

    internal void SaveLayoutAlternatives(string path)
    {
        if (alternatives is not {} document || activeSolver is not {} solver) return;
        var shared = solver.Metric.DistanceUnit == "m"
            ? document.Study with { PlanWidthMeters = solver.Metric.Width, PlanHeightMeters = solver.Metric.Height }
            : document.Study with { PlanAspectRatio = solver.Metric.Width/solver.Metric.Height };
        var saved = document with { Study = shared };
        string data = saved.Write();
        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!,Path.GetRandomFileName());
        try
        {
            File.WriteAllText(temporary,data);
            File.Move(temporary,path,true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        alternatives = saved;
        alternativesPath = path;
        alternativesDirty = false;
        RefreshAlternativesTools();
        NoteOption("Layout alternatives saved.");
    }

    private bool CanReplaceAlternatives() => !alternativesDirty ||
        MessageBox.Show(Window.GetWindow(this),"Replace the open study and discard unsaved alternatives?",
            "Unsaved layout alternatives",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
}
