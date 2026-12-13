// Tests/CrusaderDETweaker.UnitTests/CustomUnitMeleeTableTests.cs
//
// PURPOSE: Config/DamageMatrix/CustomUnits/CustomUnitMeleeTable.cs, the melee damage of units other mods add.
//          Pins: the line format, later sources winning, the lookup order, and that unknown or ambiguous names are
//          skipped with a reason (the lines stay usable once the unit is installed).
//
using System.Collections.Generic;
using System.Linq;
using CrusaderDETweaker.Config.DamageMatrix.CustomUnits;
using Xunit;

namespace CrusaderDETweaker.UnitTests
{
    public class CustomUnitMeleeTableTests
    {
        private const string Mamluk = "xcara.sultansbarracks:mamluk", Other = "ensrick.byzantine:mamluk", Qara = "xcara.sultansbarracks:qaraghulam";

        // Stand-in for APIShared's catalog: two mods both have a "mamluk".
        private static readonly HashSet<string> Installed = new HashSet<string> { Mamluk, Other, Qara };

        private static bool Resolve(string name, out string canonical, out bool isUnit, out string reason)
        {
            canonical = null; isUnit = false; reason = "";
            if (name.StartsWith("CHIMP_TYPE_")) { canonical = name; return true; }
            if (Installed.Contains(name)) { canonical = name; isUnit = true; return true; }
            var hits = Installed.Where(k => k.EndsWith(":" + name)).ToList();
            if (hits.Count == 1) { canonical = hits[0]; isUnit = true; return true; }
            reason = hits.Count == 0 ? $"No installed mod registered the unit '{name}'." : $"'{name}' is registered by {hits.Count} mods";
            return false;
        }

        private static CustomUnitMeleeTable Table(params string[] lines)
        {
            var t = new CustomUnitMeleeTable();
            t.Add("test", lines);
            t.Resolve(Resolve);
            return t;
        }

        [Fact]
        public void Header_comments_and_blank_lines_are_ignored()
        {
            var t = Table("# comment", "Attacker,Defender,Damage", "", Mamluk + ",*,90 # trailing comment");
            Assert.Equal(1, t.Count);
            Assert.Empty(t.Problems);
        }

        [Fact]
        public void Lookup_prefers_the_most_specific_line()
        {
            var t = Table(Mamluk + ",*,90", Mamluk + ",CHIMP_TYPE_KNIGHT,50", Mamluk + ";" + Qara + ";45",
                "CHIMP_TYPE_SWORDSMAN," + Mamluk + ",70", "*," + Mamluk + ",30");
            Assert.True(t.TryGet(Mamluk, "CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL", Qara, "CHIMP_TYPE_KNIGHT", out int d)); Assert.Equal(45, d);
            Assert.True(t.TryGet(Mamluk, "CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL", null, "CHIMP_TYPE_KNIGHT", out d)); Assert.Equal(50, d);
            Assert.True(t.TryGet(Mamluk, "CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL", null, "CHIMP_TYPE_ARCHER", out d)); Assert.Equal(90, d);
            Assert.True(t.TryGet(null, "CHIMP_TYPE_SWORDSMAN", Mamluk, "CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL", out d)); Assert.Equal(70, d);
            Assert.True(t.TryGet(null, "CHIMP_TYPE_ARCHER", Mamluk, "CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL", out d)); Assert.Equal(30, d);
        }

        [Fact]
        public void Native_pairs_and_uncovered_pairs_keep_the_game_value()
        {
            var t = Table(Mamluk + ",*,90");
            Assert.False(t.TryGet(null, "CHIMP_TYPE_KNIGHT", null, "CHIMP_TYPE_ARCHER", out _));
            Assert.False(t.TryGet(Qara, "CHIMP_TYPE_KNIGHT", null, "CHIMP_TYPE_ARCHER", out _));
        }

        [Fact]
        public void Later_source_wins_for_the_same_pair()
        {
            var t = new CustomUnitMeleeTable();
            t.Add("mod defaults", new[] { Mamluk + ",*,90" });
            t.Add("user file", new[] { "qaraghulam,*,60", Mamluk + ",*,120" });
            t.Resolve(Resolve);
            Assert.True(t.TryGet(Mamluk, "x", null, "y", out int d)); Assert.Equal(120, d);
            Assert.True(t.TryGet(Qara, "x", null, "y", out d)); Assert.Equal(60, d);
        }

        [Fact]
        public void Ambiguous_and_missing_names_are_skipped_with_a_reason()
        {
            var t = Table("mamluk,*,90", "cataphract,*,80", Other + ",*,75");
            Assert.Equal(1, t.Count);
            Assert.Contains(t.Problems, p => p.Contains("registered by 2 mods"));
            Assert.Contains(t.Problems, p => p.Contains("cataphract"));
            Assert.True(t.TryGet(Other, "x", null, "y", out int d)); Assert.Equal(75, d);
        }

        [Fact]
        public void Lines_without_a_custom_unit_or_with_bad_damage_are_rejected()
        {
            var t = Table("CHIMP_TYPE_KNIGHT,CHIMP_TYPE_ARCHER,10", "*,*,5", Mamluk + ",*,0", Mamluk + ",*,x", Mamluk + ",*");
            Assert.Equal(0, t.Count);
            Assert.Equal(5, t.Problems.Count);
        }

        [Fact]
        public void Resolve_again_picks_up_units_installed_later()
        {
            var t = new CustomUnitMeleeTable();
            t.Add("user file", new[] { "cataphract,*,80" });
            t.Resolve(Resolve);
            Assert.Equal(0, t.Count);
            Installed.Add("ensrick.byzantine:cataphract");
            try
            {
                t.Resolve(Resolve);
                Assert.Equal(1, t.Count);
                Assert.DoesNotContain(t.Problems, p => p.Contains("cataphract"));
            }
            finally { Installed.Remove("ensrick.byzantine:cataphract"); }
        }
    }
}
