// Tests/CrusaderDETweaker.UnitTests/PropertyHandlerTests.cs
//
// PURPOSE: The TOML property tier (Config/Toml/Core/Handlers/PropertyHandler.cs, PropertyRegistry.cs). The on-load
//          PropertyHandler suite covers parsing, formatting and migration one handler at a time. These pin the rules
//          that decide what reaches the game:
//          - "-1 = leave the game value" is matched on the RAW TOML value and only for numeric handlers;
//          - fractional and out-of-range numbers in integer fields (rounding, clamping, refusal);
//          - generated lines are valid TOML and read back to the same decision;
//          - the first write of a cell records the game's own value, and restore puts exactly that back.
//
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CrusaderDETweaker.Config.Core;
using CrusaderDETweaker.Config.Toml.Core;
using Tomlyn;
using Tomlyn.Model;
using Xunit;

namespace CrusaderDETweaker.UnitTests
{
    internal enum TestUnit { CHIMP_TYPE_ARCHER, CHIMP_TYPE_KNIGHT }

    /// <summary>A handler over an in-memory "game" value; records every write.</summary>
    internal sealed class FakeHandler<T> : PropertyHandler<TestUnit, T>
    {
        internal T GameValue;
        internal bool Readable = true;
        internal readonly List<T> Writes = new List<T>();

        internal FakeHandler(string name, T gameValue) : base(name) { GameValue = gameValue; }

        protected override bool TryGetFromAPI(TestUnit entity, out T value)
        {
            value = GameValue;
            return Readable;
        }

        protected override void SetToAPI(TestUnit entity, T value)
        {
            Writes.Add(value);
            GameValue = value;
        }

        protected override bool TryGetOriginalValue(TestUnit entity, out T value) => TryGetFromAPI(entity, out value);
    }

    public class PropertyHandlerTests
    {
        public PropertyHandlerTests() => Plugin.Logger.Clear();

        private static IPropertyHandler<TestUnit> Wrap<T>(PropertyHandler<TestUnit, T> handler) =>
            new PropertyHandlerWrapper<TestUnit, T>(handler);

        public static IEnumerable<object[]> RawValues() => new[]
        {
            // Tomlyn gives integers as long and floats as double.
            new object[] { "long", -1L, true },
            new object[] { "double", -1.0, true },
            new object[] { "int", -1, true },
            new object[] { "float", -1f, true },
            new object[] { "long", -2L, false },
            new object[] { "double", -0.999, false },
            new object[] { "long", 0L, false },
            new object[] { "string", "-1", false },
            new object[] { "short", (short)-1, false },
            new object[] { "bool", true, false },
        };

        [Theory]
        [MemberData(nameof(RawValues))]
        public void Sentinel_is_matched_on_the_raw_toml_value(string rawType, object raw, bool isSentinel)
        {
            Assert.Equal(isSentinel, NoOpSentinel.IsRawSentinel(raw));
            Assert.Equal(rawType, raw is string ? "string" : raw.GetType() == typeof(long) ? "long" : raw.GetType() == typeof(int) ? "int" : raw.GetType() == typeof(short) ? "short" : raw.GetType() == typeof(float) ? "float" : raw.GetType() == typeof(double) ? "double" : "bool");
        }

        [Fact]
        public void Minus_one_never_reaches_the_game_for_numeric_handlers_even_unsigned_ones()
        {
            var health = new FakeHandler<int>("Health", 100);
            var shield = new FakeHandler<ushort>("ShieldHealth", 500);
            var yield = new FakeHandler<float>("GoodYieldMultiplier", 1f);
            var cost = new FakeHandler<uint>("GoldCost", 30);

            Assert.True(Wrap(health).TryLoadFromObject(TestUnit.CHIMP_TYPE_ARCHER, -1L));
            Assert.True(Wrap(shield).TryLoadFromObject(TestUnit.CHIMP_TYPE_ARCHER, -1L));
            Assert.True(Wrap(yield).TryLoadFromObject(TestUnit.CHIMP_TYPE_ARCHER, -1.0));
            Assert.True(Wrap(cost).TryLoadFromObject(TestUnit.CHIMP_TYPE_ARCHER, -1.0));

            Assert.Empty(health.Writes);
            Assert.Empty(shield.Writes);
            Assert.Empty(yield.Writes);
            Assert.Empty(cost.Writes);
        }

        [Fact]
        public void Minus_one_is_not_a_sentinel_for_a_string_handler_and_arrives_as_the_text_minus_one()
        {
            // WeaponType / ArmorType are string handlers: a TOML integer -1 reaches SetToAPI as "-1".
            var weapon = new FakeHandler<string>("WeaponType", "STORED_SWORDS");

            Assert.True(Wrap(weapon).TryLoadFromObject(TestUnit.CHIMP_TYPE_ARCHER, -1L));

            Assert.Equal(new[] { "-1" }, weapon.Writes);
        }

        [Theory]
        [InlineData(150.5, 150)] // half to even
        [InlineData(151.5, 152)]
        [InlineData(2.6, 3)]
        [InlineData(-0.5, 0)]    // not the sentinel: applied as 0
        public void Fractional_value_in_an_integer_field_rounds_half_to_even(double raw, int applied)
        {
            var health = new FakeHandler<int>("Health", 100);

            Assert.True(Wrap(health).TryLoadFromObject(TestUnit.CHIMP_TYPE_ARCHER, raw));

            Assert.Equal(new[] { applied }, health.Writes);
        }

