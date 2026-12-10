// Tests/CrusaderDETweaker.UnitTests/MatrixGeneratorTests.cs
//
// PURPOSE: Config/DamageMatrix/Core/MatrixGenerator.cs, the per-launch step of all eight damage CSVs:
//          - no file: write the game values, rows = defenders, columns = attackers; a cell the game cannot give or
//            that fails validation is written as -1 (leave the game value), never 0;
//          - a file exists: only reformat it, keeping every user value; never regenerate over it;
//          - a file that does not parse: leave it byte for byte as it is (the 2026-09-07 Nexus report).
//
using System;
using System.IO;
using CrusaderDETweaker.Config.DamageMatrix.Core;
using CrusaderDETweaker.Data;
using Xunit;

namespace CrusaderDETweaker.UnitTests
{
    public class MatrixGeneratorTests
    {
        private sealed class FakeGenerator : MatrixGenerator<ProjectileType, string>
        {
            private readonly string _path;
            internal ProjectileType[] Attackers = { ProjectileType.Arrow, ProjectileType.Bolt, ProjectileType.Javelin };
            internal string[] Defenders = { "CHIMP_TYPE_ARCHER", "CHIMP_TYPE_KNIGHT" };

            internal FakeGenerator(string path) { _path = path; }

            protected override string FilePath => _path;
            protected override ProjectileType[] GetAttackers() => Attackers;
            protected override string[] GetDefenders() => Defenders;
            protected override bool ValidateDamageValue(int damage) => damage <= 30000;

            protected override int GetDamageValue(ProjectileType attacker, string defender)
            {
                if (attacker == ProjectileType.Javelin && defender == "CHIMP_TYPE_KNIGHT")
                    throw new IndexOutOfRangeException("no row");
                if (attacker == ProjectileType.Bolt && defender == "CHIMP_TYPE_ARCHER")
                    return 99999; // fails validation
                return (int)attacker * 100 + defender.Length;
            }
        }

        public MatrixGeneratorTests() => Plugin.Logger.Clear();

        [Fact]
        public void New_file_has_defender_rows_attacker_columns_and_minus_one_for_unreadable_or_invalid_cells()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File(MatrixPaths.RangedDamageFileName);

                Assert.True(new FakeGenerator(path).Generate());

                var (rows, cols, m) = CsvHelper.ReadMatrix(path);
                Assert.Equal(new[] { "CHIMP_TYPE_ARCHER", "CHIMP_TYPE_KNIGHT" }, rows);
                Assert.Equal(new[] { "Arrow", "Bolt", "Javelin" }, cols);
                Assert.Equal(new[,] { { 17, -1, 317 }, { 17, 117, -1 } }, m);
            }
        }

        [Fact]
        public void Existing_file_is_only_reformatted_and_keeps_the_user_values()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File(MatrixPaths.RangedDamageFileName);
                File.WriteAllText(path, ",Arrow,Bolt\nCHIMP_TYPE_ARCHER,5,-1\n");

                Assert.False(new FakeGenerator(path).Generate());

                var (rows, cols, m) = CsvHelper.ReadMatrix(path);
                Assert.Equal(new[] { "CHIMP_TYPE_ARCHER" }, rows);
                Assert.Equal(new[] { "Arrow", "Bolt" }, cols);
                Assert.Equal(new[,] { { 5, -1 } }, m);
            }
        }

        [Fact]
        public void Unparseable_file_is_left_exactly_as_it_is()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File(MatrixPaths.RangedDamageFileName);
                byte[] broken = System.Text.Encoding.UTF8.GetBytes(",,,\r\n, , Bolt\r\nCHIMP_TYPE_ARCHER, 5, 6\r\n");
                File.WriteAllBytes(path, broken);

                Assert.False(new FakeGenerator(path).Generate());

                Assert.Equal(broken, File.ReadAllBytes(path));
                Assert.False(File.Exists(path + ".bak"));
                Assert.Contains(Plugin.Logger.Lines("Error"), l => l.StartsWith("[CSV] " + path + " could not be parsed and was left unchanged"));
            }
        }

        [Fact]
        public void No_attackers_writes_nothing()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File(MatrixPaths.RangedDamageFileName);
                var generator = new FakeGenerator(path) { Attackers = new ProjectileType[0] };

                Assert.False(generator.Generate());

                Assert.False(File.Exists(path));
                Assert.Contains("No defenders or attackers found for matrix generation", Plugin.Logger.Lines("Warning"));
            }
        }
    }
}
