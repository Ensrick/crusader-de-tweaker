// Config/Toml/Core/ConfigFileHeaderWriter.cs
//
// PURPOSE: Generates standard header comments for TOML config files.
//
// USAGE:
// - WriteHeader(): Called by ConfigGenerator to write file headers
// - Writes property descriptions and usage instructions
// - Different headers for units vs structures
//
// IMPORTANT FOR AI AGENTS:
// - This is a pure utility class - no business logic, just header generation
// - Headers explain what each property does and how to use the config file
// - Extracted from ConfigGenerator to improve modularity
// - Headers are user-facing documentation in the config files themselves
//
using System.Text;

namespace CrusaderDETweaker.Config.Toml.Core
{
    /// <summary>
    /// Writes header comments for TOML configuration files.
    /// 
    /// Generates user-friendly headers that explain:
    /// - What the config file is for
    /// - What each property does
    /// - How to modify values
    /// - Where to find more documentation
    /// 
    /// Used by ConfigGenerator when creating default config files.
    /// </summary>
    internal static class ConfigFileHeaderWriter
    {
        /// <summary>
        /// Write a header comment explaining what this config file is for.
        /// </summary>
        public static void WriteHeader(StringBuilder sb, string entityTypeName)
        {
            sb.AppendLine("# ========================================");
            sb.AppendLine($"# Crusader DE Tweaker - {entityTypeName.ToUpperInvariant()} Configuration");
            sb.AppendLine("# ========================================");
            sb.AppendLine("#");
            if (entityTypeName == "unit")
            {
                sb.AppendLine("# This file allows you to customize game unit properties.");
                sb.AppendLine("# Each section [CHIMP_TYPE_...] contains properties for that specific unit.");
            }
            else
            {
                sb.AppendLine("# This file allows you to customize game structure properties.");
                sb.AppendLine("# Each section [STRUCT_...] contains properties for that specific structure.");
            }
            sb.AppendLine("#");
            sb.AppendLine("# PROPERTY DESCRIPTIONS:");
            sb.AppendLine("#");
            
            if (entityTypeName == "unit")
            {
                WriteUnitHeader(sb);
            }
            else // structure
            {
                WriteStructureHeader(sb);
            }
            
            sb.AppendLine("#");
            sb.AppendLine("# ========================================");
            sb.AppendLine();
        }

