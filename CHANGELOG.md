# Changelog

What changed in each release of DevOps Task Forge. The section for a version is also shown on its
[GitHub release](../../releases).

## 1.4.0.0 - 2026-12-16

### Added
- **Offline mode**: each time a list loads, a copy is saved on your PC. When Azure DevOps cannot be loaded (no network, an outage, or a refused sign-in), the saved copy is shown instead, with an "Offline" badge in the title bar and a notice saying when the copy was saved and why the load failed.
- While offline the list is read-only, "Hours since started" comes from the saved annotations, and the app checks every 30 seconds and reloads by itself when Azure DevOps answers again. "Try again" in the notice does it at once.

### Notes
- A copy exists only after the list has loaded once with this version.
- Detail windows, the dependency graph and opening an item by ID still need the connection.

## 1.3.0.0 - 2026-12-12

### Added
- **Group by sprint**: a tick box in the filter row groups the list under sprint headings with the number of items in each. Click a heading to fold it; lists of more than 150 items start folded.
- **Changelog in the update question**: when a newer version is found, the dialog shows what changed in every release since yours.
- **Sort arrows**: the column the list is sorted by is marked with an arrow showing the direction.
- **Remembered view**: the sort, the project, state, type and assignee filters, "Show closed", "Group by sprint" and the chosen list are kept between runs. The search box is not.
- **Loading indicators**: spinners show while work items, comments, time tracking, links, the calendar or an update are loading, and while a save or a connection check is running.

### Changed
- **New window frame**: every window has its own title bar that matches the light or dark theme, instead of the standard Windows one.
- **More compact windows**: the search box and buttons of the main window, and the buttons of the detail and graph windows, are now in the title bar.
- The list is sorted by ID, newest first, until you choose another order.
- "Show closed" moved to the filter row.

### Fixed
- The list no longer flashes white while it refreshes or saves, which was most visible in dark mode.

### Notes
- Hovering the maximise button no longer shows the Windows 11 snap layouts; dragging a window to a screen edge and Win+arrow keys still work.

## 1.2.1.0 - 2026-12-11

### Fixed
- Selected rows in the list are now highlighted in blue, in light and dark mode, so you can see what "Graph of N selected" will include.
- Rows with unsaved changes (yellow) and rows whose save failed (red) show their colour again; it was not being painted.

## 1.2.0.0 - 2026-12-11

### Added
- Select several work items in the list (Ctrl+click, Shift+click or Ctrl+A) and open a dependency graph of only those. The graph shows the selected items and the links between them; an item with no link to the others is still drawn.

## 1.1.0.0 - 2026-12-11

### Added
- **Lunch break**: a daily break (30 minutes from 12:00 by default, set in Options) is no longer counted as working time.
- **Meetings from your calendar**: paste the link of a published Outlook calendar and meeting time, Teams meetings included, is taken off the worked hours. Busy, tentative and out-of-office events count; all-day, free and cancelled ones do not.
- **First-start question** for the calendar link, with the steps to get it. It is asked once and can be skipped.
- **Hours annotations**: for every task that has been Active, the app saves how its worked hours were reached (hours inside working time, minus lunch, minus meetings). Annotations stay on your PC and are never posted to Azure DevOps.
- **Updates**: the app checks GitHub for a newer release at every start and asks whether to install it. Options has a "Check for updates" button and shows the current version.

### Changed
- "Hours since started", Time tracking and Set hours now use the worked hours after lunch and meetings are taken off.
- The tooltip on "Hours since started" and the detail window show the sum behind the figure.

### Notes
- 1.0.0.0 cannot update itself. Download this version by hand once; later versions are offered by the app.

## 1.0.0.0 - 2026-12-10

First release.

- Work items assigned to you across every project in the organisation, and a second mode for items assigned to others or to nobody.
- Filters by project, state, type and assignee, a search box, and opening any work item by ID.
- Inline editing of state, story points, remaining and completed hours, with a confirmation that lists every change before saving.
- Detail window with description, discussion (and adding comments), linked branches, commits and pull requests, related work, and Active / Resolve / Close buttons.
- Time tracking from the state history: working hours spent in Active, and **Set hours** to fill Completed and Remaining from it.
- Story point and hour estimates from Claude, editable before they are applied.
- Dependency graph of parent/child, predecessor/successor and related links.
- Options for working hours and days, and dark mode.
