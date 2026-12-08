using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using LineSimulator.Model;

namespace LineSimulator.App;

public sealed partial class ModelCanvas
{
    private bool placingNote, noteMoved;
    private const double NotePadding = 12, NoteParagraphGap = 7;
    private sealed record NoteCaption(FormattedText Title, FormattedText Body, double Height);
    private static readonly ConditionalWeakTable<ModelNote, NoteCaption> noteCaptions = new();

    private static NoteCaption MeasureNote(ModelNote note)
    {
        var lines = note.Text.Replace("\r\n", "\n").Split('\n', 2);
        var title = Text(lines[0], 16, Ui.Ink, Ui.Display, true);
        title.MaxTextWidth = note.Width - NotePadding * 2;
        title.Trimming = TextTrimming.None;
        var body = Text(lines.Length == 2 ? lines[1] : "", 13, Ui.Ink, Ui.Text);
        body.MaxTextWidth = title.MaxTextWidth;
        body.Trimming = TextTrimming.None;
        double height = Math.Max(48, NotePadding * 2 + title.Height + (body.Text.Length == 0 ? 0 : NoteParagraphGap + body.Height));
        return new(title, body, Math.Ceiling(height));
    }
    internal static Rect NoteBox(ModelNote note) => new(note.X, note.Y, note.Width, noteCaptions.GetValue(note, MeasureNote).Height);
    private ModelNote? NoteAt(Point model) => Doc.Notes.FindLast(note => NoteBox(note).Contains(model));

    internal void PlaceNote()
    {
        placingNote = true;
        Cursor = Cursors.Cross;
        Focus();
        view.Say("Click an empty spot to place the note. Press Esc to cancel.");
    }
    internal void StopPlacingNote()
    {
        if (!placingNote) return;
        placingNote = false;
        Cursor = Cursors.Arrow;
        view.Say(null);
    }
    private void PlaceAt(Point model)
    {
        if (ElementAt(model) != null || PortAt(model) != null || WireAt(model) != null || NoteAt(model) != null) return;
        StopPlacingNote();
        if (workspace.Editor.AddModelNote(model.X, model.Y) is not { } id) return;
        view.SelectNote(id);
        view.Properties.FocusField("noteText");
    }
    private bool MoveNote(ModelNote note, Point at)
    {
        var moved = note with { X = Math.Round(at.X), Y = Math.Round(at.Y) };
        if (note == moved || Locked) return false;
        workspace.Editor.UpdateModelNote(moved, "move");
        return true;
    }
    private void DrawNotes(DrawingContext d)
    {
        foreach (var note in Doc.Notes)
        {
            var box = NoteBox(note);
            var caption = noteCaptions.GetValue(note, MeasureNote);
            d.DrawRoundedRectangle(Ui.ActionSoft, view.SelectedNote == note.Id ? SelectedPen : EdgePen, box, 5, 5);
            var at = box.TopLeft + new Vector(NotePadding, NotePadding);
            d.DrawText(caption.Title, at);
            if (caption.Body.Text.Length > 0) d.DrawText(caption.Body, at + new Vector(0, caption.Title.Height + NoteParagraphGap));
        }
    }
}
