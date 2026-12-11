# Changelog

What changed in each release of DevOps Task Forge. The section for a version is also shown on its
[GitHub release](../../releases).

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
