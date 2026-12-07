using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using LineSimulator.App;
using LineSimulator.Model;

internal static partial class Program
{
    private static void CheckNativeAlternatives(MainWindow window, Workspace ws, string temp, string model, string path)
    {
        Must(window.OpenFile(model,()=>true,_=>throw new Exception("Unexpected browser preview")), "Open ED model");
        Pump();
        if (!Controls<AnimationWorkspace>(window).Any()) Click(window,"Animation");
        var view = Controls<AnimationWorkspace>(window).Single();
        Named<ComboBox>(view,"Animation workspace view").SelectedItem = "Animation only";
        foreach (var expander in Controls<Expander>(view).Where(e=>Equals(e.Header,"Layout study")||Equals(e.Header,"Layout alternatives")))
            expander.IsExpanded = true;
        Pump();
        string signature = ws.Structure.Signature;
        view.LoadLayoutStudy(path);
        var optionName = Named<TextBox>(view,"Alternative name");
        var option = Named<ComboBox>(view,"Layout alternative");
        var department = Named<ComboBox>(view,"Alternative department");
        var slot = Named<ComboBox>(view,"Approved slot assignment");
        void Select(ComboBox box,string name)
        {
            box.SelectedItem = box.Items.Cast<object>().Single(i=>i.ToString()==name);
            Pump();
        }
        void Toggle(string name,bool on)
        {
            var check = Controls<CheckBox>(view).Single(b=>Equals(b.Content,name));
            Must(check.IsEnabled,name+" disabled");
            check.IsChecked = on;
            check.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Pump();
        }
        void Input(string name,double value) => Named<TextBox>(view,name).Text = value.ToString(CultureInfo.CurrentCulture);
        var canvas = Named<AnimationCanvas>(view,"Animation floor plan");
        void Point(double x,double y)
        {
            Must(view.PlaceFloorPoint(canvas.FloorPoint(new(x,y))),"Floor input was rejected");
            Pump();
        }
        AnimationLayout Layout() => AnimationLayout.Read(ws.Doc.Animation);
        FloorArea Area(string name) => Layout().Areas.Single(a=>a.Name==name);
        static bool Near(double a,double b) => Math.Abs(a-b) < 1e-8;

        optionName.Text = "Manual east";
        Click(view,"Duplicate baseline");
        Select(department,"Internal seating module");
        Select(slot,"Waiting module east");
        Toggle("Pin department",true);
        Must(!slot.IsEnabled,"Pinned assignment is editable");
        Click(view,"Archive");
        Must(!slot.IsEnabled,"Archived assignment is editable");
        Click(view,"Restore");

        Click(view,"Show baseline");
        Click(view,"Compare layouts");
        Until(()=>Button(view,"Save suggestion").IsEnabled);
        optionName.Text = "Centroid optimum";
        Click(view,"Save suggestion");
        Must(option.SelectedItem?.ToString()=="Centroid optimum","Suggestion not kept as a separate alternative");

        Click(view,"Draw area");
        Named<TextBox>(view,"Floor area name").Text = "Snap test";
        Point(11.4,29.1); Point(17.3,38.2);
        Must(Near(Area("Snap test").First.X,11.4) && Near(Area("Snap test").First.Y,29.1),"Unsnapped draw changed requested points");
        Toggle("Grid snap (2%)",true);
        Click(view,"Apply coordinates");
        Must(Area("Snap test").First==new AnimationPoint(12,30) && Area("Snap test").Second==new AnimationPoint(18,38),"Grid edit did not apply 2% spacing");
        Click(view,"Undo layout");
        Must(Near(Area("Snap test").First.X,11.4) && Layout().SnapGrid,"Layout undo did not restore geometry independently");
        Click(view,"Redo layout");
        Toggle("Grid snap (2%)",false);
        Click(view,"Move shape");
        Point(11.4,29.1);
        var moved = Area("Snap test");
        Must(Near(moved.First.X,11.4) && Near(moved.First.Y,29.1) && Near(moved.Second.X-moved.First.X,6),"Free move did not preserve size or position");

        Click(view,"Draw wall");
        Point(31.3,33.7); Point(51.3,33.7);
        Click(view,"Place opening");
        Point(38.3,33.7);
        var opening = Layout().Openings.Last();
        var wall = Layout().Walls.Single(w=>w.Id==opening.WallId);
        var shapes = Named<ComboBox>(view,"Floor plan objects");
        Select(shapes,$"Wall {Array.IndexOf(Layout().Walls.Select(w=>w.Id).ToArray(),wall.Id)+1}");
        Input("Shape Y1 percent",36.3); Input("Shape Y2 percent",36.3);
        Click(view,"Apply coordinates");
        var kept = Layout().Openings.Single(o=>o.Id==opening.Id);
        Must(kept==opening && Near(Layout().Walls.Single(w=>w.Id==kept.WallId).Start.Y,36.3),"Opening did not retain its host and fraction on wall endpoint edits");
        Select(shapes,$"Opening {Array.IndexOf(Layout().Openings.Select(o=>o.Id).ToArray(),opening.Id)+1}");
        Input("Shape X1 percent",40);
        Click(view,"Apply coordinates");
        var slid = Layout().Openings.Single(o=>o.Id==opening.Id);
        Must(slid.WallId==opening.WallId && slid.Position>opening.Position,"Opening numeric edit did not move along its host");

        Toggle("Grid snap (2%)",true);
        Toggle("Geometry snap",true);
        Click(view,"Draw area");
        Named<TextBox>(view,"Floor area name").Text = "Vertex priority";
        Point(31.4,36.4); Point(63,62);
        Must(Near(Area("Vertex priority").First.X,31.3) && Near(Area("Vertex priority").First.Y,36.3),"Nearby vertex did not win over grid");
        Toggle("Grid snap (2%)",false);
        Toggle("Geometry snap",false);

        Click(view,"Show baseline");
        optionName.Text = "Traced exam";
        Click(view,"Duplicate baseline");
        Select(department,"Pooled examination module");
        Click(view,"Draw area");
        Named<TextBox>(view,"Floor area name").Text = "Traced exam footprint";
        Point(41.7,30.2); Point(50.8,52.2);
        Input("Shape X1 percent",41.7); Input("Shape Y1 percent",30.2);
        Input("Shape X2 percent",50.8); Input("Shape Y2 percent",52.2);
        Click(view,"Apply coordinates");
        Click(view,"Approve selected area");
        Toggle("Pin department",true);
        var scores = Named<ListBox>(view,"Alternative scores");
        Must(scores.Items.Cast<object>().Any(r=>r.ToString()!.Contains("Traced exam")&&!r.ToString()!.Contains("Invalid")),"Traced alternative has no feasible score");

        string comparison = Path.Combine(temp,"ed-verified.layout-alternatives.json");
        view.SaveLayoutAlternatives(comparison);
        var reopened = LayoutAlternatives.Read(File.ReadAllText(comparison));
        var solver = new LayoutStudySolver(reopened.Study,LayoutMetric.Resolve(reopened.Study));
        Must(reopened.Alternatives.Length==3 && reopened.Active?.Name=="Traced exam" && reopened.Active.Pins.SequenceEqual(new[]{"exam"}),
            "Named alternatives, active selection, or pins did not save");
        Must(Math.Abs(solver.Current.Cost-456234.156061647m)<.00001m &&
            Math.Abs(solver.EvaluateAssignment(reopened.Alternatives[0].Assignments).Cost-446330.556061647m)<.00001m &&
            Math.Abs(solver.EvaluateAssignment(reopened.Alternatives[1].Assignments).Cost-430938.596027564m)<.00001m,
            "Native generated alternatives do not share the verified ED baseline");
        Toggle("Geometry snap",true);
        string geometry = Path.Combine(temp,"ed-native-geometry.model");
        ws.Save(geometry);
        Must(window.OpenFile(geometry,()=>true,_=>throw new Exception("Unexpected browser preview")),"Reopen geometry");
        Pump();
        Must(!Layout().SnapGrid && Layout().SnapGeometry && Near(Area("Snap test").First.X,11.4) &&
            Layout().Openings.Single(o=>o.Id==opening.Id)==slid && ws.Structure.Signature==signature,
            "Snap settings, shape coordinates, opening, or simulation signature changed after reopening");
        view.LoadLayoutStudy(comparison);
        Must(Named<ComboBox>(view,"Layout alternative").SelectedItem?.ToString()=="Traced exam","Reopening did not select the saved alternative");
        Console.WriteLine("Native ED alternatives: manual, solver, traced footprint and protected baseline verified. Pin, archive/restore and file reopen passed. Grid, free move, vertex precedence, wall/hosted opening and independent snap settings passed; simulation signature unchanged.");
    }
}
