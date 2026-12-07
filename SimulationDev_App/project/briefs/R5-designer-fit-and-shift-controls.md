# R5/R7 native fit and shift controls

Implement the reviewed WPF workflows with existing application visual patterns. Data Analysis saves a fitted distribution, and Create and Process Properties select and summarize saved fits. Add a Sets tab for named Shift Sets and 24-hour rows with overnight and overlap/gap feedback. Add a Control toolbox group and portless Shift Clock on a separate canvas path. Decide gains shift and hour conditions with the existing Yes/No outputs and formula mode. Respect edit locking, keyboard navigation and accessible labels. Fit refits create separate entries and staffing stays independently configured.

Own the WPF files and coordinate public integration APIs with both programmers. Preserve existing changes. Report what was verified in the native application and flag any remaining UI limitations.

Verify the actual controls with an STA WPF acceptance check. The root agent owns the resource test harness entrypoint and is updating tab-order expectations. Keep the new check in a separate file or project, coordinating with the root before touching that entrypoint. The saved-fit picker is planned as a dedicated `FieldKind.Distribution`, with model entries and undoable editor operations. Use the programmer's confirmed final API.

Include native rename and delete controls in the catalog, with clear feedback if a fit is referenced. Invalid shift rows must remain editable with errors displayed so correcting one row does not discard the rest of the draft.