        [Fact]
        public void Value_above_an_integer_field_is_clamped_with_a_warning_and_below_it_is_refused()
        {
            var health = new FakeHandler<int>("Health", 100);
            var cost = new FakeHandler<uint>("GoldCost", 30);

            Assert.True(Wrap(health).TryLoadFromObject(TestUnit.CHIMP_TYPE_ARCHER, 3e9));
            Assert.True(Wrap(health).TryLoadFromObject(TestUnit.CHIMP_TYPE_ARCHER, 5000000000L));
            Assert.False(Wrap(health).TryLoadFromObject(TestUnit.CHIMP_TYPE_ARCHER, -3e9));
            Assert.False(Wrap(cost).TryLoadFromObject(TestUnit.CHIMP_TYPE_ARCHER, -5L));

            Assert.Equal(new[] { int.MaxValue, int.MaxValue }, health.Writes);
            Assert.Empty(cost.Writes);
            Assert.Contains(Plugin.Logger.Lines("Warning"), l => l.Contains("clamped to 2147483647"));
            Assert.Contains(Plugin.Logger.Lines("Warning"), l => l.StartsWith("[GoldCost] -5 is below the game's minimum"));
        }

        [Fact]
        public void Generated_section_is_valid_toml_and_applying_it_changes_nothing()
        {
            var health = new FakeHandler<int>("Health", 100);
            var speed = new FakeHandler<float>("Speed", 1.5f);
            var weapon = new FakeHandler<string>("WeaponType", "STORED_SWORDS");
            var note = new FakeHandler<string>("Note", new string('x', 90));
            var registry = new PropertyRegistry<TestUnit>();
            registry.Register(health);
            registry.Register(speed);
            registry.Register(weapon);
            registry.Register(note);

            var sb = new StringBuilder();
            ConfigFileHeaderWriter.WriteHeader(sb, "unit");
            sb.AppendLine("[CHIMP_TYPE_ARCHER]");
            foreach (var handler in registry.GetAll()) handler.TryGenerate(TestUnit.CHIMP_TYPE_ARCHER, sb);
            string text = sb.ToString();

            var parse = Toml.Parse(text);
            Assert.False(parse.HasErrors, string.Join("\n", parse.Diagnostics));
            var section = (TomlTable)Toml.ToModel(text)["CHIMP_TYPE_ARCHER"];
            Assert.Equal(-1L, section["Health"]);
            Assert.Equal(-1L, section["Speed"]);
            Assert.Equal("STORED_SWORDS", section["WeaponType"]);
            Assert.Contains("Health = -1 # Default: 100", text);
            Assert.Contains("Speed = -1 # Default: 1.5", text);
            // A long value keeps its comment on the next line (TOML keys must stay on one line).
            Assert.Contains("Note = \"" + new string('x', 90) + "\"" + Environment.NewLine + "# Default: \"", text);

            var model = new TomlTable { ["CHIMP_TYPE_ARCHER"] = section };
            var (processed, skipped, errors) = EntityProcessor.ProcessEntities(
                model, registry, new TestUnit[0], "unit",
                name => Enum.TryParse(name, out TestUnit u) ? u : (TestUnit?)null);

            Assert.Equal((1, 0, 0), (processed, skipped, errors));
            Assert.Empty(health.Writes);
            Assert.Empty(speed.Writes);
            Assert.Equal(new[] { "STORED_SWORDS" }, weapon.Writes);
        }

        [Fact]
        public void Migration_keeps_a_real_float_override_but_rounds_it_to_three_decimals()
        {
            var yield = new FakeHandler<float>("GoodYieldMultiplier", 1f);

            string Migrate(object raw)
            {
                var sb = new StringBuilder();
                yield.TryGenerateWithOverride(TestUnit.CHIMP_TYPE_ARCHER, sb, new Dictionary<string, object> { { "GoodYieldMultiplier", raw } });
                return sb.ToString().TrimEnd();
            }

            Assert.Equal("GoodYieldMultiplier = 1.235 # Default: 1", Migrate(1.23456));
            Assert.Equal("GoodYieldMultiplier = 0 # Default: 1", Migrate(0.0004));
            Assert.Equal("GoodYieldMultiplier = -1 # Default: 1", Migrate(1.0004)); // within 0.001 of the game value
        }

        [Fact]
        public void First_write_records_the_game_value_and_restore_puts_exactly_that_back()
        {
            var health = new FakeHandler<int>("HealthBaselineProbe", 100);
            int before = TemplateBaseline.Count;

            Wrap(health).TryLoadFromObject(TestUnit.CHIMP_TYPE_KNIGHT, 250L);
            Wrap(health).TryLoadFromObject(TestUnit.CHIMP_TYPE_KNIGHT, 300L);
            TemplateBaseline.RestoreAll();

            Assert.Equal(before + 1, TemplateBaseline.Count);
            Assert.Equal(new[] { 250, 300, 100 }, health.Writes);
            Assert.Equal(100, health.GameValue);
        }
    }
}
