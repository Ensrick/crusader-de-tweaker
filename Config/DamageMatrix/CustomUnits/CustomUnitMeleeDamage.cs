// Config/DamageMatrix/CustomUnits/CustomUnitMeleeDamage.cs
//
// PURPOSE: Applies CustomUnitMeleeTable in the game: melee hits by or on units that other mods add (APIShared unit
//          variants) get their own damage, without a code change here per unit or per mod.
//
// SOURCES (later wins for the same pair):
//   1. Defaults a mod ships: BepInEx\plugins\<its folder>\CrusaderDETweaker\CustomUnitMeleeDamage.csv (sorted by path).
//   2. The user's file: {config}\DamageMatrices\CrusaderDETweaker_CustomUnitMeleeDamage.csv (host-synced in multiplayer).
//
// HOW A HIT IS CHANGED:
//   OnUnitTakeMeleeDamage Pre with Damage == 0 means the game is about to take its own table value. When a line covers
//   the pair, Damage is set to it, so UnitMeleeDamageTakenMultiplier (subscribed after this) still scales it. A Damage
//   another mod already set (> 0) is left alone, so mods that add extra hits (a charge bonus, for example) stay on top.
//
// NAMES are resolved against APIShared's unit catalog when the file is (re)loaded and again whenever the number of
// registered units changes, so units registered after the Tweaker loaded still match.
//
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CrusaderDETweaker.Config.Core;
using CrusaderDETweaker.Config.DamageMatrix.Core;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;

namespace CrusaderDETweaker.Config.DamageMatrix.CustomUnits
{
    internal static unsafe class CustomUnitMeleeDamage
    {
        internal const string ModDefaultsFolder = "CrusaderDETweaker";
        internal const string ModDefaultsFileName = "CustomUnitMeleeDamage.csv";
        private const int LoggedHits = 12;

        private static readonly CustomUnitMeleeTable Table = new CustomUnitMeleeTable();
        private static readonly object Gate = new object();
        private static volatile bool _hasLines;
        private static int _resolvedAt = -1, _logged;
        private static bool _subscribed;
        private static readonly HashSet<string> Reported = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Writes the user's file once, with an explanation and no active lines; an existing file is never changed.</summary>
        internal static void GenerateDefault()
        {
            string path = MatrixPaths.CustomUnitMeleeDamage;
            if (File.Exists(path)) return;
            var sb = new StringBuilder();
            sb.Append("# Melee damage of units that other mods add (APIShared unit variants). One line per pair; later lines win.\n");
            sb.Append("# Names: full unit key <plugin GUID>:<unit>, or the bare unit name while only one installed mod has it,\n");
            sb.Append("# a native type (CHIMP_TYPE_KNIGHT or KNIGHT) or * (every other unit). One side must be a custom unit.\n");
            sb.Append("# Mods may ship defaults in BepInEx\\plugins\\<mod>\\CrusaderDETweaker\\CustomUnitMeleeDamage.csv; lines here win.\n");
            sb.Append("# Lookup: unit vs unit, unit vs type, type vs unit, unit vs *, * vs unit; nothing = the carrier's value.\n");
            sb.Append("# Example: xcara.sultansbarracks:mamluk,CHIMP_TYPE_KNIGHT,50\n");
            sb.Append("Attacker,Defender,Damage\n");
            AtomicFileWriter.WriteIfChanged(path, sb.ToString());
            Plugin.Logger.LogInfo($"[CustomUnits] Created {path}");
        }

