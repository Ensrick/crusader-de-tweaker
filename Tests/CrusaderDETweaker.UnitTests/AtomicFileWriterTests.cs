// Tests/CrusaderDETweaker.UnitTests/AtomicFileWriterTests.cs
//
// PURPOSE: Config/Core/AtomicFileWriter.cs, the one way the plugin writes a user config file. Pins: no write when the
//          content is unchanged, the previous version kept as .bak, no .tmp left behind, UTF-8 without BOM, and the
//          byte-exact overload used for the lobby host's synced files.
//
using System;
using System.IO;
using System.Text;
using CrusaderDETweaker.Config.Core;
using Xunit;

namespace CrusaderDETweaker.UnitTests
{
    public class AtomicFileWriterTests
    {
        [Fact]
        public void New_file_is_written_without_bom_and_creates_the_folder()
        {
            using (var dir = new TempDir())
            {
                string path = Path.Combine(dir.Path, "sub", "deeper", "Units.toml");

                Assert.True(AtomicFileWriter.WriteIfChanged(path, "Health = -1\n"));

                byte[] bytes = File.ReadAllBytes(path);
                Assert.Equal(Encoding.UTF8.GetBytes("Health = -1\n"), bytes);
                Assert.False(File.Exists(path + ".tmp"));
                Assert.False(File.Exists(path + ".bak"));
            }
        }

        [Fact]
        public void Unchanged_content_is_not_written_again()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File("Units.toml");
                AtomicFileWriter.WriteIfChanged(path, "a = 1\n");
                var stamp = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                File.SetLastWriteTimeUtc(path, stamp);

                Assert.False(AtomicFileWriter.WriteIfChanged(path, "a = 1\n"));

                Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
                Assert.False(File.Exists(path + ".bak"));
            }
        }

        [Fact]
        public void Changed_content_keeps_only_the_version_before_the_last_change_as_bak()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File("Units.toml");
                AtomicFileWriter.WriteIfChanged(path, "v1");
                Assert.True(AtomicFileWriter.WriteIfChanged(path, "v2"));
                Assert.Equal("v1", File.ReadAllText(path + ".bak"));

                Assert.True(AtomicFileWriter.WriteIfChanged(path, "v3"));

                Assert.Equal("v3", File.ReadAllText(path));
                Assert.Equal("v2", File.ReadAllText(path + ".bak"));
                Assert.False(File.Exists(path + ".tmp"));
            }
        }

        [Fact]
        public void Comparison_is_ordinal_so_a_case_or_line_ending_change_is_written()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File("x.csv");
                AtomicFileWriter.WriteIfChanged(path, "a\r\n");

                Assert.True(AtomicFileWriter.WriteIfChanged(path, "a\n"));
                Assert.True(AtomicFileWriter.WriteIfChanged(path, "A\n"));
                Assert.Equal("A\n", File.ReadAllText(path));
            }
        }

        [Fact]
        public void Null_text_is_written_as_an_empty_file()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File("empty.toml");

                Assert.True(AtomicFileWriter.WriteIfChanged(path, (string)null));
                Assert.Equal(0, new FileInfo(path).Length);
                Assert.False(AtomicFileWriter.WriteIfChanged(path, string.Empty));
            }
        }

        [Fact]
        public void Byte_overload_is_byte_exact_including_bom_and_crlf()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File("HostSync.toml");
                byte[] host = { 0xEF, 0xBB, 0xBF, (byte)'a', (byte)'\r', (byte)'\n', 0x00, 0xFF };

                Assert.True(AtomicFileWriter.WriteIfChanged(path, host));
                Assert.Equal(host, File.ReadAllBytes(path));
                Assert.False(AtomicFileWriter.WriteIfChanged(path, (byte[])host.Clone()));

                byte[] changed = (byte[])host.Clone();
                changed[7] = 0xFE;
                Assert.True(AtomicFileWriter.WriteIfChanged(path, changed));
                Assert.Equal(host, File.ReadAllBytes(path + ".bak"));
            }
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void Missing_path_throws(string path)
        {
            Assert.Throws<ArgumentException>(() => AtomicFileWriter.WriteIfChanged(path, "x"));
            Assert.Throws<ArgumentException>(() => AtomicFileWriter.WriteIfChanged(path, new byte[] { 1 }));
        }
    }
}
