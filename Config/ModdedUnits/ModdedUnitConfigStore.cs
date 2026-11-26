using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Tomlyn;
using Tomlyn.Model;

namespace CrusaderDETweaker.Config.ModdedUnits
{
    /// <summary>File-only registry. It never reads native tables or changes game entities.</summary>
    internal sealed class ModdedUnitConfigStore
    {
        internal const int SchemaVersion = 1;
        private const int MaxFileBytes = 1024 * 1024;
        private static readonly Regex UnitIdPattern = new Regex(@"^[a-z0-9][a-z0-9._-]*:[a-z0-9][a-z0-9._-]*$", RegexOptions.CultureInvariant);
        private static readonly Regex NativeUnitPattern = new Regex(@"^CHIMP_TYPE_[A-Z0-9_]+$", RegexOptions.CultureInvariant);
        private static readonly Regex GoodPattern = new Regex(@"^STORED_[A-Z0-9_]+$", RegexOptions.CultureInvariant);
        internal static readonly string[] PropertyKeys =
        {
            "Enabled", "GoldCost", "HealthMultiplier", "MovementPercent", "MeleeSource", "RecruitmentGoods"
        };

        private readonly object sync = new object();
        private readonly Dictionary<string, IDictionary<string, object>> snapshots =
            new Dictionary<string, IDictionary<string, object>>(StringComparer.Ordinal);
        internal string ConfigurationPath { get; }

        internal ModdedUnitConfigStore(string configurationPath)
        {
            ConfigurationPath = configurationPath ?? throw new ArgumentNullException(nameof(configurationPath));
        }

        internal bool TryInitialize(out string diagnostic)
        {
            lock (sync)
            {
                try
                {
                    EnsureFile();
                    ReadDocument(out _);
                    diagnostic = "Modded-unit TOML schema 1 is available; providers must register before settings take effect.";
                    return true;
                }
                catch (Exception ex)
                {
                    diagnostic = "Modded-unit configuration was not changed: " + ex.Message;
                    return false;
                }
            }
        }

        internal bool TryRegisterUnit(string unitId, IDictionary<string, object> defaults,
            string[] supportedKeys, out string diagnostic)
        {
            lock (sync)
            {
                try
                {
                    if (unitId == null || unitId.Length > 160 || !UnitIdPattern.IsMatch(unitId))
                        throw new FormatException("Unit ID must be a lowercase namespaced ID, for example shc2:ranger.");
                    if (snapshots.ContainsKey(unitId))
                        throw new InvalidOperationException("Unit ID is already registered: " + unitId);
                    if (defaults == null || supportedKeys == null || supportedKeys.Length == 0)
                        throw new ArgumentException("A provider must supply defaults and its exact supported property keys.");

                    var capabilities = new HashSet<string>(supportedKeys, StringComparer.Ordinal);
                    if (capabilities.Count != supportedKeys.Length || capabilities.Any(x => !PropertyKeys.Contains(x)))
                        throw new FormatException("Supported property keys contain duplicates or unknown schema-1 keys.");
                    if (!capabilities.Contains("Enabled") || defaults.Count != capabilities.Count ||
                        defaults.Keys.Any(x => !capabilities.Contains(x)))
                        throw new FormatException("Defaults must contain exactly the supported keys, including Enabled.");

                    var normalizedDefaults = new Dictionary<string, object>(StringComparer.Ordinal);
                    foreach (string key in supportedKeys)
                        normalizedDefaults.Add(key, Normalize(key, defaults[key]));

                    EnsureFile();
                    TomlTable document = ReadDocument(out string original);
                    TomlTable units = GetUnits(document);
                    TomlTable configured = null;
                    if (units != null && units.TryGetValue(unitId, out object raw))
                        configured = raw as TomlTable ?? throw new FormatException("Units." + unitId + " must be a TOML table.");

                    var result = Clone(normalizedDefaults);
                    var ignored = new List<string>();
                    if (configured != null)
                    {
                        foreach (var item in configured)
                        {
                            if (!capabilities.Contains(item.Key))
                            {
                                ignored.Add(item.Key);
                                continue;
                            }
                            result[item.Key] = Normalize(item.Key, item.Value);
                        }
                    }
                    else
                    {
                        AppendMissingTable(original, unitId, normalizedDefaults);
                    }

                    // Publication is atomic. Malformed input cannot leave a partially populated snapshot.
                    snapshots.Add(unitId, result);
                    diagnostic = "Registered " + unitId + "; settings are frozen for this process (restart to reload).";
                    if (ignored.Count > 0)
                        diagnostic += " Unapplied properties not supported by this provider: " + string.Join(", ", ignored.OrderBy(x => x, StringComparer.Ordinal)) + ".";
                    return true;
                }
                catch (Exception ex)
                {
                    diagnostic = "Modded-unit registration failed; provider defaults must remain in use: " + ex.Message;
                    return false;
                }
            }
        }

        internal bool TryGetUnit(string unitId, out IDictionary<string, object> settings, out string diagnostic)
        {
            lock (sync)
            {
                if (unitId != null && snapshots.TryGetValue(unitId, out var value))
                {
                    settings = Clone(value);
                    diagnostic = "Registered schema-1 settings for " + unitId + ".";
                    return true;
                }
                settings = null;
                diagnostic = "No registered provider for unit ID: " + (unitId ?? "<null>") + ".";
                return false;
            }
        }

