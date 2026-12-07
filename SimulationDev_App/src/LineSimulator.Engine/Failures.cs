namespace LineSimulator.Engine;

/// What a resource does when a failure comes while parts are at work on it, as Arena's failure rules.
public enum FailureRule
{
    /// The down time starts at once. The parts at work finish, and the resource is down for what is left of it.
    Ignore,
    /// No other part starts. The parts at work finish, and the down time starts once the resource is free.
    Wait,
    /// The parts at work in a Process stop at once, and finish their remaining time after the repair, ahead of the parts
    /// that came after them. Parts that hold units in any other way, or whose work is done, finish first, as with Ignore.
    Preempt
}

/// Arena's Failure, for one resource. Times are in microseconds.
/// <param name="DownTime">How long each failure lasts, drawn as it starts.</param>
/// <param name="UpTime">A time failure: the time to the failure, from the start or from the end of the last repair. Null
/// for a count failure.</param>
/// <param name="Uses">A count failure: how many times parts give the resource back before it fails, from the start or from
/// the end of the last repair. Null for a time failure.</param>
/// <param name="OnlyWhileBusy">The up time counts only while at least one unit is busy, as Arena's Uptime in this State only:
/// Busy.</param>
public sealed record FailurePlan(Func<long> DownTime, Func<long>? UpTime = null, Func<long>? Uses = null, bool OnlyWhileBusy = false,
    FailureRule Rule = FailureRule.Ignore);

/// A failure of one resource. When it comes, every unit of the resource goes down until the repair ends, as in Arena.
public sealed class ResourceFailure
{
    private enum State
    {
        Up,
        /// A count failure, due at this moment: an event applies it outside the release that made it due.
        Coming,
        /// The Wait rule: the parts at work finish first.
        Waiting,
        Down
    }

    private readonly Simulation sim;
    private readonly FailurePlan plan;
    private State state;
    private object? ticket;
    private long usesLeft, upLeft, countingSince = -1, downSince;

    public ResourceFailure(Resource resource, FailurePlan plan)
    {
        if (plan.UpTime == null == (plan.Uses == null))
            throw new ArgumentException("A failure comes either after an up time or after a number of uses.", nameof(plan));
        if (plan.OnlyWhileBusy && plan.UpTime == null) throw new ArgumentException("Only an up time can count while busy.", nameof(plan));
        (Resource, this.plan, sim) = (resource, plan, resource.Simulation);
        resource.Add(this);
    }

    public Resource Resource { get; }
    /// This failure holds the resource down now.
    public bool IsDown => state == State.Down;

    /// At the start of the run, and as each repair ends.
    /// <param name="repairedAtOnce">The repair took no time: an up time of 0 would fail the resource again and again, at once.</param>
    internal void BeginUp(bool repairedAtOnce = false)
    {
        state = State.Up;
        countingSince = -1;
        if (plan.Uses != null)
        {
            usesLeft = plan.Uses();
            if (usesLeft < 1) throw new FormatException($"{Resource.Key}: the number of uses before a failure came out as {usesLeft}. It must be 1 or more.");
            return;
        }
        long up = Time(plan.UpTime!, "up time");
        if (up == 0 && repairedAtOnce)
            throw new FormatException($"{Resource.Key}: a failure's up time and down time both came out as 0 at {sim.Seconds:0.###} s, so the resource would fail again and again without time passing.");
        if (!plan.OnlyWhileBusy) Schedule(up);
        else
        {
            upLeft = up;
            if (Resource.Busy > 0) StartCounting();
        }
    }

    private long Time(Func<long> draw, string what)
    {
        long time = draw();
        return time >= 0 ? time : throw new FormatException($"{Resource.Key}: a failure's {what} came out as {time / 1e6:0.###} s. Times cannot be negative.");
    }

    private void Schedule(long delay)
    {
        var mine = ticket = new object();
        sim.ScheduleFailure(delay, Resource.Key, () => { if (ReferenceEquals(mine, ticket)) Fire(); });
    }

    private void StartCounting()
    {
        countingSince = sim.Now;
        Schedule(upLeft);
    }

    /// The resource became busy, or free.
    internal void BusyChanged()
    {
        if (!plan.OnlyWhileBusy || state != State.Up) return;
        if (Resource.Busy > 0)
        {
            if (countingSince < 0) StartCounting();
        }
        else if (countingSince >= 0)
        {
            upLeft -= sim.Now - countingSince;
            countingSince = -1;
            ticket = null;
        }
    }

    /// Parts gave units back. Units taken from a part by a preemption are not a use.
    internal void Released(bool used)
    {
        if (state == State.Waiting && Resource.Busy == 0)
        {
            Resource.Hold(-1);
            GoDown();
        }
        else if (used && plan.Uses != null && state == State.Up && --usesLeft == 0)
        {
            // No part may start in the meantime.
            state = State.Coming;
            Resource.Hold(1);
            Schedule(0);
        }
    }

    private void Fire()
    {
        ticket = null;
        switch (state)
        {
            case State.Down:
                BeginUp(repairedAtOnce: sim.Now == downSince);
                Resource.Repaired();
                break;
            case State.Coming:
                Resource.Hold(-1);
                Fail();
                break;
            default:
                countingSince = -1;
                Fail();
                break;
        }
    }

    private void Fail()
    {
        if (Resource.Busy == 0 || plan.Rule == FailureRule.Ignore) GoDown();
        else if (plan.Rule == FailureRule.Wait)
        {
            state = State.Waiting;
            Resource.Hold(1);
        }
        else
        {
            // Down first, so that the units the stopped parts give back go to no one else.
            GoDown();
            sim.ResourceRequests.Preempt(Resource);
        }
    }

    private void GoDown()
    {
        state = State.Down;
        downSince = sim.Now;
        Resource.GoDown();
        Schedule(Time(plan.DownTime, "down time"));
    }
}
