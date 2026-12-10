// Tests/CrusaderDETweaker.UnitTests/ConfigHelperTests.cs
//
// PURPOSE: The small config helpers every tier goes through:
// - ConfigPaths / MatrixPaths: which folder is read (own files, the lobby host's synced copies, or the own snapshot);
// - ConfigFileHelper: path validation and the atomic write;
// - TypeConverter.TryParseEnum: what a TOML string can turn into;
// - ErrorHandlingHelper: game API failures become a default value plus one log line, never an exception;
// - ConfigFileHeaderWriter: the generated header must stay pure TOML comments.
//
using System;
using System.IO;
using System.Text;
using BepInEx;
using CrusaderDETweaker.Config.DamageMatrix.Core;
using CrusaderDETweaker.Config.Toml;
using CrusaderDETweaker.Config.Toml.Core;
using CrusaderDETweaker.Data;
using Tomlyn;
using Xunit;

namespace CrusaderDETweaker.UnitTests
{
    public class ConfigHelperTests
    {
        public ConfigHelperTests() => Plugin.Logger.Clear();

        [Fact]
        public void Host_sync_files_win_over_the_own_snapshot_and_the_matrices_follow()
        {
            string own = Path.Combine(Paths.ConfigPath, "CrusaderDETweaker");
            try
            {
                Assert.Equal(Path.Combine(own, "CrusaderDETweaker_Units.toml"), ConfigPaths.Units);

                ConfigPaths.UseOwnSnapshot = true;
                Assert.Equal(Path.Combine(own, "HostSnapshot", "CrusaderDETweaker_GameplaySettings.toml"), ConfigPaths.Globals);

                ConfigPaths.UseHostSyncFiles = true;
                Assert.Equal(Path.Combine(own, "HostSync", "CrusaderDETweaker_Structures.toml"), ConfigPaths.Structures);
                Assert.Equal(Path.Combine(own, "HostSync", "DamageMatrices", "CrusaderDETweaker_MeleeDamage.csv"), MatrixPaths.MeleeDamage);
            }
            finally
            {
                ConfigPaths.UseHostSyncFiles = false;
                ConfigPaths.UseOwnSnapshot = false;
            }

            Assert.Equal(Path.Combine(own, "DamageMatrices", "CrusaderDETweaker_SiegeProjectileDamage.csv"), MatrixPaths.SiegeProjectileDamage);
        }

        [Theory]
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("   ", false)]
        [InlineData("a\0b.toml", false)]
        [InlineData("CrusaderDETweaker_Units.toml", true)]
        public void Config_path_validation(string path, bool valid)
        {
            Assert.Equal(valid, ConfigFileHelper.ValidateConfigFilePath(path, out string error));
            Assert.Equal(valid, error == null);
        }

        [Fact]
        public void Config_path_validation_allows_250_characters_and_refuses_251()
        {
            string root = Path.GetTempPath();
            string at250 = root + new string('a', 250 - root.Length);

            Assert.True(ConfigFileHelper.ValidateConfigFilePath(at250, out _));
            Assert.False(ConfigFileHelper.ValidateConfigFilePath(at250 + "a", out string error));
            Assert.StartsWith("Config file path is too long (251 characters, max 250)", error);
        }

        [Fact]
        public void Config_file_read_and_write()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File("CrusaderDETweaker_Units.toml");

                Assert.False(ConfigFileHelper.ConfigFileExists(path));
                Assert.Throws<FileNotFoundException>(() => ConfigFileHelper.ReadConfigFile(path));
                Assert.Throws<ArgumentException>(() => ConfigFileHelper.WriteConfigFile("", "x"));

                ConfigFileHelper.WriteConfigFile(path, "[CHIMP_TYPE_ARCHER]\n");
                ConfigFileHelper.WriteConfigFile(path, "[CHIMP_TYPE_ARCHER]\n");

