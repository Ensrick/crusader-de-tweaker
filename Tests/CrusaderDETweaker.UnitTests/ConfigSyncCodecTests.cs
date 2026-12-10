// Tests/CrusaderDETweaker.UnitTests/ConfigSyncCodecTests.cs
//
// PURPOSE: Config/Sync/ConfigSyncCodec.cs, the multiplayer host-config package. The on-load ConfigSync suite covers
//          round trips, corruption, whitelist and the main version verdicts. These pin what it does not:
//          - the exact v1 byte layout (header and body), so a layout change without a FormatVersion bump fails here;
//          - version-rule edge cases (pre-release suffixes, malformed "+sim" tags, an unreadable local version);
//          - the multiplier list's limits and float round trip.
//
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using CrusaderDETweaker.Config.Sync;
using Xunit;

namespace CrusaderDETweaker.UnitTests
{
    public class ConfigSyncCodecTests
    {
        [Fact]
        public void Body_layout_v1_is_count_then_id_length_bytes_in_whitelist_order()
        {
            // Inserted out of order on purpose: the body is always in AllIds order.
            var entries = new Dictionary<SyncFileId, byte[]>
            {
                { SyncFileId.GlobalMultipliers, new byte[] { 0x42 } },
                { SyncFileId.Units, new byte[] { 0x41, 0x0A } },
            };
            byte[] expectedBody =
            {
                0x02, 0x00,                         // uint16 entry count
                0x01, 0x00, 0x02, 0x00, 0x00, 0x00, // Units (1), int32 length 2
                0x41, 0x0A,
                0x14, 0x00, 0x01, 0x00, 0x00, 0x00, // GlobalMultipliers (20), int32 length 1
                0x42,
            };

            byte[] wire = ConfigSyncCodec.Pack("2.12.1+sim1", entries, out byte[] bodyHash, out int bodyBytes);

            Assert.Equal(expectedBody.Length, bodyBytes);
            Assert.Equal(Sha256(expectedBody), bodyHash);
            Assert.Equal(bodyHash, ConfigSyncCodec.ComputeBodyHash(entries));
            Assert.True(ConfigSyncCodec.TryUnpack(wire, out var package, out string error), error);
            Assert.Equal(new byte[] { 0x41, 0x0A }, package.Entries[SyncFileId.Units]);
        }

        [Fact]
        public void Header_layout_v1_is_magic_format_version_body_length_hash()
        {
            var entries = new Dictionary<SyncFileId, byte[]> { { SyncFileId.Units, new byte[] { 1, 2, 3 } } };
            byte[] wire = ConfigSyncCodec.Pack("2.12.1+sim1", entries, out byte[] bodyHash, out int bodyBytes);

            using (var r = new BinaryReader(new MemoryStream(wire), Encoding.UTF8))
            {
                Assert.Equal("CDTS", Encoding.ASCII.GetString(r.ReadBytes(4)));
                Assert.Equal((ushort)1, r.ReadUInt16());
                Assert.Equal(ConfigSyncCodec.FormatVersion, (ushort)1);
                Assert.Equal("2.12.1+sim1", r.ReadString());
                Assert.Equal(bodyBytes, r.ReadInt32());
                Assert.Equal(bodyHash, r.ReadBytes(32));
                // gzip member follows (RFC 1952 magic).
                Assert.Equal(new byte[] { 0x1F, 0x8B }, r.ReadBytes(2));
            }
        }

        [Theory]
        [InlineData("2.12.1+sim1", "2.12.1", 1)]
        [InlineData("2.12.1-beta+sim12", "2.12.1-beta", 12)]
        [InlineData("2.12.1", "2.12.1", null)]             // host before 2.11.9: no simulation version
        [InlineData("2.12.1+sim", "2.12.1+sim", null)]     // tag without digits is not a simulation version
        [InlineData("2.12.1+sim-1", "2.12.1+sim-1", null)] // no sign allowed
        [InlineData(null, "", null)]
        public void Split_wire_version(string wire, string expectedMod, int? expectedSim)
        {
            ConfigSyncCodec.SplitWireVersion(wire, out string mod, out int? sim);

            Assert.Equal(expectedMod, mod);
            Assert.Equal(expectedSim, sim);
        }

        [Fact]
        public void Wire_version_appends_the_simulation_version()
        {
            Assert.Equal("2.12.1+sim3", ConfigSyncCodec.WireVersion("2.12.1", 3));
        }

        [Theory]
        [InlineData("2.12.1-beta+sim1", "2.12.1", "PatchDiffers")]  // pre-release of the same major.minor
        [InlineData("2.12.1+sim", "2.12.1", "SimulationDiffers")]   // malformed tag = no simulation version
        [InlineData("2.12.1+sim1", "2.12", "PatchDiffers")]
        [InlineData("2.12.1+sim1", "garbage", "Incompatible")]      // unreadable LOCAL version
        [InlineData("2+sim1", "2.12.1", "Incompatible")]
        [InlineData("2.012.0+sim1", "2.12.0", "PatchDiffers")]      // same numbers, different text
        public void Version_rule_edge_cases(string hostWire, string local, string expected)
        {
            Assert.Equal(expected, ConfigSyncCodec.CompareVersions(hostWire, local, 1).ToString());
        }

