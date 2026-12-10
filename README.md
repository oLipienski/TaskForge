# DevOps Task Forge

A Windows desktop app for working with Azure DevOps work items: see what is assigned to you (or to others), edit state and effort inline, track time spent, and get estimates from Claude.

## Features

- **Your work items** across every project in the organisation, or a second mode for items assigned to someone else or to nobody.
- **Filters** by project, state, type and (for other people's items) assignee, plus a search box. Typing an ID and pressing Enter opens any work item.
- **Inline editing** of state, story points, remaining and completed hours. Nothing is sent until you press Save, and a confirmation lists every change first.
- **Detail window** with description, discussion (and adding comments), linked branches, commits and pull requests, related work, and Active / Resolve / Close buttons.
- **Time tracking**: when each state change happened and how many working hours the item spent in Active. **Set hours** fills Completed and Remaining from that.
- **Estimates from Claude**: story points and hours for an item, editable before you apply them.
- **Dependency graph** of parent/child, predecessor/successor and related links.
- **Options**: your working hours and days, and dark mode.

## Install

Download the latest zip from [Releases](../../releases):

- `DevOpsTaskForge-<version>-win-x64.zip` runs on any 64-bit Windows 10/11 PC with nothing else to install.
- `DevOpsTaskForge-<version>-win-x64-needs-dotnet11.zip` is much smaller but needs the [.NET 11 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/11.0).

Unzip and run `DevOpsTaskForge.exe`. The app is not code-signed, so Windows SmartScreen may ask for confirmation the first time.

## First start

1. Click **Set up connection** and enter your organisation (the part after `dev.azure.com/`).
2. Create a Personal Access Token in Azure DevOps with the **Work Items: Read & write** scope and paste it in. Add **Code: Read** if you want pull request titles and commit messages in the detail window.

For the estimate button, the app uses [Claude Code](https://claude.com/claude-code) if it is installed and signed in on the PC. Alternatively, paste a Claude API key under Options → Change connection. Estimating sends the work item's title, description and discussion to Claude.

## Where settings are stored

Nothing is stored next to the exe.

| What | Where |
| --- | --- |
| Organisation and Azure DevOps token | Windows Credential Manager, entry `DevOpsTaskForge` |
| Claude API key (optional) | Windows Credential Manager, entry `DevOpsTaskForge.Claude` |
| Working hours and dark mode | `%APPDATA%\DevOpsTaskForge\options.json` |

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

Push a tag such as `v1.2.0.0`. The [release workflow](.github/workflows/release.yml) builds both versions and publishes a GitHub release with the two zips.

## Project layout

- `DevOpsTaskForge/` is the WPF app.
- `DevOpsTaskForge.Theming/` holds the light/dark colour helpers used from XAML.
