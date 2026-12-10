# CrusaderDETweaker.UnitTests

Unit tests (layer L1) for the plugin logic that needs no game: they run in a few seconds on any machine with the
.NET 9 SDK and in GitLab CI on every push and merge request (`.gitlab-ci.yml`).

```
dotnet test Tests/CrusaderDETweaker.UnitTests
```

No game, BepInEx, Unity or Script Extender files are needed. The in-game checks are separate: the on-load suites
(`CoreTestRunner`, every launch) and the headless self-test (`scripts/test_headless.ps1`, see CLAUDE.md).

## How it works

- The project compiles plugin source files **directly** (`<Compile Include="..\..\path.cs" />` in the `.csproj`),
  so the tests run the real code, not a copy. Nothing here is compiled into the mod: `CrusaderDETweaker.csproj` lists
  its files one by one, and `LinkedSourcesTests` checks both directions.
- Two test-only stand-ins in `Stubs/` replace the only outside members those files use: `Plugin.Logger` (records
  log lines for assertions) and `BepInEx.Paths.ConfigPath` (a temp folder). `NamespaceStubs.cs` resolves two unused
  `using` directives (`SHCDESE.Interop` in `CsvHelper.cs`, `BepInEx.Logging` in `ErrorHandlingHelper.cs`).
  Game or Script Extender types are never faked: a file that needs one stays out.
- C# 7.3 like the plugin; warnings are errors.

## What is covered

| Area | Plugin files | Tests |
| --- | --- | --- |
| On-load suites that need no game | `Tests/PropertyHandlerTest.cs`, `PropertyRegistryTest.cs`, `EntityProcessorTest.cs`, `CsvHelperTest.cs`, `ConfigSyncTest.cs`, `UnitIdsHitsTest.cs` | `OnLoadSuiteTests` |
| Atomic config writes | `Config/Core/AtomicFileWriter.cs` | `AtomicFileWriterTests` |
| CSV damage matrices | `Config/DamageMatrix/Core/CsvHelper.cs`, `MatrixGenerator.cs`, `MatrixApplicationLoop.cs` | `DamageMatrixCsvTests`, `MatrixGeneratorTests` |
| TOML properties and the `-1` sentinel | `Config/Toml/Core/Handlers/*.cs`, `Helpers/ConfigFileHeaderWriter.cs` | `PropertyHandlerTests` |
| Template baseline (exact revert) | `Config/Core/TemplateBaseline.cs` | `BaselineJournalTests` |
| Host config sync package | `Config/Sync/ConfigSyncCodec.cs` | `ConfigSyncCodecTests` |
| Native code pattern lookup | `Config/Core/GameCode.cs` | `GameCodeTests` (synthetic PE file) |
| Paths, path checks, enum parsing, API error handling | `ConfigPaths.cs`, `MatrixPaths.cs`, `ConfigFileHelper.cs`, `TypeConverter.cs`, `ErrorHandlingHelper.cs` | `ConfigHelperTests` |

## Refactor candidates (not covered yet)

These files hold pure logic next to Script Extender, Unity or native-memory code, so they cannot be compiled here.
Moving the named functions into game-independent files (without changing behaviour) would let this project test them.

| File | Pure part |
| --- | --- |
| `Config/BepInEx/Systems/Handlers/MakeTroopRecruitHook.cs` | `AllowedAmount` (MaxCount and horse cap at recruit time) |
| `Config/Sync/LobbyMaxCounts.cs` | `TryParseValue`, `Parse`, `Encode`, `Label` (lobby MaxCount boxes) |
| `Config/Core/GoodYield.cs` | `Scale` (yield multiplier with per-unit remainder), `ChooseMillerPath` |
| `Config/Core/ApothecaryHealing.cs` | `Parse`, `HealAmount`, `DistanceSquaredToFootprint` |
| `Config/Core/SkirmishStartingTroops.cs` | `Parse` (`ShouldApply` takes a Script Extender enum) |
| `Config/Core/TeamColors.cs` | `TryParse`, `FormatForToml`, `ReadOverrides` (palette code uses Unity colours) |
| `Config/Toml/Units/Properties/RunningPatch.cs`, `Config/DamageMatrix/SiegeProjectile/SiegeProjectilePatch.cs` | `Encode`, `Cell`, `Index` (indexed by Script Extender unit types) |
| `Config/Toml/Units/Properties/ResourceTypeProperties.cs` | `TryParseResource` (WeaponType / ArmorType names) |
| `Tests/TemplateBaselineTest.cs` | all but one check are pure; `Test_RequiresHorse_RestoreClearsSet` uses Script Extender types |

The TeamColors, ApothecaryHealing, LobbyMaxCounts, Economy, GameActionGate and UnitPatch on-load suites use Script
Extender or Unity types too and run only in the game.
