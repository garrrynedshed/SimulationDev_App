namespace LineSimulator.Engine;

/// What a ReadWrite does once every line of its file has been read, as Arena's end-of-file actions.
public enum EndOfFile
{
    /// Parts leave by exit 1 (File ended) without reading, as Arena's Dispose once that exit leads to a Dispose.
    Exit,
    /// Start again from the first line.
    Rewind,
    /// Read nothing, and leave the values as they are.
    Ignore,
    /// Stop the run.
    Error
}

/// Arena's ReadWrite, reading a file: each part that passes takes the next line, and its values are set as the part
/// really passes. The lines were read before the run, so every repeat reads the same ones from the first.
public sealed class ReadLines : PassThrough
{
    private readonly IReadOnlyList<string[]> lines;
    private readonly Action<Part, string[], int> set;
    private readonly EndOfFile atEnd;
    // The lines parts took as they chose their way, to set as they pass: more than one if a part's way passes here again.
    private readonly Dictionary<Part, Queue<int>> taken = [];
    private int next;

    /// <param name="set">Sets the values of a line, given its index from 0.</param>
    public ReadLines(Simulation sim, string key, IReadOnlyList<string[]> lines, Action<Part, string[], int> set, EndOfFile atEnd)
        : base(sim, key, atEnd == EndOfFile.Exit ? 2 : 1)
    {
        if (atEnd == EndOfFile.Rewind && lines.Count == 0) throw new FormatException($"{key}: the file has no lines to read again and again.");
        (this.lines, this.set, this.atEnd) = (lines, set, atEnd);
    }

    /// Lines read so far, counting each time the file was started again.
    public long Read { get; private set; }

    // The part takes its line as it chooses its way, which happens once, so that parts take lines in the order they leave.
    protected internal override int Choose(Part part)
    {
        if (next == lines.Count)
            switch (atEnd)
            {
                case EndOfFile.Exit: return 1;
                case EndOfFile.Ignore: return 0;
                case EndOfFile.Error: throw new FormatException($"{Key}: part {part.Id} found no line left to read. The file has {lines.Count}.");
                default: next = 0; break;
            }
        if (!taken.TryGetValue(part, out var mine)) taken[part] = mine = new();
        mine.Enqueue(next++);
        return 0;
    }

    protected internal override void Passed(Part part)
    {
        if (!taken.TryGetValue(part, out var mine)) return;
        int line = mine.Dequeue();
        if (mine.Count == 0) taken.Remove(part);
        Read++;
        set(part, lines[line], line);
    }
}
