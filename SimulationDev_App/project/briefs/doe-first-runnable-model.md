# First runnable Arena model

The customer wants to open a Smarts resource-set DOE in the Windows app, simulate it, and compare the two engines for personal research. The first supported input is the installed version of Using Resource Sets. Keep the source file read-only. Load a native model users can inspect, run and save separately.

The customer clarified that the application must transfer the legacy model's logic and functions. Translate the supported operations, connections, expressions, units and settings from the actual source. The example specifies a time-zero first order, exponential interarrivals averaging one minute, one FIFO queue, cyclic choice among five available individual operators, triangular service of 0.5, 1 and 1.5 minutes, release of the chosen operator and an eight-hour horizon. Those values are test expectations. Changing a supported parameter in the source must change the native model. Identify unsupported logic before offering a run.

Verify the normal Open and Run path, entity conservation and individual allocation under contention. Report arrivals, completions, throughput and member counts against the Arena reference. Use repeated runs to quantify sampling variation. Keep observed single-run differences visible. A successful fixture import establishes support for this version of this example.