        [Fact]
        public void Pack_refuses_a_version_the_client_would_refuse()
        {
            var entries = new Dictionary<SyncFileId, byte[]> { { SyncFileId.Units, new byte[] { 1 } } };

            Assert.Throws<ArgumentException>(() => ConfigSyncCodec.Pack(new string('1', 33), entries, out _, out _));
            Assert.Throws<ArgumentException>(() => ConfigSyncCodec.Pack("2.12 1", entries, out _, out _));
            Assert.Throws<ArgumentException>(() => ConfigSyncCodec.Pack("", entries, out _, out _));
            ConfigSyncCodec.Pack(new string('1', 32), entries, out _, out _);
        }

        [Fact]
        public void Unpack_refuses_a_version_field_longer_than_32_bytes_before_reading_it()
        {
            var header = new List<byte>(Encoding.ASCII.GetBytes("CDTS")) { 0x01, 0x00, 33 };
            header.AddRange(Enumerable.Repeat((byte)'1', 33));
            header.AddRange(new byte[64]);

            Assert.False(ConfigSyncCodec.TryUnpack(header.ToArray(), out _, out string error));
            Assert.Equal("invalid host version field", error);
        }

        [Fact]
        public void Multipliers_round_trip_exactly_for_awkward_floats_and_are_sorted_ordinally()
        {
            var values = new Dictionary<string, float>
            {
                { "b_third", 1f / 3f },
                { "B_max", float.MaxValue },
                { "a_tiny", float.Epsilon },
                { "A_big", 16777217f },
                { "Z_zero", 0f },
            };

            byte[] text = ConfigSyncCodec.FormatMultipliers(values);
            Assert.True(ConfigSyncCodec.TryParseMultipliers(text, out var parsed, out string error), error);

            foreach (var kvp in values) Assert.Equal(kvp.Value, parsed[kvp.Key]);
            string[] keys = Encoding.UTF8.GetString(text).Split('\n').Where(l => l.Length > 0).Select(l => l.Split('=')[0]).ToArray();
            Assert.Equal(new[] { "A_big", "B_max", "Z_zero", "a_tiny", "b_third" }, keys);
        }

        [Fact]
        public void Multipliers_accept_crlf_blank_lines_and_exponents()
        {
            byte[] text = Encoding.UTF8.GetBytes("Health=1e2\r\n\r\nSpeed=0.5\r\n");

            Assert.True(ConfigSyncCodec.TryParseMultipliers(text, out var parsed, out string error), error);
            Assert.Equal(100f, parsed["Health"]);
            Assert.Equal(0.5f, parsed["Speed"]);
        }

        [Fact]
        public void Multipliers_limit_is_64_entries_and_64_character_keys()
        {
            string Lines(int n) => string.Concat(Enumerable.Range(0, n).Select(i => "K" + i + "=1\n"));

            Assert.True(ConfigSyncCodec.TryParseMultipliers(Encoding.UTF8.GetBytes(Lines(64)), out _, out _));
            Assert.False(ConfigSyncCodec.TryParseMultipliers(Encoding.UTF8.GetBytes(Lines(65)), out _, out string tooMany));
            Assert.Equal("more than 64 multipliers", tooMany);

            Assert.True(ConfigSyncCodec.TryParseMultipliers(Encoding.UTF8.GetBytes(new string('k', 64) + "=1"), out _, out _));
            Assert.False(ConfigSyncCodec.TryParseMultipliers(Encoding.UTF8.GetBytes(new string('k', 65) + "=1"), out _, out _));
        }

        [Theory]
        [InlineData("Health =1")]     // space in the key
        [InlineData("=1")]            // no key
        [InlineData("Health=")]       // no value
        [InlineData("Health=0x10")]
        public void Multipliers_reject_malformed_lines(string line)
        {
            Assert.False(ConfigSyncCodec.TryParseMultipliers(Encoding.UTF8.GetBytes(line), out _, out string error));
            Assert.False(string.IsNullOrEmpty(error));
        }

        [Fact]
        public void Multipliers_reject_invalid_utf8_and_format_rejects_bad_keys()
        {
            Assert.False(ConfigSyncCodec.TryParseMultipliers(new byte[] { (byte)'A', (byte)'=', 0xC3, 0x28 }, out _, out string error));
            Assert.Equal("multiplier list is not valid UTF-8", error);

            Assert.Throws<ArgumentException>(() => ConfigSyncCodec.FormatMultipliers(new Dictionary<string, float> { { "bad key", 1f } }));
            Assert.Throws<ArgumentException>(() => ConfigSyncCodec.FormatMultipliers(new Dictionary<string, float>()));
        }

        [Fact]
        public void Short_hash_is_the_first_six_bytes_in_lower_hex()
        {
            Assert.Equal("00ff10abcdef", ConfigSyncCodec.ShortHash(new byte[] { 0x00, 0xFF, 0x10, 0xAB, 0xCD, 0xEF, 0x99 }));
            Assert.Equal("0102", ConfigSyncCodec.ShortHash(new byte[] { 1, 2 }));
            Assert.Equal("none", ConfigSyncCodec.ShortHash(null));
        }

        private static byte[] Sha256(byte[] data)
        {
            using (var sha = SHA256.Create()) return sha.ComputeHash(data);
        }
    }
}
