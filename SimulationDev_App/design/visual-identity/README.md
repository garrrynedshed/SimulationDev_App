# Shiftloom identity study

Open `preview.html` directly in a modern browser. The page includes its artwork, type fallbacks, styles and playback code. Shiftloom is the working name for this study. QueueWorks Studio and CycleTrace are alternate names. The product naming decision is open.

## Mark and type

The dark folded shuttle crosses three ascending strips. Gaps keep the crossing legible in a single ink. Draw `Shiftloom.LoomWarp` first in forest green (#163F32), then `Shiftloom.LoomWeft` in leaf green (#5E8138), on a shared 62 × 60 artboard. For single-color reproduction, use the same brush for both pieces. The preview pairs the mark with a tightly set Bahnschrift wordmark. Use the mark alone when there is insufficient room for the full name.

## WPF geometry

`Geometry.xaml` is a standalone ResourceDictionary. For a WPF prototype, include it as a Page resource and merge it using its project-relative URI. The six element keys use a 32 × 32 coordinate space. Draw with a 1.8-unit stroke, round joins and round end caps. Use a shared artboard when scaling so every icon retains its optical margins.

```xml
<Viewbox Width="32" Height="32">
    <Canvas Width="32" Height="32">
        <Path Data="{StaticResource Shiftloom.Station}" Stroke="#275B4B"
              StrokeThickness="1.8" StrokeStartLineCap="Round"
              StrokeEndLineCap="Round" StrokeLineJoin="Round"/>
    </Canvas>
</Viewbox>
```

| Key suffix | Placement and data label |
| --- | --- |
| Station | Fixed press frame. Show station name and current state. |
| Part | Move the whole glyph. Show part ID and current location. |
| Buffer | Fixed rack inside a dashed boundary. Label occupied slots and capacity in parts. |
| Conveyor | Rollers establish transport direction together with part movement. Label the conveyor name and the part's location in text. |
| Operator | Fixed roster symbol or positioned resource. Label operator ID and assignment. |
| Forklift | Position the carriage along its assigned route. Label vehicle ID and load. |

Prefix each suffix with `Shiftloom.`. The operator and forklift are library assets for future scenes.

## Playback contract

One simulated second takes one wall-clock second at 1×. Playback begins paused. Step adds one simulated second. Scrubbing selects a time and pauses. Playback ends at 8 s and Replay returns to 0 s. A hidden tab pauses. All labels and positions derive from the same simulation time.

| Time | P-01 | Buffer B | Press A |
| --- | --- | --- | --- |
| 0 to <2 s | Staged in B | 1 / 2 parts | Waiting for parts |
| 2 to <6 s | On conveyor C, linear transit | 0 / 2 parts | Waiting for parts |
| 6 to <8 s | In press A | 0 / 2 parts | Working |
| 8 s | Completed | 0 / 2 parts | Waiting for parts |

Instantaneous handoffs snap at the event boundary. Only a timed transport segment interpolates. With reduced motion enabled, the part occupies one fixed location per segment and jumps on handoff. The clock, event timing and labels still update. Station fills follow the existing design guide: solid green for working, red vertical stripes for breakdown, blue horizontal stripes for changeover, white for waiting and gray diagonal stripes for blocking. Always pair the treatment with its state text.
