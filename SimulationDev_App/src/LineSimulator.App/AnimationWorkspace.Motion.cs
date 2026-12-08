using System.IO;
using System.Windows;
using System.Windows.Controls;
using LineSimulator.Model;
using Microsoft.Win32;

namespace LineSimulator.App;

internal sealed partial class AnimationWorkspace
{
    private readonly ComboBox pictureSource = new() { MinWidth = 125, MaxWidth = 190 };
    private readonly ComboBox pathChoice = new() { MinWidth = 100, MaxWidth = 160 };
    private readonly ComboBox travelChoice = new() { MinWidth = 125, MaxWidth = 230 };
    private readonly Expander motionTools = new() { Header = "Entity pictures and Route paths" };
    private readonly TextBlock pictureDescription = Ui.Say("",12);

    private Expander BuildMotionTools()
    {
        NameControl(pictureSource,"Entity picture source");
        NameControl(pathChoice,"Drawn path");
        NameControl(travelChoice,"Timed Route block");
        pictureSource.SelectionChanged += (_,_) => DescribePicture();
        pathChoice.SelectionChanged += (_,_) => ShowBinding();
        var pictures = new WrapPanel();
        Add(pictures,Ui.Say("Picture for"),pictureSource,Button("Choose picture…",ChooseEntityPicture),
            Button("Reset picture",() => SetEntityPicture(null)),pictureDescription);
        var paths = new WrapPanel();
        Add(paths,Ui.Say("Path"),pathChoice,Ui.Say("Route"),travelChoice,Button("Bind path",BindPath));
        var guide = Ui.Say("In Simulation, connect Station → Route → Station and enter its time, or its distance and speed. In Animation, place both stations and draw the path from departure to arrival. Bind the path to the Route, then choose Play. Each part uses its Create picture or the default.",12,Ui.Muted);
        motionTools.Content = new ScrollViewer { Content = Ui.Stack(pictures,paths,guide.With(new(5))),MaxHeight = 155,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        return motionTools;
    }

    private static void PickChoice(ComboBox box,string id) =>
        box.SelectedItem = box.Items.Cast<Choice>().FirstOrDefault(c => c.Id == id);
    private static void Choices(ComboBox box,Choice[] choices)
    {
        string? old = (box.SelectedItem as Choice)?.Id;
        box.ItemsSource = choices;
        box.SelectedItem = choices.FirstOrDefault(c => c.Id == old) ?? choices.FirstOrDefault();
    }
    private void RefreshMotionTools()
    {
        var doc = workspace.Doc;
        Choices(pictureSource,[new("","All sources (default)"),..doc.Elements.Where(e => e.Type == ElementTypes.Create)
            .Select(e => new Choice(e.Id,e.DisplayName))]);
        Choices(travelChoice,[new("","Scenery only"),..doc.Elements.Where(e => e.Type == ElementTypes.Travel)
            .Select(e => new Choice(e.Id,e.DisplayName))]);
        Choices(pathChoice,[..scene.Paths.Select(p => new Choice(p.Id,p.Label))]);
        ShowBinding();
        DescribePicture();
    }
    private void ShowBinding()
    {
        var path = scene.Paths.FirstOrDefault(p => p.Id == (pathChoice.SelectedItem as Choice)?.Id);
        PickChoice(travelChoice,path?.TravelId ?? "");
    }
    private void DescribePicture()
    {
        var id = (pictureSource.SelectedItem as Choice)?.Id;
        pictureDescription.Text = id != null && scene.SourceImages.ContainsKey(id) ? "Source picture assigned" :
            scene.DefaultEntityImage != null ? "Using default picture" : "Using part symbol";
    }
    private void ChooseEntityPicture()
    {
        if (workspace.Editor.Locked || readonlyLayout) return;
        motionTools.IsExpanded = true;
        var target = pictureSource.SelectedItem as Choice;
        if (target == null) return;
        var dialog = new OpenFileDialog { Title = "Entity picture for " + target.Name,
            Filter = "Entity pictures (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) ImportEntityPictureFile(dialog.FileName);
    }
    internal void ImportEntityPictureFile(string path)
    {
        try { SetEntityPicture(AnimationLayout.Embed(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or FormatException)
        { status.Text = "Cannot open entity picture. " + ex.Message; }
    }
    private void SetEntityPicture(string? data)
    {
        if (pictureSource.SelectedItem is not Choice target) return;
        if (target.Id == "") Save(scene with { DefaultEntityImage = data });
        else
        {
            var sources = new Dictionary<string,string>(scene.SourceImages);
            if (data == null) sources.Remove(target.Id); else sources[target.Id] = data;
            Save(scene with { SourceImages = sources });
        }
        status.Text = data == null ? $"Picture reset for {target.Name}." : $"Picture embedded for {target.Name}.";
    }
    private void BindPath()
    {
        if (pathChoice.SelectedItem is not Choice path) { status.Text = "Draw and finish a path first."; return; }
        if (travelChoice.SelectedItem is not Choice travel) return;
        string? id = travel.Id == "" ? null : travel.Id;
        if (id != null && scene.Paths.FirstOrDefault(p => p.TravelId == id && p.Id != path.Id) is {} other)
        { status.Text = $"{travel.Name} already uses {other.Label}. Bind that path to Scenery only first."; return; }
        Save(scene with { Paths = [..scene.Paths.Select(p => p.Id == path.Id ? p with { TravelId = id } : p)] });
        status.Text = id == null ? $"{path.Name} is scenery." : $"{path.Name} follows the trip time of {travel.Name}.";
    }
}
