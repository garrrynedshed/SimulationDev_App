using System.Globalization;

namespace LineSimulator.Model;

/// Arena's Enter and Leave. An Enter is a location with an unload time, after which the part gives back what brought
/// it. A Leave takes what will carry the part, waits a load time, and sends the part on.
public static class EnterLeaveBlocks
{
    public const string Unload = "unloadTime", UnloadVaries = "unloadTimeVaries", TransferIn = "transferIn",
        Load = "loadTime", LoadVaries = "loadTimeVaries", TransferOut = "transferOut", ConnectType = "connectType";
    /// Neither gives back nor takes anything; and a Leave that goes on by its connection.
    public const string None = "none", Connect = "connect";
    /// The resource an Enter gives back, or a Leave takes.
    public const string Resource = "resource";

    private static Field[] Pause(string key, string varies, string label) =>
    [
        ElementTypes.Time(key, label, "s", "per part") with { MissingValue = new Value(0, "", "s"), Arena = "Delay, with its Units" },
        ElementTypes.Varying(varies, "That time is", "The same for every part"),
        TimeAllocations.Definition() with { MissingValue = Value.Choice(TimeAllocations.Transfer) }
    ];

    private static Field ResourceField(Func<Element, bool> shown) =>
        new(Resource, "Resource", FieldKind.Reference) { ReferenceTo = ElementTypes.Resource, Shown = shown, Arena = "Resource Name" };

    internal static readonly ElementType[] Types =
    [
        new(ElementTypes.Enter, "Enter", "Transfer",
            "A location that parts are routed to, with a time to unload each part. Then the part can give back what brought it: "
            + "its transporter unit, its place on a conveyor, or a resource. Then it goes on to the element connected after it.",
            "M12 2.5c-2.8 0-5 2.2-5 5 0 3.7 5 8.8 5 8.8s5-5.1 5-8.8c0-2.8-2.2-5-5-5zM1.5 9h4M3.5 7l2 2-2 2")
        {
            Exits = [""],
            Fields = [
                .. Pause(Unload, UnloadVaries, "Unload time"),
                new(TransferIn, "After that time, the part gives back", FieldKind.Choice) { Options = [
                    new(None, "Nothing"),
                    new(ElementTypes.Free, "Its transporter unit", "The unit stays here until another part requests it."),
                    new(ElementTypes.Exit, "Its place on a conveyor", "The part gets off the conveyor and gives back its cells."),
                    new(ElementTypes.Release, "A resource it holds", "One unit, taken by a Leave, a Seize or a Process that keeps it.")],
                    Arena = "Transfer In: None, Free Transporter, Exit Conveyor or Release Resource" },
                TransporterBlocks.CarrierField() with { Shown = e => e.Choice(TransferIn) == ElementTypes.Free },
                ConveyorBlocks.BeltField() with { Shown = e => e.Choice(TransferIn) == ElementTypes.Exit },
                ResourceField(e => e.Choice(TransferIn) == ElementTypes.Release)],
            Arena = "Arena's Enter: a Station, a Delay, then a Free, an Exit or a Release."
        },
        new(ElementTypes.Leave, "Leave", "Transfer",
            "Sends each part on from the location it is at. The part can first take a resource, a transporter unit or space on a "
            + "conveyor, then waits a load time. Then it leaves by a route, on its unit, along its conveyor, or by the connection "
            + "to the next element.",
            "M8 2.5c-2.8 0-5 2.2-5 5 0 3.7 5 8.8 5 8.8s5-5.1 5-8.8c0-2.8-2.2-5-5-5zM14 9h4.5M16.5 7l2 2-2 2")
        {
            Fields = [
                new(TransferOut, "First, the part takes", FieldKind.Choice) { Options = [
                    new(None, "Nothing"),
                    new(ElementTypes.Seize, "A resource", "One unit. The part waits for it, and holds it until an Enter or a Release gives it back."),
                    new(ElementTypes.Request, "A transporter unit",
                        "The part waits for a unit, and for the unit to come to it. It keeps the unit until an Enter or a Free gives it back."),
                    new(ElementTypes.Access, "Space on a conveyor",
                        "The part waits for the cells it needs behind its location. It stays on the conveyor until an Enter or an Exit.")],
                    Arena = "Transfer Out: None, Seize Resource, Request Transporter or Access Conveyor" },
                ResourceField(e => e.Choice(TransferOut) == ElementTypes.Seize),
                TransporterBlocks.CarrierField() with { Shown = e => e.Choice(TransferOut) == ElementTypes.Request || e.Choice(ConnectType) == ElementTypes.Transport },
                TransporterBlocks.SelectionField() with { Shown = e => e.Choice(TransferOut) == ElementTypes.Request },
                TransporterBlocks.MemberField() with
                    { Shown = e => e.Choice(TransferOut) == ElementTypes.Request && e.Choice(TransporterBlocks.Selection) == TransporterBlocks.SpecificMember },
                ConveyorBlocks.BeltField() with { Shown = e => e.Choice(TransferOut) == ElementTypes.Access || e.Choice(ConnectType) == ElementTypes.Convey },
                ConveyorBlocks.CellsField() with { Shown = e => e.Choice(TransferOut) == ElementTypes.Access },
                new(TransporterBlocks.Priority, "Queue priority formula (lower goes first)", FieldKind.Script)
                    { MissingValue = Value.Blank, Shown = e => e.Choice(TransferOut) is ElementTypes.Seize or ElementTypes.Request, Arena = "Priority" },
                .. Pause(Load, LoadVaries, "Load time"),
                new(ConnectType, "Then the part leaves", FieldKind.Choice) { Options = [
                    new(ElementTypes.Route, "By a route to a location", "On its own, for a route time."),
                    new(ElementTypes.Transport, "On its transporter unit, to a location", "For the distance there, at the transporter's speed."),
                    new(ElementTypes.Convey, "Along its conveyor, to a location"),
                    new(Connect, "By its connection to the next element")],
                    Arena = "Connect Type: Route, Transport, Convey or Connect" },
                .. TransferBlocks.DestinationFields().Select(f => f with { Shown = e => Moves(e) && f.Shown(e) }),
                .. TransferBlocks.Trip().Select(f => f with { Shown = e => e.Choice(ConnectType) == ElementTypes.Route })],
            Arena = "Arena's Leave: a Seize, a Request or an Access, a Delay, then a Route, a Transport, a Convey or a connection."
        },
    ];