        private void EnsureFile()
        {
            if (File.Exists(ConfigurationPath)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(ConfigurationPath)));
            try
            {
                using (var stream = new FileStream(ConfigurationPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write("# Crusader DE Tweaker: modded-unit provider settings\n" +
                        "# Separate from native unit TOML/CSV tables. Read once when each provider registers.\n" +
                        "# Restart the game after editing. Existing saves are never deleted or converted by this file.\n" +
                        "# Only registered provider capabilities apply; unknown/future unit sections stay inert.\n" +
                        "# Enabled=false disables NEW creation; providers must preserve existing saved units.\n" +
                        "# No modded-unit multiplayer sync, per-target damage matrices or ranged overrides in schema 1.\n" +
                        "SchemaVersion = 1\n");
                }
            }
            catch (IOException) when (File.Exists(ConfigurationPath)) { /* Another initializer created it. */ }
        }

        private TomlTable ReadDocument(out string text)
        {
            if (new FileInfo(ConfigurationPath).Length > MaxFileBytes)
                throw new FormatException("Modded-unit configuration exceeds 1 MiB.");
            text = File.ReadAllText(ConfigurationPath);
            var syntax = global::Tomlyn.Toml.Parse(text);
            if (syntax.HasErrors)
                throw new FormatException("Invalid TOML: " + syntax.Diagnostics);
            var document = global::Tomlyn.Toml.ToModel(text);
            if (!document.TryGetValue("SchemaVersion", out object version) || !(version is long) || (long)version != SchemaVersion)
                throw new FormatException("Expected SchemaVersion = 1; no automatic rewrite/migration was performed.");
            GetUnits(document); // Reject a malformed Units container even before any provider registers.
            return document;
        }

        private static TomlTable GetUnits(TomlTable document)
        {
            if (!document.TryGetValue("Units", out object raw)) return null;
            return raw as TomlTable ?? throw new FormatException("Units must contain TOML unit tables.");
        }

        private void AppendMissingTable(string expected, string unitId, IDictionary<string, object> values)
        {
            var text = new StringBuilder("\n\n# Provider defaults; this section is appended only when absent.\n");
            text.Append("[Units.\"").Append(unitId).Append("\"]\n");
            foreach (string key in PropertyKeys)
                if (values.TryGetValue(key, out object value))
                    text.Append(key).Append(" = ").Append(Serialize(value)).Append('\n');
            using (var stream = new FileStream(ConfigurationPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
            {
                string actual;
                using (var reader = new StreamReader(stream, Encoding.UTF8, true, 1024, true)) actual = reader.ReadToEnd();
                if (!string.Equals(actual, expected, StringComparison.Ordinal))
                    throw new IOException("Configuration changed while registering; original contents were retained. Restart to retry.");
                stream.Seek(0, SeekOrigin.End);
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, true)) writer.Write(text.ToString());
            }
        }

        private static object Normalize(string key, object value)
        {
            if (key == "Enabled")
            {
                if (value is bool) return value;
                throw new FormatException("Enabled must be true or false.");
            }
            if (key == "GoldCost" || key == "MovementPercent")
            {
                if (!(value is long) && !(value is int) && !(value is short) && !(value is byte))
                    throw new FormatException(key + " must be an integer.");
                long number = Convert.ToInt64(value, CultureInfo.InvariantCulture);
                long minimum = key == "MovementPercent" ? 1 : 0;
                long maximum = key == "MovementPercent" ? 100 : 32767;
                if (number < minimum || number > maximum)
                    throw new FormatException(key + " must be between " + minimum + " and " + maximum + ".");
                return number;
            }
            if (key == "HealthMultiplier")
            {
                if (!(value is double) && !(value is float) && !(value is decimal) && !(value is long) && !(value is int))
                    throw new FormatException("HealthMultiplier must be numeric.");
                double number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsNaN(number) || double.IsInfinity(number) || number < 0.001 || number > 1000)
                    throw new FormatException("HealthMultiplier must be finite and between 0.001 and 1000.");
                return number;
            }
            if (key == "MeleeSource")
            {
                if (!(value is string source) || !NativeUnitPattern.IsMatch(source))
                    throw new FormatException("MeleeSource must name a native CHIMP_TYPE_*; the provider must validate that it exists.");
                return source;
            }
            if (key == "RecruitmentGoods")
            {
                var array = value as System.Collections.IEnumerable;
                if (array == null || value is string)
                    throw new FormatException("RecruitmentGoods must be an array of zero to four STORED_* names.");
                var goods = new List<string>();
                foreach (object item in array)
                {
                    if (!(item is string good) || !GoodPattern.IsMatch(good) || goods.Count >= 4)
                        throw new FormatException("RecruitmentGoods must contain at most four valid STORED_* names; provider validates availability.");
                    goods.Add(good);
                }
                return goods.ToArray();
            }
            throw new FormatException("Unknown schema-1 property: " + key);
        }

        private static string Serialize(object value)
        {
            if (value is bool b) return b ? "true" : "false";
            if (value is string s) return "\"" + s + "\""; // Values validated to restricted native identifiers.
            if (value is string[] a) return "[" + string.Join(", ", a.Select(x => "\"" + x + "\"")) + "]";
            if (value is double d) return d.ToString("R", CultureInfo.InvariantCulture);
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static Dictionary<string, object> Clone(IDictionary<string, object> source)
        {
            return source.ToDictionary(x => x.Key, x => x.Value is string[] a ? (object)a.ToArray() : x.Value, StringComparer.Ordinal);
        }
    }
}
