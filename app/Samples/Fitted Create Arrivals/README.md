# Fit an arrival function from observed gaps

Choose **File ? Samples ? Fitted Create Arrivals** to run the finished example. You can also open `fitted-create-arrivals.model` with **File ? Open**. To rebuild it, start a new model and connect a Create named Orders to a Dispose named Count arrivals.

1. Open Analysis > Recording analysis and open arrival-gaps.csv. It contains ten synthetic observations. Select Arrival gap (s) and the Distribution fit view. Time (s) is the observation clock. If your own data contains only timestamps, subtract consecutive times within each repeat to obtain gaps.
2. Select Exponential and use seconds. The ten gaps total 300 seconds, so the fitted mean is 30 seconds. This family illustrates independent arrivals at a constant average rate. Inspect the overlay and competing fits before adopting it for real data.
3. Select Orders. In its Properties set Parts arrive to Formula (seconds), First arrival to After the first interval, and enter EXPO(30) for the interval in seconds. The simulator draws a fresh gap before each arrival.
4. To reuse the fit by name instead, choose Save fit to model in the analysis window and name it Observed order gaps. In Orders, select Saved distribution and pick that name. The finished model already includes this catalog entry. The explicit formula in step 3 stores the parameter separately from the catalog.
5. Set the run to 1 hour, warm-up 0, one repeat, seed 1. Run the formula version. The v3_1 panels Worker produced 107 arrivals and 107 departures. The first arrival was at 14.459177 seconds. A different seed can give a different count.

## Watch the fitted arrival clock

Choose **Run → Run & watch repeat 1**. The first order appears at about 14.459 s and the **departed** total in the playback footer advances at that same clock. Select **Step** to step through the next recorded arrivals, or choose **Pause** and drag the clock back to zero. The arrow shows flow direction. Arrival and counting happen at the same instant, and the **next release** countdown changes after each draw. Use **Run simulation** for the complete one-hour results.