                Assert.True(ConfigFileHelper.ConfigFileExists(path));
                Assert.Equal("[CHIMP_TYPE_ARCHER]\n", ConfigFileHelper.ReadConfigFile(path));
                Assert.False(File.Exists(path + ".bak"), "an unchanged write must not touch the file");
            }
        }

        // ProjectileType: Arrow = 0, Bolt = 1, Slinger = 2, Javelin = 3.
        [Theory]
        [InlineData("Arrow", true, 0)]
        [InlineData("jAvElIn", true, 3)]     // case does not matter
        [InlineData("Arrow, Bolt", true, 1)] // comma list = the values OR-ed (0 | 1)
        [InlineData("7", true, 7)]           // numeric text is accepted even when undefined
        [InlineData("-1", true, -1)]
        [InlineData("Catapult", false, 0)]
        [InlineData("", false, 0)]
        [InlineData(null, false, 0)]
        public void Enum_parsing_accepts_names_and_raw_numbers(string text, bool ok, int expected)
        {
            // Callers must range-check the result (ResourceTypeProperties.TryParseResource does).
            Assert.Equal(ok, TypeConverter.TryParseEnum(text, out ProjectileType value));
            Assert.Equal((ProjectileType)expected, value);
        }

        [Fact]
        public void Game_api_failures_become_defaults_and_one_log_line()
        {
            Func<int> missingRow = () => throw new IndexOutOfRangeException("Index was outside the bounds of the array.");
            Func<int> broken = () => throw new InvalidOperationException("boom");

            Assert.Equal(-7, ErrorHandlingHelper.TryGetValue("Get Health", "CHIMP_TYPE_ARCHER", broken, -7));
            Assert.Equal(0, ErrorHandlingHelper.TryGetValue("Get Speed", "CHIMP_TYPE_ARCHER", broken, logAsWarning: true));
            Assert.False(ErrorHandlingHelper.TryGetValueWithResult("Get Cost", "CHIMP_TYPE_ARCHER", broken, out int cost, 5));
            Assert.Equal(5, cost);
            Assert.False(ErrorHandlingHelper.TryGetValueWithIndexCheck("Get Shield", "CHIMP_TYPE_ARCHER", missingRow, 9, out int shield));
            Assert.Equal(9, shield);
            Assert.False(ErrorHandlingHelper.TryExecute("Set Health", "CHIMP_TYPE_ARCHER", () => throw new InvalidOperationException("boom")));
            Assert.True(ErrorHandlingHelper.TryExecute("Set Health", "CHIMP_TYPE_ARCHER", () => { }));

            Assert.Equal(new[]
            {
                "[Get Health] Failed for CHIMP_TYPE_ARCHER: InvalidOperationException - boom",
                "[Get Cost] Failed for CHIMP_TYPE_ARCHER: InvalidOperationException - boom",
                "[Set Health] Failed for CHIMP_TYPE_ARCHER: InvalidOperationException - boom",
            }, Plugin.Logger.Lines("Error"));
            Assert.Equal(new[]
            {
                "[Get Speed] Failed for CHIMP_TYPE_ARCHER: InvalidOperationException - boom",
                "[Get Shield] CHIMP_TYPE_ARCHER does not have data in game's array (IndexOutOfRangeException). Using default value.",
            }, Plugin.Logger.Lines("Warning"));
        }

        [Theory]
        [InlineData("unit", "UNIT")]
        [InlineData("structure", "STRUCTURE")]
        public void Generated_header_is_only_toml_comments(string entity, string title)
        {
            var sb = new StringBuilder();
            ConfigFileHeaderWriter.WriteHeader(sb, entity);
            string text = sb.ToString();

            Assert.False(Toml.Parse(text).HasErrors);
            Assert.Empty(Toml.ToModel(text));
            Assert.Contains("# Crusader DE Tweaker - " + title + " Configuration", text);
            Assert.Contains("A value of -1 means \"use the game default\"", text);
        }
    }
}
