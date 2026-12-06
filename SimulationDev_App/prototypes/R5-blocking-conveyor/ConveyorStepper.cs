// Independent answer for one conveyor feeding one station, without events: moves every part one second at a time.
// Shares no code with the engine. Whole seconds only; positions are in seconds of belt travel.
public static class ConveyorStepper
{
    /// Times each part enters, reaches the end and leaves.
    public static (int[] Enter, int[] End, int[] Leave) Run(int[] ready, int[] stationSeconds, int travel, int space, int holds, bool partsCloseUp)
    {
        int n = ready.Length, entered = 0, left = 0, stationFreeAt = 0;
        int[] enter = new int[n], end = new int[n], leave = new int[n], position = new int[n];
        for (int t = 0; left < n; t++)
        {
            if (left < entered && position[left] == travel)
            {
                if (end[left] == 0) end[left] = t;
                if (t >= stationFreeAt) { leave[left] = t; stationFreeAt = t + stationSeconds[left]; left++; }
            }
            bool stopped = !partsCloseUp && left < entered && position[left] == travel;
            if (entered < n && ready[entered] <= t && !stopped && entered - left < holds
                && (entered == left || position[entered - 1] >= space))
                enter[entered++] = t;
            if (stopped) continue;
            for (int i = left; i < entered; i++)
                position[i] = Math.Min(position[i] + 1, i == left ? travel : position[i - 1] - space);
        }
        return (enter, end, leave);
    }
}
