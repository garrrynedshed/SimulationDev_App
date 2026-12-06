# Simulation analysis window

Process engineering and programming brief, 2026-12-06.

The customer wants to see the distribution of arrivals and graphs of the variables recorded during a simulation. Use collection-block CSVs as the first data source. For arrival analysis place a collector directly after Create and select its event timestamps. A downstream collector measures time between passages at that location.

Offer graphs of observed numeric distributions, empirical cumulative probabilities, categorical counts and recorded values over simulation time. Identify the column, units, repeat and usable observation count. Treat successive event times within each repeat independently, preserve zero-length gaps between simultaneous events, and omit the unknown gap before the first recorded observation. Label pooled observations and keep traces from different runs separate.

Check with two repeats containing arrival times [0, 2, 2, 5] and [1, 5]. Expected observed gaps are 2, 0, 3 and 4 seconds. The mean is 2.25 seconds and half the gaps are at most 2 seconds. Show how missing values and one-event repeats affect the result.
