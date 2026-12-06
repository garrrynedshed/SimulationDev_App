// Independent answer for a line with small buffers, without simulating.
// When every duration is exponential the line is a continuous-time Markov chain. This lists every state
// the line can be in and solves the balance equations numerically. It shares no code with the engine,
// only the Line input data and the written rules at the top of Engine.cs.
namespace LineSimulator.Tests;

public static class MarkovLine
{
    private const int Idle = 0, Work = 1, Down = 2, Setup = 3, Blocked = 4;

    public sealed record Solution(double PerHour, int States, int Sweeps, double FlowMismatch);

    public static Solution Solve(Line line)
    {
        var s = line.Stations;
        int n = s.Length;
        if (s.Any(x => !x.Cycle.IsExponential || x.MeanOperatingSecondsToFailure > 0 && !x.Repair.IsExponential
                       || x.ChangeoverEveryParts > 0 && !x.Changeover.IsExponential))
            throw new ArgumentException("Exact solution needs exponential durations.");

        // State vector: n station modes, n-1 buffer levels, n parts-since-changeover counters. 4 bits each.
        int B(int i) => n + i;
        int C(int i) => 2 * n - 1 + i;
        int size = 3 * n - 1;
        if (size > 16 || line.Buffers.Any(b => b > 15) || s.Any(x => x.ChangeoverEveryParts > 16)) throw new ArgumentException("Line too large.");
        ulong Pack(int[] v) { ulong k = 0; for (int i = 0; i < size; i++) k |= (ulong)v[i] << (4 * i); return k; }
        int[] Unpack(ulong k) { var v = new int[size]; for (int i = 0; i < size; i++) v[i] = (int)(k >> (4 * i)) & 15; return v; }

        void Release(int[] v, int i)
        {
            if (i < n - 1) { if (v[i + 1] == Idle) v[i + 1] = Work; else v[B(i)]++; }
            if (s[i].ChangeoverEveryParts > 0 && v[C(i)] == 0) v[i] = Setup; else Pull(v, i);
        }
        void Pull(int[] v, int i)
        {
            if (i == 0) { v[0] = Work; return; }
            if (v[B(i - 1)] > 0) { v[B(i - 1)]--; v[i] = Work; } else v[i] = Idle;
            if (v[i - 1] == Blocked) Release(v, i - 1);
        }

        var index = new Dictionary<ulong, int>();
        var states = new List<ulong>();
        int IndexOf(int[] v)
        {
            ulong k = Pack(v);
            if (!index.TryGetValue(k, out int id)) { index[k] = id = states.Count; states.Add(k); }
            return id;
        }
        var moves = new List<(int From, int To, double Rate)>();
        var outRate = new List<double>();
        var start = new int[size];
        start[0] = Work;
        IndexOf(start);
        for (int from = 0; from < states.Count; from++)
        {
            double total = 0;
            void Move(int[] v, double rate) { moves.Add((from, IndexOf(v), rate)); total += rate; }
            var now = Unpack(states[from]);
            for (int i = 0; i < n; i++)
            {
                var v = (int[])now.Clone();
                if (now[i] == Work)
                {
                    if (s[i].MeanOperatingSecondsToFailure > 0)
                    {
                        var f = (int[])now.Clone();
                        f[i] = Down;
                        Move(f, 1 / s[i].MeanOperatingSecondsToFailure);
                    }
                    if (s[i].ChangeoverEveryParts > 0) v[C(i)] = (v[C(i)] + 1) % s[i].ChangeoverEveryParts;
                    if (i == n - 1 || v[i + 1] == Idle || v[B(i)] < line.Buffers[i]) Release(v, i); else v[i] = Blocked;
                    Move(v, 1 / s[i].Cycle.MeanSeconds);
                }
                else if (now[i] == Down) { v[i] = Work; Move(v, 1 / s[i].Repair.MeanSeconds); }
                else if (now[i] == Setup) { Pull(v, i); Move(v, 1 / s[i].Changeover.MeanSeconds); }
            }
            outRate.Add(total);
        }

        // Gauss-Seidel on the balance equations: flow into each state equals flow out of it.
        int m = states.Count;
        var first = new int[m + 1];
        foreach (var t in moves) first[t.To + 1]++;
        for (int j = 0; j < m; j++) first[j + 1] += first[j];
        var next = (int[])first.Clone();
        var source = new int[moves.Count];
        var rateIn = new double[moves.Count];
        foreach (var t in moves) { int k = next[t.To]++; source[k] = t.From; rateIn[k] = t.Rate; }
        var p = new double[m];
        Array.Fill(p, 1.0 / m);
        int sweep = 0;
        double change = 1;
        while (change > 1e-10)
        {
            if (++sweep > 20000) throw new InvalidOperationException("Exact solution did not converge.");
            change = 0;
            double sum = 0;
            for (int j = 0; j < m; j++)
            {
                double inflow = 0;
                for (int k = first[j]; k < first[j + 1]; k++) inflow += p[source[k]] * rateIn[k];
                double value = inflow / outRate[j];
                change += Math.Abs(value - p[j]);
                p[j] = value;
                sum += value;
            }
            for (int j = 0; j < m; j++) p[j] /= sum;
        }
        // At the true solution every station passes the same number of parts per hour.
        var flow = new double[n];
        for (int j = 0; j < m; j++)
            for (int i = 0; i < n; i++)
                if ((int)(states[j] >> (4 * i) & 15) == Work) flow[i] += p[j] * 3600 / s[i].Cycle.MeanSeconds;
        return new Solution(flow[n - 1], m, sweep, (flow.Max() - flow.Min()) / flow[n - 1]);
    }
}
