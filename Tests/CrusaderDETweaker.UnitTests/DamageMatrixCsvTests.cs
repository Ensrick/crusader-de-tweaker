// Tests/CrusaderDETweaker.UnitTests/DamageMatrixCsvTests.cs
//
// PURPOSE: The CSV damage matrices (Config/DamageMatrix/Core/CsvHelper.cs, MatrixApplicationLoop.cs), the only
//          per-matchup damage tier. The on-load CsvHelper suite covers ParseMatrix on spreadsheet artifacts; these
//          cover the file round trip, the per-launch reformat, the remaining parse edge cases and the orientation
//          rule: rows = defenders, columns = attackers, and every negative or unreadable cell leaves the game value.
//
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CrusaderDETweaker.Config.DamageMatrix.Core;
using CrusaderDETweaker.Data;
using Xunit;

namespace CrusaderDETweaker.UnitTests
{
    public class DamageMatrixCsvTests
    {
        private static readonly string[] Defenders = { "CHIMP_TYPE_ARCHER", "CHIMP_TYPE_KNIGHT" };
        private static readonly string[] Attackers = { "Arrow", "Bolt", "Javelin" };

        private static int[,] SampleMatrix() => new[,]
        {
            { 1500, -1, 0 },
            { 123456789, -7, 42 },
        };

        [Fact]
        public void Write_then_read_returns_the_same_headers_and_values()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File(MatrixPaths.RangedDamageFileName);

                CsvHelper.WriteMatrix(path, Defenders, Attackers, SampleMatrix());
                var (rows, cols, m) = CsvHelper.ReadMatrix(path);

