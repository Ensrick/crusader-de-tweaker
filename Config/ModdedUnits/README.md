# Modded-unit provider settings, contract 1

This extension adds a separate TOML configuration channel for unit packs identified by stable names such as `shc2:ranger`. It allocates no native unit types, writes no shared unit tables, and adds no combat or entity hooks. A unit provider must consume the returned settings and apply them to its exact variant identities.

The active project is `crusader-de-tweaker` version 2.6.5, matching the installed plugin. The separate `crusader-de-tweaker-262` checkout contains 2.6.4 and was not changed. Current installed SHCDE-SE is 1.44. Existing multiplayer-sync edits in the active checkout were preserved.

## Configuration

The location is `BepInEx.Paths.ConfigPath/CrusaderDETweaker/CrusaderDETweaker_ModdedUnits.toml`; it is normally the game's `BepInEx/config/CrusaderDETweaker/` directory. The API exposes its actual `ConfigurationPath`. Existing native unit TOML, global multipliers, CSV matrices and user prices are untouched.

Example after the Ranger provider registers its defaults:

```toml
SchemaVersion = 1

[Units."shc2:ranger"]
Enabled = true
GoldCost = 24
HealthMultiplier = 1.5
MovementPercent = 90
MeleeSource = "CHIMP_TYPE_SWORDSMAN"
RecruitmentGoods = ["STORED_BOWS", "STORED_SWORDS"]
```

The file is created only when absent. A missing registered unit section is appended; existing sections, values, comments and previous bytes are retained. Missing properties inherit the provider's supplied defaults without rewriting the user section. Schema versions other than 1 and malformed supported values reject registration atomically, with a diagnostic; the consumer should keep its own complete defaults. This does not silently downgrade or migrate an unknown schema.

Settings are read once per unit's registration and remain fixed until the process restarts. There is no file watcher or mid-session health reapplication. A disabled unit remains a valid configured identity: `Enabled=false` must prevent **new** recruitment/editor placement/AI creation while preserving units already in saves. The registry itself does not remove or convert entities.

Future unit sections do nothing without a registered provider. Providers can register future entries with `Enabled=false`; the config system does not invent units or register hardcoded pack IDs.

## Reflection-friendly public API

Type: `CrusaderDETweaker.Config.ModdedUnits.ModdedUnitConfigApi`, assembly `CrusaderDETweaker`.

```csharp
public const int ContractVersion = 1;
public static string ConfigurationPath { get; }
public static bool TryRegisterUnit(
    string unitId, IDictionary<string, object> defaults,
    string[] supportedKeys, out string diagnostic);
public static bool TryGetUnit(
    string unitId, out IDictionary<string, object> settings,
    out string diagnostic);
```

Register once at plugin startup, then retrieve the snapshot. Each provider supplies exactly one default for every declared supported key, including `Enabled`. Duplicate unit IDs are rejected. There is no hard reference to the Ranger assembly; a provider can find the installed Tweaker assembly and invoke these signatures through reflection. Do not load a second copy of the Tweaker DLL.

| Key | Returned CLR type | Registry validation | Consumer obligation |
|---|---|---|---|
| `Enabled` | `Boolean` | True/false | Gate only new creation; preserve existing saved identity. |
| `GoldCost` | `Int64` | Integer 0–32767 | Apply only within the exact variant's recruitment transaction and native affordability query. |
| `HealthMultiplier` | `Double` | Finite 0.001–1000 | Define baseline, clamp native overflow, apply once, preserve wound/save semantics; do not stack repeatedly with global multipliers. |
| `MovementPercent` | `Int64` | Integer 1–100 | Apply to exact variant movement; 100 is unchanged baseline speed. Faster movement is not supported by this initial contract. |
| `MeleeSource` | `String` | `CHIMP_TYPE_*` syntax | Validate the actual native enum and use the live source/target melee row before existing multiplier subscribers. |
| `RecruitmentGoods` | `String[]` | Zero to four `STORED_*` strings | Validate real supported native goods, preserve duplicates as quantity, and use native affordability/payment with restoration of shared temporary tables. |

Every read returns a copy, including the goods array. Unsupported user properties remain in the file but are excluded from the returned snapshot and named in the registration diagnostic. The provider should log that diagnostic even on success. No unimplemented field should be represented to the user as an applied setting.

## Initial limits and follow-up

The initial Ranger adapter can use its existing scoped purchase, once-only health, per-unit movement scheduler and before-SE live melee-row resolution. This Tweaker change alone does not activate those settings in Ranger; the provider adapter is a separate integration step owned by that project.

This is an initial properties file, not complete native-config parity. These features remain unimplemented here:

- Variant-to-variant or native-to-variant **per-target melee CSV matrices**, including zero-damage semantics and ordering with global damage multipliers.
- Variant-specific incoming damage/resistance and projectile attribution; the native carrier type alone cannot distinguish a Ranger from an ordinary Archer.
- Per-variant projectile damage, range, firing cadence, armour tables, caps, structure damage, or AI behaviour.
- Multiplayer configuration synchronization/replication. This file is deliberately absent from the current host-sync packet; the Ranger provider must retain its singleplayer gate.
- Runtime reload and versioned migration beyond rejecting unsupported schemas. A future schema must retain saved wounds and existing user values.

Current native Tweaker properties are registered through `UnitPropertyRegistry` and write `eChimps` tables. Damage CSV matrices likewise use native enum rows/columns. Those paths cannot directly express an additive variant sharing Archer's native type. Global multiplier subscribers are already shared event consumers, so providers should resolve variant defaults before that existing pipeline rather than applying a second post-hoc multiplier.

## Validation and staged build

Pure file/registry tests: `dotnet run --project Tests/ModdedUnits/ModdedUnitConfigTests.csproj --configuration Release --verbosity quiet`.

21 September 2026: **54 assertions passed**, covering preserved user bytes/comments/values, partial defaults, disabled/unregistered future entries, exact capability filtering, defensive copies, no hot reload, goods quantities, invalid/schema-mismatch rejection, and invariant culture serialization. Tests use their own temporary directory; no live game configuration is read or written.

The full .NET Framework plugin built successfully with output explicitly redirected to `output/modded-units/`, avoiding the project's normal auto-deploy destination. Staged `CrusaderDETweaker.dll` SHA-256:

`52748704520B19CEB6FC3AEE0DECD405E5E53E3A88F21AA15265E178A87B1E8E`

No installation or game launch was performed for this change. These tests validate configuration behaviour and compilation, not the separate provider's gameplay integration.
