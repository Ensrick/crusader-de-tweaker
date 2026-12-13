// Config/DamageMatrix/CustomUnits/CustomUnitMeleeTable.cs
//
// PURPOSE: The melee damage of units that other mods add (custom units), read from small CSV lists instead of the
//          unit-vs-unit matrix. Pure logic (no game, BepInEx or APIShared types), so the unit tests cover it.
//
// WHY A LIST AND NOT MORE MATRIX ROWS:
//   A custom unit is a "variant" that runs on a native carrier type (a Mamluk on the Heavy Camel, for example).
//   The game's table has one row and one column per native type only, so a variant cannot have its own cell there.
//   Mods come and go; a list with one line per pair needs no column layout, takes lines for units that are not
//   installed (they are skipped and reported) and lets each mod ship its own defaults.
//
// FORMAT (one line per pair; "#" starts a comment; "," or ";" separates fields):
//   Attacker,Defender,Damage
//   xcara.sultansbarracks:mamluk,*,90
//   xcara.sultansbarracks:mamluk,CHIMP_TYPE_KNIGHT,50
//   CHIMP_TYPE_SWORDSMAN,mamluk,50
//   Names: a full unit key "<plugin GUID>:<unit>", a bare unit name when exactly one installed mod has it,
//   a native type (CHIMP_TYPE_KNIGHT or just KNIGHT), or "*" = every other unit. One side must be a custom unit;
//   native-vs-native pairs belong in CrusaderDETweaker_MeleeDamage.csv.
//
// LOOKUP (most specific first): unit vs unit, unit vs type, type vs unit, unit vs *, * vs unit.
//   No line = the carrier's value from the game's table (which CrusaderDETweaker_MeleeDamage.csv may have changed).
//
using System;
using System.Collections.Generic;
using System.Globalization;

namespace CrusaderDETweaker.Config.DamageMatrix.CustomUnits
{
    internal sealed class CustomUnitMeleeTable
    {
        /// <summary>Turns a name from the file into its canonical form: a unit key (isUnit = true), a native type name, or "*".</summary>
        internal delegate bool NameResolver(string name, out string canonical, out bool isUnit, out string reason);

        internal const string Any = "*";

        private sealed class Line
        {
            internal string Source, Attacker, Defender;
            internal int Number, Damage;
        }

        private readonly List<Line> _lines = new List<Line>();
        private readonly Dictionary<string, int> _cells = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<string> _problems = new List<string>();

        /// <summary>Lines read, before name resolution.</summary>
        internal int LineCount => _lines.Count;

        /// <summary>Usable pairs after the last Resolve.</summary>
        internal int Count => _cells.Count;

        /// <summary>Lines that could not be used, with the reason; filled by Add (format) and Resolve (names).</summary>
        internal IReadOnlyList<string> Problems => _problems;

        internal void Clear() { _lines.Clear(); _cells.Clear(); _problems.Clear(); }

        /// <summary>Reads one source. Later sources win over earlier ones for the same pair (user file after mod defaults).</summary>
        internal void Add(string source, IEnumerable<string> lines)
        {
            int n = 0;
            foreach (string raw in lines)
            {
                n++;
                string text = raw;
                int hash = text.IndexOf('#');
                if (hash >= 0) text = text.Substring(0, hash);
                text = text.Trim();
                if (text.Length == 0) continue;
                string[] f = text.Split(new[] { ',', ';' });
                if (f.Length != 3) { _problems.Add($"{source} line {n}: expected Attacker,Defender,Damage"); continue; }
                string a = f[0].Trim(), d = f[1].Trim(), v = f[2].Trim();
                if (a.Equals("Attacker", StringComparison.OrdinalIgnoreCase) && d.Equals("Defender", StringComparison.OrdinalIgnoreCase)) continue;
                if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int damage) || damage < 1)
                { _problems.Add($"{source} line {n}: damage '{v}' must be a whole number of at least 1"); continue; }
                _lines.Add(new Line { Source = source, Number = n, Attacker = a, Defender = d, Damage = damage });
            }
        }

        /// <summary>Resolves every name again (the set of installed units may have grown) and rebuilds the pairs.</summary>
        internal void Resolve(NameResolver resolve)
        {
            _cells.Clear();
            _problems.RemoveAll(p => p.StartsWith("name:", StringComparison.Ordinal));
            foreach (var line in _lines)
            {
                if (!Side(resolve, line, line.Attacker, out string a, out bool aUnit) ||
                    !Side(resolve, line, line.Defender, out string d, out bool dUnit)) continue;
                if (!aUnit && !dUnit)
                {
                    _problems.Add($"name: {line.Source} line {line.Number}: one side must be a custom unit " +
                        "(native types and * against each other belong in CrusaderDETweaker_MeleeDamage.csv)");
                    continue;
                }
                _cells[a + "|" + d] = line.Damage;
            }
        }

        private bool Side(NameResolver resolve, Line line, string name, out string canonical, out bool isUnit)
        {
            isUnit = false;
            if (name == Any) { canonical = Any; return true; }
            if (resolve(name, out canonical, out isUnit, out string reason)) return true;
            _problems.Add($"name: {line.Source} line {line.Number}: {reason}");
            return false;
        }

        /// <summary>Damage for one hit, or false when no line covers the pair. Unit keys may be null (a native unit).</summary>
        internal bool TryGet(string attackerUnit, string attackerType, string defenderUnit, string defenderType, out int damage)
        {
            damage = 0;
            if (_cells.Count == 0 || (attackerUnit == null && defenderUnit == null)) return false;
            if (attackerUnit != null && defenderUnit != null && _cells.TryGetValue(attackerUnit + "|" + defenderUnit, out damage)) return true;
            if (attackerUnit != null && _cells.TryGetValue(attackerUnit + "|" + defenderType, out damage)) return true;
            if (defenderUnit != null && _cells.TryGetValue(attackerType + "|" + defenderUnit, out damage)) return true;
            if (attackerUnit != null && _cells.TryGetValue(attackerUnit + "|" + Any, out damage)) return true;
            if (defenderUnit != null && _cells.TryGetValue(Any + "|" + defenderUnit, out damage)) return true;
            return false;
        }
    }
}
