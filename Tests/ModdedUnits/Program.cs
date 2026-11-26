using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CrusaderDETweaker.Config.ModdedUnits;

internal static class Program
{
    private static int checks;
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "CrusaderDETweaker-ModdedUnitTests-" + Guid.NewGuid().ToString("N"));
    private static readonly string[] Keys = { "Enabled", "GoldCost", "HealthMultiplier", "MovementPercent", "MeleeSource", "RecruitmentGoods" };

    private static Dictionary<string, object> Defaults(bool enabled = true) => new Dictionary<string, object>
    {
        ["Enabled"] = enabled, ["GoldCost"] = 24, ["HealthMultiplier"] = 1.5,
        ["MovementPercent"] = 90, ["MeleeSource"] = "CHIMP_TYPE_SWORDSMAN",
        ["RecruitmentGoods"] = new[] { "STORED_BOWS", "STORED_SWORDS" }
    };

    private static void Check(bool condition, string message)
    {
        checks++;
        if (!condition) throw new Exception(message);
    }

    private static ModdedUnitConfigStore Store(string name, string text = null)
    {
        var path = Path.Combine(Root, name + ".toml");
        if (text != null) File.WriteAllText(path, text, new UTF8Encoding(false));
        return new ModdedUnitConfigStore(path);
    }

    private static IDictionary<string, object> Read(ModdedUnitConfigStore store, string id = "shc2:ranger")
    {
        Check(store.TryGetUnit(id, out var value, out var error), error);
        return value;
    }

    private static void Main()
    {
        Directory.CreateDirectory(Root);
        var first = Store("fresh");
        Check(first.TryInitialize(out var error), error);
        Check(first.TryRegisterUnit("shc2:ranger", Defaults(), Keys, out error), error);
        var result = Read(first);
        Check(result["GoldCost"] is long && (long)result["GoldCost"] == 24, "Gold has normalized Int64 type.");
        Check(result["HealthMultiplier"] is double && (double)result["HealthMultiplier"] == 1.5, "Health has normalized Double type.");
        Check(result["RecruitmentGoods"] is string[] && ((string[])result["RecruitmentGoods"]).Length == 2, "Goods have unambiguous String[] type.");
        result["GoldCost"] = 1L;
        ((string[])result["RecruitmentGoods"])[0] = "STORED_WOOD";
        result = Read(first);
        Check((long)result["GoldCost"] == 24 && ((string[])result["RecruitmentGoods"])[0] == "STORED_BOWS", "Snapshot mutation must not alter store.");
        var beforeDuplicate = File.ReadAllBytes(first.ConfigurationPath);
        Check(!first.TryRegisterUnit("shc2:ranger", Defaults(), Keys, out error), "Duplicate provider ID must be rejected.");
        Check(beforeDuplicate.SequenceEqual(File.ReadAllBytes(first.ConfigurationPath)), "Duplicate registration must not write.");

        const string prefix = "# user comment must survive byte-for-byte\nSchemaVersion = 1\n[Units.\"shc2:future\"]\nEnabled = false\nGoldCost = 991\n";
        var preserved = Store("preservation", prefix);
        Check(preserved.TryRegisterUnit("shc2:ranger", Defaults(), Keys, out error), error);
        Check(File.ReadAllBytes(preserved.ConfigurationPath).Take(Encoding.UTF8.GetByteCount(prefix)).SequenceEqual(Encoding.UTF8.GetBytes(prefix)), "Append must preserve exact previous bytes.");
        Check(!preserved.TryGetUnit("shc2:future", out _, out _), "Unregistered future table must stay inert.");

        const string overrides = "SchemaVersion = 1\n[Units.\"shc2:ranger\"]\n# My economy\nEnabled = false\nGoldCost = 73\nHealthMultiplier = 2.75\nMovementPercent = 87\nMeleeSource = \"CHIMP_TYPE_PIKEMAN\"\nRecruitmentGoods = [\"STORED_SPEARS\",\"STORED_SPEARS\",\"STORED_LEATHER_ARMOUR\"]\nIncomingRangedMultiplier = 0.2\n";
        var custom = Store("custom", overrides);
        Check(custom.TryRegisterUnit("shc2:ranger", Defaults(), Keys, out error), error);
        Check(error.Contains("IncomingRangedMultiplier"), "Unsupported fields must be diagnosed explicitly.");
        result = Read(custom);
        Check(!(bool)result["Enabled"] && (long)result["GoldCost"] == 73 && (double)result["HealthMultiplier"] == 2.75 && (long)result["MovementPercent"] == 87, "Configured scalar values must win over defaults.");
        Check(((string[])result["RecruitmentGoods"]).SequenceEqual(new[] { "STORED_SPEARS", "STORED_SPEARS", "STORED_LEATHER_ARMOUR" }), "Duplicate goods represent quantity and must survive.");
        Check(!result.ContainsKey("IncomingRangedMultiplier"), "Unsupported capability must never be returned as applied.");
        Check(File.ReadAllText(custom.ConfigurationPath) == overrides, "Existing unit section and comments must never be rewritten.");
        File.WriteAllText(custom.ConfigurationPath, overrides.Replace("GoldCost = 73", "GoldCost = 99"));
        Check((long)Read(custom)["GoldCost"] == 73, "Settings remain frozen; no mid-session health/economy reload.");

        var future = Store("future");
        Check(future.TryRegisterUnit("sh3:household-knight", Defaults(false), Keys, out error), error);
        Check(!(bool)Read(future, "sh3:household-knight")["Enabled"], "A provider's disabled future default must stay disabled.");
        var partial = Store("partial", "SchemaVersion = 1\n[Units.\"shc2:ranger\"]\nGoldCost = 31\n");
        Check(partial.TryRegisterUnit("shc2:ranger", Defaults(), Keys, out error), error);
        result = Read(partial);
        Check((long)result["GoldCost"] == 31 && (long)result["MovementPercent"] == 90, "Missing properties inherit provider defaults without rewriting file.");

        foreach (var bad in new[]
        {
            "SchemaVersion = 2\n", "SchemaVersion = 1\n[broken", "SchemaVersion = 1\nUnits = 7\n",
            "SchemaVersion = 1\n[Units.\"shc2:ranger\"]\nGoldCost = -1\n",
            "SchemaVersion = 1\n[Units.\"shc2:ranger\"]\nMovementPercent = 101\n",
            "SchemaVersion = 1\n[Units.\"shc2:ranger\"]\nHealthMultiplier = nan\n",
            "SchemaVersion = 1\n[Units.\"shc2:ranger\"]\nRecruitmentGoods = [\"STORED_BOWS\",\"STORED_BOWS\",\"STORED_BOWS\",\"STORED_BOWS\",\"STORED_BOWS\"]\n"
        })
        {
            var invalid = Store("invalid-" + checks, bad);
            Check(!invalid.TryRegisterUnit("shc2:ranger", Defaults(), Keys, out error), "Invalid input must fail atomically.");
            Check(!invalid.TryGetUnit("shc2:ranger", out _, out _), "No partial snapshot after failure.");
            Check(File.ReadAllText(invalid.ConfigurationPath) == bad, "Malformed user config must not be overwritten.");
        }

        var limited = Store("capability", "SchemaVersion = 1\n[Units.\"shc2:ranger\"]\nEnabled = true\nGoldCost = 17\n");
        Check(limited.TryRegisterUnit("shc2:ranger", new Dictionary<string, object> { ["Enabled"] = false }, new[] { "Enabled" }, out error), error);
        Check(!Read(limited).ContainsKey("GoldCost") && error.Contains("GoldCost"), "Capabilities constrain returned fields.");
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var invariant = Store("culture");
            Check(invariant.TryRegisterUnit("shc2:ranger", Defaults(), Keys, out error), error);
            Check(File.ReadAllText(invariant.ConfigurationPath).Contains("HealthMultiplier = 1.5"), "Generated TOML uses invariant decimal separators.");
        }
        finally { CultureInfo.CurrentCulture = previousCulture; }

        Console.WriteLine("PASS: " + checks + " modded-unit configuration assertions. Fixture files: " + Root);
    }
}