        private static void WriteUnitHeader(StringBuilder sb)
        {
            sb.AppendLine("# ========================================");
            sb.AppendLine("# BASIC PROPERTIES");
            sb.AppendLine("# ========================================");
            sb.AppendLine("# Health:        Maximum hit points");
            sb.AppendLine("# Speed:         Movement delay 0-30, smaller = faster (0 = fastest; the Catapult's 6 is the game's slowest).");
            sb.AppendLine("#                Applies to units created from then on; units already on the map or in a save keep theirs.");
            sb.AppendLine("#                Workers, animals, the lord and miners use the game's own speeds while working.");
            sb.AppendLine("#                Engineers keep Speed in every task (Speed + 1 while carrying, like the game's 1 / 2).");
            sb.AppendLine("# *RunSpeedBonus: Knight / Arabian Horseman / Camel Lancer / Heavy Camel extra speed while running.");
            sb.AppendLine("#                HIGHER = faster (the opposite of Speed); game value 2, 0 = walking pace, keep below 32768.");
            sb.AppendLine("# GoldCost:      Recruitment cost in gold (Crusader units only)");
            sb.AppendLine("# WeaponType:    Equipment slot 1 — resource required to recruit (STORED_SWORDS, STORED_BOWS, STORED_CROSSBOWS,");
            sb.AppendLine("#                  STORED_SPEARS, STORED_PIKES, STORED_MACES). \"NONE\" = no weapon needed (gold-only hire, like");
            sb.AppendLine("#                  Arabian mercenaries). Deleting the line does NOT do that: a missing key = \"use game default\".");
            sb.AppendLine("# ArmorType:     Equipment slot 2 — resource required to recruit (STORED_METAL_ARMOUR, STORED_LEATHER_ARMOUR, or \"NONE\")");
            sb.AppendLine("# RequiresHorse: true = hiring needs a free stable horse and the unit occupies that slot until it dies.");
            sb.AppendLine("#                  Add \"RequiresHorse = true\" to any recruitable unit's section - Barracks units are checked by");
            sb.AppendLine("#                  the game, Mercenary Post units (Horse Archer, Camel Lancer, ...) by the mod at hire time.");
            sb.AppendLine("# ShieldHealth:  Shield durability for the Bedouin Demolisher. The game stores it in 16 bits: maximum 65535");
            sb.AppendLine("#                  (a larger value is clamped to 65535 and logged).");
            sb.AppendLine("# GoodYieldMultiplier: Workers only (Woodcutter, Fletcher, Hunter, Quarry Grunt, Pitchman, the four farmers,");
            sb.AppendLine("#                  Miller, Baker, Brewer, Poleturner, Blacksmith, Armourer, Tanner, iron Miner): goods carried back");
            sb.AppendLine("#                  per work cycle, as a multiple of the game's amount. 2 = twice as much, 0.5 = half; fractions");
            sb.AppendLine("#                  add up over the trips (1.25 on 3 goods gives 3, 4, 4, 4). Greater than 0, at most 100.");
            sb.AppendLine("#                  -1 or 1 = the game's amount. The game's productivity bonus is added on top.");
            sb.AppendLine("#                  Quarry Grunt: the load of the quarry's ox (8 stones in the game); the ox leaves only with 8 or");
            sb.AppendLine("#                  more, so below 1 an ox trip still carries 8. Miller: flour per trip (1 in the game).");
            sb.AppendLine("# AttackRange:   Ranged units and siege engines: the farthest they pick a target and shoot, in map tiles.");
            sb.AppendLine("#                  -1 = the game's range (the # Default: comment). Siege engines (Catapult, Trebuchet, Mangonel,");
            sb.AppendLine("#                  Ballista, Arabian Ballista), Slingers, Fire Throwers and Bedouin Ambushers take 1 to 127");
            sb.AppendLine("#                  tiles (more is lowered to 127). Catapults and");
            sb.AppendLine("#                  Trebuchets owned by the computer pick targets in their own code, which AttackRange does not change.");
            sb.AppendLine("# EngageRange:   How far away an idle ranged unit notices an enemy, in map tiles. -1 = the game's value, grown");
            sb.AppendLine("#                  with AttackRange. A unit never walks toward an enemy because of it and never shoots beyond AttackRange.");
            sb.AppendLine("#                  Ballista, Arabian Ballista, Mangonel: how far the engine aims on its own, at most its AttackRange");
            sb.AppendLine("#                  (the # Default: is that distance with the game's values: 85, 54 and 70).");
            sb.AppendLine("# MaxCount:      Limit on units of this type alive at once for the local player.");
            sb.AppendLine("#                  -1 = unlimited (default), 0 = disabled (every spawn removed), >0 = max alive. Excess removed on spawn.");
            sb.AppendLine("#");
            sb.AppendLine("# ========================================");
            sb.AppendLine("# DAMAGE SYSTEM");
            sb.AppendLine("# ========================================");
            sb.AppendLine("# Damage values are configured via CSV matrix files in the DamageMatrices folder:");
            sb.AppendLine("#   - CrusaderDETweaker_MeleeDamage.csv      — unit-vs-unit melee damage");
            sb.AppendLine("#   - CrusaderDETweaker_RangedDamage.csv     — projectile-vs-unit ranged damage");
            sb.AppendLine("#   - CrusaderDETweaker_EunuchAoeDamage.csv  — Eunuch AoE damage");
            sb.AppendLine("#   - CrusaderDETweaker_BallistaDamage.csv   — Ballista projectile damage");
            sb.AppendLine("#   - CrusaderDETweaker_UnitFireDamage.csv   — fire damage taken by units");
            sb.AppendLine("#   - CrusaderDETweaker_BuildingFireDamage.csv — fire damage taken by buildings");
            sb.AppendLine("#   - CrusaderDETweaker_BedouinHeal.csv      — Bedouin Healer heal amounts");
            sb.AppendLine("#");
            sb.AppendLine("# HOW VALUES WORK:");
            sb.AppendLine("#   A value of -1 means \"use the game default\" — the mod leaves that property UNCHANGED.");
            sb.AppendLine("#   Set any other number to override it. The '# Default:' comment after each value shows the");
            sb.AppendLine("#   game's current default and is refreshed every launch.");
            sb.AppendLine("#   (Applies to Health, Speed, GoldCost, ShieldHealth and armor multipliers. WeaponType,");
            sb.AppendLine("#    ArmorType and RequiresHorse are written directly (\"NONE\" removes an equipment requirement).");
            sb.AppendLine("#    MaxCount: see above — there -1 = unlimited.)");
        }

        private static void WriteStructureHeader(StringBuilder sb)
        {
            sb.AppendLine("# Health: Maximum hit points");
            sb.AppendLine("# GoldCost, WoodCost, StoneCost, IronCost, PitchCost: Building costs");
            sb.AppendLine("#   [STRUCT_GOODS_YARD] is the Stockpile: free in the game, it has only these five costs. Placing one");
            sb.AppendLine("#   then costs them like any other building, and the build menu shows the cost.");
            sb.AppendLine("# HousingPopulationSpace: Population capacity (housing structures only)");
            sb.AppendLine("# MaxCount: Limit on buildings of this type placed at once for the local player.");
            sb.AppendLine("#            -1 = unlimited (default), 0 = disabled (every placement removed), >0 = max placed. Excess removed on placement.");
            sb.AppendLine("#");
            sb.AppendLine("# HOW VALUES WORK:");
            sb.AppendLine("#   A value of -1 means \"use the game default\" — the mod leaves that property UNCHANGED.");
            sb.AppendLine("#   Set any other number to override it. The '# Default:' comment shows the game's current");
            sb.AppendLine("#   default, refreshed every launch. (MaxCount: see above — there -1 = unlimited.)");
        }
    }
}