    public static bool Uses(Element e) => e.Type is ElementTypes.Enter or ElementTypes.Leave;

    /// A Leave that sends parts to a location, rather than by its connection.
    public static bool Moves(Element e) => e.Type == ElementTypes.Leave && e.Choice(ConnectType) != Connect;

    /// The exits a Leave has: one if it goes on by its connection, and none if it sends parts to a location.
    internal static string[] Exits(Element e) => Moves(e) ? [] : [""];

    /// The canvas summary.
    public static string Summary(Element e)
    {
        string? Time(string field) => e.Choice(field + "Varies") == "formula" ? "formula"
            : e[field].Number is double n && n > 0 ? $"{Value.ShowNumber(n, CultureInfo.CurrentCulture)} {e[field].Unit}" : null;
        string?[] parts = e.Type == ElementTypes.Enter
            ? [Time(Unload) is { } unload ? "unload " + unload : null, e.Choice(TransferIn) switch
            {
                ElementTypes.Free => "frees its unit",
                ElementTypes.Exit => "gets off",
                ElementTypes.Release => "releases",
                _ => null
            }]
            : [e.Choice(TransferOut) switch
            {
                ElementTypes.Seize => "seizes",
                ElementTypes.Request => "requests",
                ElementTypes.Access => "gets on",
                _ => null
            }, Time(Load) is { } load ? "load " + load : null, Moves(e) ? (e.Choice(ConnectType) switch
            {
                ElementTypes.Route => "route" + (TransferBlocks.Trip(e) is { Length: > 0 } trip ? " " + trip : ""),
                ElementTypes.Transport => "transport",
                _ => "convey"
            }) + TransferBlocks.Sending(e) : null];
        string text = string.Join(", ", parts.Where(p => !string.IsNullOrEmpty(p)));
        return text.Length == 0 ? "" : char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];
    }

    // ---------------------------------------------------------------- checking
    internal static void Check(ModelDoc doc, Element e, ModelFormulas? formulas, List<Fault> faults)
    {
        if (e.Type != ElementTypes.Leave) return;
        string takes = e.Choice(TransferOut);
        if (takes == ElementTypes.Request) TransporterBlocks.CheckMember(e, formulas, faults);
        if (takes is ElementTypes.Seize or ElementTypes.Request && !e[TransporterBlocks.Priority].IsBlank)
            try { formulas?.Numeric($"{e.DisplayName}, priority", e.Choice(TransporterBlocks.Priority), e.Id); }
            catch (FormatException ex) { faults.Add(new(TransporterBlocks.Priority, ex.Message, false)); }
        if (takes == ElementTypes.Access) ConveyorBlocks.CheckCells(e, formulas, faults);
        if (!Moves(e)) return;
        TransferBlocks.CheckDestination(doc, e, formulas, faults);
        if (e.Choice(ConnectType) == ElementTypes.Convey) ConveyorBlocks.CheckPasses(doc, e, faults);
    }
}
