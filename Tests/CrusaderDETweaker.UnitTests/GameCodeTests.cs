// Tests/CrusaderDETweaker.UnitTests/GameCodeTests.cs
//
// PURPOSE: Config/Core/GameCode.cs, the byte-pattern lookup in CrusaderDE.dll's .text section that the native features
//          rely on to find their sites. The rule that keeps a game update safe: a pattern must match EXACTLY once inside
//          .text, or nothing is returned. Tested on a small synthetic PE file, so no game file is needed.
//
using System;
using System.IO;
using System.Text;
using CrusaderDETweaker.Config.Core;
using Xunit;

namespace CrusaderDETweaker.UnitTests
{
    public class GameCodeTests
    {
        private const int PeOffset = 0x40;
        private const int OptionalHeaderSize = 0xF0;
        private const uint TextRva = 0x1000;
        private const int TextRaw = 0x200;
        private const int TextSize = 0x100;

        /// <summary>A minimal PE image: a ".rdata" section header, then ".text" (RVA 0x1000, file offset 0x200, 0x100 bytes).</summary>
        private static byte[] Image(bool withText = true)
        {
            var file = new byte[TextRaw + TextSize + 0x40];
            BitConverter.GetBytes(PeOffset).CopyTo(file, 0x3C);
            Encoding.ASCII.GetBytes("PE\0\0").CopyTo(file, PeOffset);
            BitConverter.GetBytes((ushort)2).CopyTo(file, PeOffset + 6);
            BitConverter.GetBytes((ushort)OptionalHeaderSize).CopyTo(file, PeOffset + 20);

            int table = PeOffset + 24 + OptionalHeaderSize;
            Section(file, table, ".rdata", 0x2000, 0x40, TextRaw + TextSize);
            Section(file, table + 40, withText ? ".text" : ".code", TextRva, TextSize, TextRaw);
            return file;
        }

        private static void Section(byte[] file, int at, string name, uint rva, int size, int raw)
        {
            Encoding.ASCII.GetBytes(name).CopyTo(file, at);
            BitConverter.GetBytes(rva).CopyTo(file, at + 12);
            BitConverter.GetBytes(size).CopyTo(file, at + 16);
            BitConverter.GetBytes(raw).CopyTo(file, at + 20);
        }

        private static void Put(byte[] file, int textOffset, params byte[] bytes) => bytes.CopyTo(file, TextRaw + textOffset);

        [Fact]
        public void Unique_match_returns_its_rva_and_wildcards_match_any_byte()
        {
            byte[] file = Image();
            Put(file, 0x10, 0x4C, 0x8D, 0x1D, 0x11, 0x22, 0x33, 0x44, 0x49, 0x2B, 0xC4);

            Assert.True(GameCode.TryFindUnique(file, "4C 8D 1D ? ?? ? ? 49 2B C4", out uint rva, out string problem), problem);
            Assert.Equal(TextRva + 0x10, rva);
            Assert.Null(problem);
        }

        [Fact]
        public void Two_matches_return_nothing()
        {
            byte[] file = Image();
            Put(file, 0x10, 0xB8, 0xA0, 0x0F, 0x00, 0x00);
            Put(file, 0x80, 0xB8, 0xA0, 0x0F, 0x00, 0x00);

            Assert.False(GameCode.TryFindUnique(file, "B8 A0 0F 00 00", out uint rva, out string problem));
            Assert.Equal(0u, rva);
            Assert.Contains("found 2 times", problem);
        }

        [Fact]
        public void Bytes_outside_text_do_not_count()
        {
            byte[] file = Image();
            // Same bytes in the headers and in .rdata (past .text), and once in .text.
            new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }.CopyTo(file, 0x100);
            new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }.CopyTo(file, TextRaw + TextSize + 4);
            Put(file, 0x20, 0xDE, 0xAD, 0xBE, 0xEF);

            Assert.True(GameCode.TryFindUnique(file, "DE AD BE EF", out uint rva, out _));
            Assert.Equal(TextRva + 0x20, rva);
        }

        [Fact]
        public void Pattern_running_past_the_end_of_text_is_not_a_match()
        {
            byte[] file = Image();
            Put(file, TextSize - 2, 0xCA, 0xFE);
            file[TextRaw + TextSize] = 0xBA; // first byte after .text

            Assert.False(GameCode.TryFindUnique(file, "CA FE BA", out _, out string problem));
            Assert.Contains("found 0 times", problem);
        }

        [Fact]
        public void Operand_is_read_little_endian_at_an_rva()
        {
            byte[] file = Image();
            Put(file, 0x31, 0x00, 0x00, 0x88, 0xFF);

            Assert.Equal(unchecked((int)0xFF880000), GameCode.ReadFileInt32(file, TextRva + 0x31));
        }

        [Fact]
        public void Image_without_a_text_section_throws()
        {
            Assert.Throws<InvalidDataException>(() => GameCode.TryFindUnique(Image(withText: false), "90", out _, out _));
        }
    }
}
