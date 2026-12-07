# Native ED waiting capacity and staffing schedules

The customer requests waiting-room chair capacity and the Concordia team's doctor and nurse shift schedules in the native ED model, a student test at years one through five, and a programmer assessment of an alternate floor-area sizing model.

Use the team's report at `C:/Users/gnach/Downloads/IISE Simulation Competition Report 2026 Concordia.pdf`, especially section 4.2. It gives doctor windows 07:00–15:00, 15:00–23:00, 23:00–07:00 and nurse windows 07:00–19:00, 09:00–21:00, 11:00–23:00, 15:00–03:00. Check the report for chair counts and staffing allocations. Distinguish any chosen counts, off-hours coverage, and shift-end care policy from sourced inputs.

Implement reusable repeating daily Resource staffing shifts with additive overlaps and overnight wrapping, effective on the simulation clock. Active tasks keep their units to finish at shift end. Waiting tasks start when coverage returns, and vacant units are never negative. Include schedule controls and saved-model compatibility. Coordinate the exact model format immediately with the student model author before implementation.

Use finite internal and external waiting chair resources with visible queued overflow and release seats on leaving the applicable wait. Keep prior ED models intact and use the full study model for annual demand tests. Doctor counts can be revised at two-year boundaries and nurses checked each year. Report both occupied seats and overflow. Show which date/hour anchors the schedule, preserve reproducibility, and retain existing ED route playback.

Assess a separate footprint scenario using net usable floor area, chair footprint plus clearance, and an editable square-foot occupancy factor with seats reserved for companions or unseated occupants. An assumed factor is for planning sensitivity. Site-specific code, clear exits, accessibility, and circulation require actual dimensions and a jurisdiction-specific review. Report technical options with assumptions. Verify regressions and publish in a separate application folder.
