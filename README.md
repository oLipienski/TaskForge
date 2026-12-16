# DevOps Task Forge

A Windows desktop app for working with Azure DevOps work items: see what is assigned to you (or to others), edit state and effort inline, track time spent, and get estimates from Claude.

## Features

- **Your work items** across every project in the organisation, or a second mode for items assigned to someone else or to nobody.
- **Filters** by project, state, type and (for other people's items) assignee, plus a search box. Typing an ID and pressing Enter opens any work item.
- **Inline editing** of state, story points, remaining and completed hours. Nothing is sent until you press Save, and a confirmation lists every change first.
- **Detail window** with description, discussion (and adding comments), linked branches, commits and pull requests, related work, and Active / Resolve / Close buttons.
- **Time tracking**: when each state change happened and how many hours you worked on the item while it was Active. Only your working hours count, with the daily lunch break and your meetings taken off. **Set hours** fills Completed and Remaining from that.
- **Hours annotations**: for every task that has been Active, the app saves how the figure was reached (hours inside working time, minus lunch, minus meetings). The annotation stays on your PC and is never posted to Azure DevOps.
- **Meetings from your calendar**: paste the link of your published Outlook calendar once and meeting time, Teams meetings included, is no longer counted as work.
- **Estimates from Claude**: story points and hours for an item, editable before you apply them.
- **Dependency graph** of parent/child, predecessor/successor and related links. Select several rows in the list (Ctrl+click or Shift+click) to graph only those.
- **Options**: your working hours and days, the lunch break, the calendar link, dark mode, and the connection.
- **Group by sprint** and sorting by any column. The app remembers the sort, filters and grouping you left the list with.
- **Offline mode**: the last loaded list is saved on your PC and shown, read-only, when Azure DevOps cannot be loaded. An "Offline" badge and a notice say so, and the app reconnects by itself.
- **Updates**: the app finds new releases on GitHub and installs them with one click.

## Install

Download the latest exe from [Releases](../../releases):

- `DevOpsTaskForge-<version>.exe` runs on any 64-bit Windows 10/11 PC with nothing else to install.
- `DevOpsTaskForge-<version>-needs-dotnet11.exe` is much smaller but needs the [.NET 11 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/11.0).

Run it from wherever you like. The app is not code-signed, so Windows SmartScreen may ask for confirmation the first time.

## Updates

The app checks GitHub for a newer release each time it starts and, when there is one, asks whether to update, showing what changed in every release since yours. Answer No and an **Update to …** button stays in the toolbar; you are asked again at the next start. You can also check under Options → Check for updates. Updating downloads the matching exe from this repository's releases, checks it against the release's size and SHA-256 checksum, replaces the running exe and restarts. The app must be in a folder you can write to.

## First start

1. Click **Set up connection** and enter your organisation (the part after `dev.azure.com/`).
2. Create a Personal Access Token in Azure DevOps with the **Work Items: Read & write** scope and paste it in. Add **Code: Read** if you want pull request titles and commit messages in the detail window.

3. The first time you are connected, the app asks once for your calendar link, with the steps to get it. You can skip this and add the link later under Options → Meetings.

For the estimate button, the app uses [Claude Code](https://claude.com/claude-code) if it is installed and signed in on the PC. Alternatively, paste a Claude API key under Options → Change connection. Estimating sends the work item's title, description and discussion to Claude.

## How worked hours are counted

**Hours since started** is the time a task spent in Active that you could actually work on it:

- only inside your working hours and working days (default Monday to Friday, 09:00–17:00);
- minus the daily lunch break (default 30 minutes from 12:00);
- minus meetings from your calendar, if you gave the app a calendar link.

All three are set under **Options**. Public holidays and leave are not taken off.

Hover the figure, or open the task, to see the sum, for example:

```
12 h in Active inside working hours (Mon–Fri 09:00–17:00)
− 1 h lunch breaks
− 1.75 h meetings
= 9.25 h worked
```

This is the task's annotation. It is saved automatically for every task that has been Active and worked out again when the task is reopened or you change your working hours. For a finished task, meeting time already recorded is kept even if the calendar no longer reaches that far back.

## Meetings

To keep meetings out of the figures, publish your calendar and give the app its link:

1. Open Outlook on the web and go to Settings → Calendar → Shared calendars.
2. Under "Publish a calendar", pick your calendar and "Can view when I'm busy", then click Publish.
3. Copy the **ICS** link (not the HTML one).
4. Paste it into the question the app asks on first start, or under Options → Meetings.

What counts:

- **Taken off:** timed events that show as busy, tentative (including invitations you have not answered) or out of office.
- **Ignored:** all-day events, and events marked free, working elsewhere or cancelled.
- A meeting that overlaps lunch or another meeting is only taken off once.

Good to know: only start and end times are used, never titles. Outlook decides how far back the published calendar goes and refreshes it with a delay. Anyone holding the link can read your calendar, so treat it like a password; some organisations switch calendar publishing off.

## Where settings are stored

Nothing is stored next to the exe.

| What | Where |
| --- | --- |
| Organisation and Azure DevOps token | Windows Credential Manager, entry `DevOpsTaskForge` |
| Claude API key (optional) | Windows Credential Manager, entry `DevOpsTaskForge.Claude` |
| Calendar link (optional) | Windows Credential Manager, entry `DevOpsTaskForge.Calendar` |
| Hours annotations (how each task's worked hours were reached) | `%APPDATA%\DevOpsTaskForge\annotations.json`; never sent to Azure DevOps |
| Working hours, lunch break, dark mode, and whether the calendar question was asked | `%APPDATA%\DevOpsTaskForge\options.json` |
| Which list, sort order and filters you last used | `%APPDATA%\DevOpsTaskForge\view.json` |
| The last loaded lists, for offline mode | `%APPDATA%\DevOpsTaskForge\offline\` |

## Build

Requires the .NET 11 SDK on Windows.

```powershell
dotnet publish DevOpsTaskForge/DevOpsTaskForge.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o dist
```

For a build that runs without .NET installed:

```powershell
dotnet publish DevOpsTaskForge/DevOpsTaskForge.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist-standalone
```

Intermediate build files go to a short folder under `%TEMP%\dtf` (see `Directory.Build.props`), which keeps paths under Windows' 260-character limit.

## Release

Add a section for the new version to [CHANGELOG.md](CHANGELOG.md), then push a tag such as `v1.3.0.0`. The [release workflow](.github/workflows/release.yml) builds both versions and publishes a GitHub release with the two exes and that section as its notes. Editing the changelog later updates the notes of the existing releases.

## Project layout

- `DevOpsTaskForge/` is the WPF app.
- `DevOpsTaskForge.Theming/` holds the light/dark colour helpers used from XAML.
