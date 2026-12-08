# SimulationDev_App

Line Simulator is a Windows desktop application for building and running discrete-event simulation models.

- [Browse the SimulationDev_App project files](./SimulationDev_App)
- [Download Line Simulator for Windows x64](https://github.com/garrrynedshed/SimulationDev_App/releases/latest/download/LineSimulator-win-x64.zip)

Extract the ZIP, open the `LineSimulator` folder, and double-click `LineSimulator.exe`. Keep the extracted files together so the app can launch its simulation worker. The download includes the .NET runtime.

[View releases](https://github.com/garrrynedshed/SimulationDev_App/releases)

## What's new in v4-P2

The three-station logo identifies Line Simulator in Windows and in the application. The header draws the mark as a vector so it stays sharp. All eight simulation toolbar controls, including Undo, Redo and Run, now sit beside it. Drag the Toolbox and Properties dividers to give the model more room. The animation toolbox can also be resized in full and split views.

### Explore the 12 sample models

Open **File → Samples**, choose a model, and use **Run & Watch**. Pause, step, seek or rewind to inspect a recorded event. The [sample guides](./app/Samples/Guides/README.md) explain how to reproduce the examples and compare results.

- **Five-Station Line** shows equipment states and buffer occupancy. **Entity Path** shows a tote traversing a 12-second route and waiting at Inspect. **Batch and Separate** uses a merge tray, a three-part recipe key and a split rack to explain how individual parts travel as a batch.
- The three **Year 5 Emergency Department** variants share clinical artwork and floor-plan cues for comparing patient routes, the fitted ambulance arrival scenario and evening staffing relief.
- **Arrival Analysis**, **Data Collection** and **Distribution Fit** highlight the recording points that produce the data. **Variables and Formulas** shows how order size changes packing time.
- **Fitted Create Arrivals** includes a CSV, a finished model and rebuild instructions. Ten example gaps average 30 seconds. Fit an exponential distribution and enter `EXPO(30)` in Create, or select the saved fit by name. The supplied one-hour run produces 107 departures with seed 1.
- **Indexed Formula Sets** demonstrates `ServiceTime(Mode)`. The index starts at 1. Updating the global variable through Assign changes the formula used at the next evaluation. In the example the express job finishes at 7 seconds and the earlier regular job finishes at its scheduled 10 seconds.

The release also brings forward Variables and Formulas definition blocks, Route timing by duration or by distance and speed, and Batch Maximum Wait. A searchable Formula Builder for selecting attributes and variables is planned.

### Verification

All 12 samples opened from the native Samples menu and passed Step, seek and rewind checks. The nine revised scenes reproduced their baseline Worker results, event traces and CSV outputs. The application passed 1,225 main checks. The desktop header was reviewed at 100% Windows scaling, and all eight toolbar actions fit at the minimum window width.
