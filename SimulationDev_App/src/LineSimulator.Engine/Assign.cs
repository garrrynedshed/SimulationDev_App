namespace LineSimulator.Engine;

/// Executes model actions only once the downstream element accepts the part.
public sealed class Assign(Simulation sim, string key, Action<Part> apply) : PassThrough(sim, key)
{
    protected internal override int Choose(Part part) => 0;
    protected internal override void Passed(Part part) => apply(part);
}
