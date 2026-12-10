# Contributing to Crusader DE Tweaker

## Prerequisites

- **Stronghold Crusader: Definitive Edition** installed — the build links against the game's
  BepInEx, SHCDE-SE and Unity assemblies (it does not bundle them).
- **BepInEx 5** and **SHCDE-SE** (by Rawra) installed into the game folder.
- **Visual Studio 2022** or MSBuild, with the **.NET Framework 4.8.1** targeting pack.

The build resolves the game folder through the `$(GameDir)` property (see `Directory.Build.props`),
which defaults to the standard Steam path. If your install is elsewhere, override it — no file edit
needed:

```
msbuild CrusaderDETweaker.csproj /t:Restore,Build /p:Configuration=Release /p:GameDir="D:\...\Stronghold Crusader Definitive Edition"
```

Tomlyn is a NuGet `PackageReference`; Visual Studio restores it automatically, and `.\scripts\build.ps1`
(or `msbuild /t:Restore`) restores it on the command line.

## Quick Start

1. **Read** [CLAUDE.md](CLAUDE.md) - Primary development reference
2. **Build**: `.\scripts\build.ps1` (to `bin\Release\`), then `.\scripts\deploy.ps1` with the game closed
3. **Test**: `.\scripts\launch_game.ps1` → Check console for test results

## Development Workflow

1. Make changes
2. Run `.\scripts\build.ps1 -Deploy` (build to `bin\Release\`, then install into the game; refuses while the game runs)
3. Test in game with `.\scripts\launch_game.ps1`
4. Check BepInEx console / `BepInEx\LogOutput.log` for errors and test output

The core-logic test suites (PropertyHandler, PropertyRegistry, EntityProcessor, CsvHelper, TemplateBaseline, ConfigSync, TeamColors, ApothecaryHealing, LobbyMaxCounts, Economy, GameActionGate, UnitPatch, UnitIdsHits) run automatically on
every game load via `CoreTestRunner.RunAllTests()`, so a launch is also a regression check — look for
`ALL 13 TEST SUITES PASSED`.

Unit tests that need no game: `dotnet test Tests/CrusaderDETweaker.UnitTests` (.NET 9 SDK). They compile the
game-independent plugin files directly and also run the six on-load suites that need no game objects. GitLab CI runs
them on every push and merge request. See [Tests/CrusaderDETweaker.UnitTests/README.md](Tests/CrusaderDETweaker.UnitTests/README.md)
for what is covered and which files still need a refactor to be testable.

Version bumps go in `PluginInfo.cs` and `info.json` (kept equal; `package_release.ps1` / `ship.ps1` refuse a
mismatch). `AssemblyInfo.cs` derives from `PluginInfo.cs`. Releases go through `.\scripts\ship.ps1`.

## Code Style

### File Headers
Every `.cs` file must have an AI dev comment at the top:
```csharp
// Config/Toml/Units/Properties/YourProperty.cs
//
// PURPOSE: Brief description of what this file does.
//
// USAGE:
// - How to use this code
// - Key methods/classes
//
// IMPORTANT FOR AI AGENTS:
// - Critical information about this code
// - Dependencies or order requirements
```

### Patterns
- **PropertyHandler**: Template Method pattern for all properties
- **Registry**: Central registration for property handlers
- **Error Handling**: Use `ErrorHandlingHelper` methods

### Logging
```csharp
Plugin.Logger.LogInfo("Summary");    // High-level status
Plugin.Logger.LogWarning("Issue");   // Potential problems
Plugin.Logger.LogError("Failure");   // Errors
Plugin.Logger.LogDebug("Details");   // Verbose (disabled by default)
```

## Key Documentation

| File | Purpose |
|------|---------|
| [CLAUDE.md](CLAUDE.md) | **Primary AI reference** - architecture, patterns, code examples |
| [DEVELOPER_NOTES.md](DEVELOPER_NOTES.md) | Critical build info, GUID, version, config order |
| [CONFIGURATION_GUIDE.md](CONFIGURATION_GUIDE.md) | Authoritative user-facing config format (all file formats) |
| [docs/shcde-se/API_REFERENCE.md](docs/shcde-se/API_REFERENCE.md) | SHCDE-SE API documentation |
| [scripts/README.md](scripts/README.md) | Build/test script documentation |

## Pull Requests

1. Keep changes focused and small
2. Test in-game before submitting
3. Update documentation if needed
4. Include clear commit messages

## Architecture Overview

See [CLAUDE.md](CLAUDE.md) for:
- Directory structure
- Configuration system tiers
- PropertyHandler system
- Initialization flow
- Key code locations