                Assert.Equal(Defenders, rows);
                Assert.Equal(Attackers, cols);
                Assert.Equal(SampleMatrix(), m);
            }
        }

        [Fact]
        public void Written_file_states_the_orientation_and_the_minus_one_rule()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File(MatrixPaths.MeleeDamageFileName);
                CsvHelper.WriteMatrix(path, Defenders, Attackers, SampleMatrix());
                string text = File.ReadAllText(path);

                Assert.Contains("# Crusader DE Tweaker - Melee Damage Matrix", text);
                Assert.Contains("Rows (first column) = Defenders", text);
                Assert.Contains("Columns (header row) = Attackers", text);
                Assert.Contains("A negative value (-1) leaves the game's own value unchanged", text);
            }
        }

        [Theory]
        [InlineData("CrusaderDETweaker_MeleeDamage.csv", "Melee Damage Matrix")]
        [InlineData("CrusaderDETweaker_RangedDamage.csv", "Ranged Damage Matrix")]
        [InlineData("CrusaderDETweaker_EunuchAoeDamage.csv", "Eunuch AOE Damage Matrix")]
        [InlineData("CrusaderDETweaker_BedouinHeal.csv", "Damage Matrix")]
        [InlineData("CrusaderDETweaker_SiegeProjectileDamage.csv", "Damage Matrix")]
        public void Title_line_follows_the_file_name(string fileName, string title)
        {
            using (var dir = new TempDir())
            {
                string path = dir.File(fileName);
                CsvHelper.WriteMatrix(path, Defenders, Attackers, SampleMatrix());

                Assert.Equal("# Crusader DE Tweaker - " + title, File.ReadAllLines(path)[1]);
            }
        }

        [Fact]
        public void Reformat_of_a_spreadsheet_saved_file_keeps_every_value_and_then_stops_writing()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File(MatrixPaths.RangedDamageFileName);
                // As Excel saves it: BOM, comma-only "empty record" lines, no alignment, CRLF, trailing padding cells.
                File.WriteAllText(path,
                    "\uFEFF# edited in a spreadsheet\r\n,,,\r\n,Arrow,Bolt,Javelin,,\r\nCHIMP_TYPE_ARCHER,1500,-1,0,,\r\nCHIMP_TYPE_KNIGHT,123456789,-7,42\r\n");

                CsvHelper.ReformatMatrix(path);
                string once = File.ReadAllText(path);
                var (rows, cols, m) = CsvHelper.ReadMatrix(path);
                File.Delete(path + ".bak");
                CsvHelper.ReformatMatrix(path);

                Assert.Equal(Defenders, rows);
                Assert.Equal(Attackers, cols);
                Assert.Equal(SampleMatrix(), m);
                Assert.Equal(once, File.ReadAllText(path));
                Assert.False(File.Exists(path + ".bak"), "an unchanged reformat must not rewrite the file");
            }
        }

        [Fact]
        public void Write_refuses_headers_that_do_not_match_the_matrix()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File("x.csv");
                Assert.Throws<ArgumentException>(() => CsvHelper.WriteMatrix(path, new[] { "A" }, Attackers, SampleMatrix()));
                Assert.Throws<ArgumentException>(() => CsvHelper.WriteMatrix(path, Defenders, new[] { "Arrow" }, SampleMatrix()));
                Assert.Throws<ArgumentNullException>(() => CsvHelper.WriteMatrix(path, null, Attackers, SampleMatrix()));
                Assert.False(File.Exists(path));
            }
        }

        [Fact]
        public void Read_of_a_missing_file_throws_file_not_found_and_a_broken_file_throws_io()
        {
            using (var dir = new TempDir())
            {
                Assert.Throws<FileNotFoundException>(() => CsvHelper.ReadMatrix(dir.File("missing.csv")));

                string broken = dir.File("broken.csv");
                File.WriteAllText(broken, ", Arrow, , Bolt\nCHIMP_TYPE_ARCHER, 1, 2, 3\n");
                var ex = Assert.Throws<IOException>(() => CsvHelper.ReadMatrix(broken));
                Assert.IsType<FormatException>(ex.InnerException);
            }
        }

        [Fact]
        public void Parse_reads_overflow_and_non_integers_as_minus_one_with_a_warning()
        {
            Plugin.Logger.Clear();

            var (_, _, m) = CsvHelper.ParseMatrix(new[]
            {
                ", Arrow, Bolt, Slinger, Javelin",
                "CHIMP_TYPE_ARCHER, 99999999999, 12.5, 1e3, +7",
            });

            Assert.Equal(new[] { -1, -1, -1, 7 }, Row(m, 0));
            Assert.Equal(3, Plugin.Logger.Lines("Warning").Count(l => l.StartsWith("[CSV] Unparseable value")));
        }

        [Fact]
        public void Parse_keeps_any_negative_value_and_ignores_cells_past_the_header()
        {
            var (_, cols, m) = CsvHelper.ParseMatrix(new[]
            {
                ", Arrow, Bolt",
                "CHIMP_TYPE_ARCHER, -5, -1, 999, 999",
            });

            Assert.Equal(2, cols.Length);
            Assert.Equal(new[] { -5, -1 }, Row(m, 0));
        }

        [Fact]
        public void Parse_handles_quoted_cells_indented_comments_and_rows_without_values()
        {
            var (rows, cols, m) = CsvHelper.ParseMatrix(new[]
            {
                "   # indented comment",
                ",\"Arrow, fire\",Bolt",
                "CHIMP_TYPE_ARCHER",
                "\"CHIMP_TYPE_KNIGHT\",\"10\",20",
            });

            Assert.Equal(new[] { "Arrow, fire", "Bolt" }, cols);
            Assert.Equal(new[] { "CHIMP_TYPE_KNIGHT" }, rows);
            Assert.Equal(new[] { 10, 20 }, Row(m, 0));
        }

        [Fact]
        public void Apply_loop_indexes_row_as_defender_and_column_as_attacker_and_counts_skips()
        {
            ProjectileType?[] attackers = { ProjectileType.Arrow, null, ProjectileType.Javelin };
            int?[] defenders = { 100, 200 };
            int[,] matrix = { { 1, 2, 3 }, { 4, -1, 6 } };
            var applied = new List<string>();

            var (appliedCount, skipped) = MatrixApplicationLoop.ApplyMatrix(
                attackers, defenders, matrix,
                (a, d, v) => a == null || d == null || v < 0,
                (a, d, v) =>
                {
                    applied.Add($"{a}->{d}={v}");
                    return v != 6; // the game API refused this one
                });

            Assert.Equal(new[] { "Arrow->100=1", "Javelin->100=3", "Arrow->200=4", "Javelin->200=6" }, applied);
            Assert.Equal(3, appliedCount);
            Assert.Equal(3, skipped); // two null attackers + the refused cell
        }

        private static int[] Row(int[,] m, int row) =>
            Enumerable.Range(0, m.GetLength(1)).Select(c => m[row, c]).ToArray();
    }
}