        /// <summary>(Re)reads every source. Called with the other matrices (launch, host sync, re-apply).</summary>
        internal static void Reload()
        {
            lock (Gate)
            {
                Table.Clear();
                Reported.Clear();
                foreach (string file in ModDefaultFiles())
                    Read(file, "mod defaults " + Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file))));
                Read(MatrixPaths.CustomUnitMeleeDamage, Path.GetFileName(MatrixPaths.CustomUnitMeleeDamage));
                _resolvedAt = -1;
                _logged = 0;
                ResolveIfNeeded();
                _hasLines = Table.LineCount > 0;
            }
        }

        private static IEnumerable<string> ModDefaultFiles()
        {
            string root = global::BepInEx.Paths.PluginPath;
            if (!Directory.Exists(root)) return Enumerable.Empty<string>();
            return Directory.GetFiles(root, ModDefaultsFileName, SearchOption.AllDirectories)
                .Where(f => string.Equals(Path.GetFileName(Path.GetDirectoryName(f)), ModDefaultsFolder, StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
        }

        private static void Read(string file, string source)
        {
            if (!File.Exists(file)) return;
            try { Table.Add(source, File.ReadAllLines(file)); }
            catch (Exception ex) { Plugin.Logger.LogWarning($"[CustomUnits] {file} could not be read: {ex.Message}"); }
        }

        // Called under Gate.
        private static void ResolveIfNeeded()
        {
            int count = CustomUnitCatalog.Count;
            if (count == _resolvedAt) return;
            _resolvedAt = count;
            Table.Resolve(ResolveName);
            // Mods register their units after the Tweaker has read its files: stay quiet until one did.
            if (count == 0) return;
            Plugin.Logger.LogInfo($"[CustomUnits] Melee damage: {Table.Count} pair(s) for {count} registered unit(s).");
            foreach (string p in Table.Problems)
                if (Reported.Add(p)) Plugin.Logger.LogWarning("[CustomUnits] " + (p.StartsWith("name: ", StringComparison.Ordinal) ? p.Substring(6) : p));
        }

        private static bool ResolveName(string name, out string canonical, out bool isUnit, out string reason)
        {
            canonical = null; isUnit = false;
            if (Enum.TryParse(name, true, out eChimps t) && Enum.IsDefined(typeof(eChimps), t) && !name.All(char.IsDigit) ||
                Enum.TryParse("CHIMP_TYPE_" + name, true, out t) && Enum.IsDefined(typeof(eChimps), t))
            { canonical = t.ToString(); reason = string.Empty; return true; }
            if (CustomUnitCatalog.TryResolve(name, out string key, out reason)) { canonical = key; isUnit = true; return true; }
            return false;
        }

        /// <summary>Subscribes once; must run before MeleeDamageMultiplierHandler.Subscribe so the multiplier scales the result.</summary>
        internal static void Subscribe()
        {
            if (_subscribed) return;
            _subscribed = true;
            UnitR3EventHooks.OnUnitTakeMeleeDamage.Observable
                .Where(args => args.Phase == EventHookPhase.Pre)
                .Subscribe(OnHit);
        }

        private static void OnHit(UnitTakeDamageByMeleeEventArgs args)
        {
            if (!_hasLines || args.Damage != 0) return;
            try
            {
                if (CustomUnitCatalog.Count != _resolvedAt) lock (Gate) ResolveIfNeeded();
                var api = GameUnitManagerAPI.Instance;
                int a = args.AttackingUnitId, d = args.DamagedUnitId;
                if (!api.TryGetUnitById(a, out GameUnit* ua) || ua == null || !api.TryGetUnitById(d, out GameUnit* ud) || ud == null) return;
                string ka = CustomUnitCatalog.KeyOf(a, ua->r_GlobalId), kd = CustomUnitCatalog.KeyOf(d, ud->r_GlobalId);
                if (ka == null && kd == null) return;
                eChimps ta = api.GetType(a), td = api.GetType(d);
                if (!Table.TryGet(ka, ta.ToString(), kd, td.ToString(), out int damage)) return;
                args.Damage = damage;
                if (_logged < LoggedHits)
                {
                    _logged++;
                    Plugin.Logger.LogInfo($"[CustomUnits] unit {a} ({ka ?? ta.ToString()}) hits unit {d} ({kd ?? td.ToString()}): " +
                        $"{damage} instead of the table's {api.GetMeleeDamageFromTo(ta, td)}.");
                }
            }
            catch (Exception ex)
            {
                if (_logged++ < LoggedHits) Plugin.Logger.LogError($"[CustomUnits] melee hit could not be adjusted: {ex.Message}");
            }
        }
    }
}
