namespace LineSimulator.Model;

internal sealed class CollectionExport(ModelDoc doc, string directory) : IDisposable
{
    public string Staging { get; } = Path.Combine(Path.GetTempPath(), "line-csv-" + Guid.NewGuid().ToString("N"));

    public void Prepare()
    {
        // If creation fails, each writer reports the failure with its block's name.
        try { Directory.CreateDirectory(Staging); }
        catch (Exception ex) when (CollectionRepeat.FileError(ex)) { }
    }

    public void Publish(RunResult result, CancellationToken stop)
    {
        var prepared = new List<(Element Block, string Temporary, string Destination)>();
        try
        {
            foreach (var block in doc.Elements.Where(e => e.Type == CollectionBlock.Key && !result.CsvErrors.ContainsKey(e.Id)))
            {
                string destination = CollectionBlock.Destination(block, directory);
                string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    prepared.Add((block, temporary, destination));
                    int repeats = block.Choice("csvRepeats") == "all" ? (int)doc.Setting("repeats") : 1;
                    var buffer = new byte[65536];
                    for (int r = 1; r <= repeats; r++)
                    {
                        using var rows = File.OpenRead(CollectionRepeat.Segment(Staging, block, r));
                        int count;
                        while ((count = rows.Read(buffer)) > 0)
                        {
                            stop.ThrowIfCancellationRequested();
                            stream.Write(buffer, 0, count);
                        }
                    }
                }
                catch (Exception ex) when (CollectionRepeat.FileError(ex)) { result.CsvErrors[block.Id] = CollectionRepeat.Message(block, ex); }
            }

            // Cancellation is accepted until the first rename. Once committing, finish and return the results.
            stop.ThrowIfCancellationRequested();
            foreach (var file in prepared.Where(f => !result.CsvErrors.ContainsKey(f.Block.Id)))
                try { File.Move(file.Temporary, file.Destination, true); }
                catch (Exception ex) when (CollectionRepeat.FileError(ex)) { result.CsvErrors[file.Block.Id] = CollectionRepeat.Message(file.Block, ex); }
        }
        finally
        {
            foreach (var file in prepared)
                try { File.Delete(file.Temporary); }
                catch (Exception ex) when (CollectionRepeat.FileError(ex)) { result.CsvErrors[file.Block.Id] = ex.Message; }
        }
    }

    public void Dispose()
    {
        try { if (Directory.Exists(Staging)) Directory.Delete(Staging, true); }
        catch (Exception ex) when (CollectionRepeat.FileError(ex)) { } // an external lock can delay OS temp cleanup
    }
}
