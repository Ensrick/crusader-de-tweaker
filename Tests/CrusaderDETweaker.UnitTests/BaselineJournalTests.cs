// Tests/CrusaderDETweaker.UnitTests/BaselineJournalTests.cs
//
// PURPOSE: Config/Core/TemplateBaseline.cs (BaselineJournal), the restore-then-apply journal behind every template
//          re-apply and the host-sync exact revert. The on-load TemplateBaseline suite covers first-write-wins, restore
//          order and "apply N times == once". These pin the failure paths: unreadable cells, a restore that throws,
//          and the Recording switch.
//
using System;
using System.Collections.Generic;
using CrusaderDETweaker.Config.Core;
using Xunit;

namespace CrusaderDETweaker.UnitTests
{
    public class BaselineJournalTests
    {
        public BaselineJournalTests() => Plugin.Logger.Clear();

        [Fact]
        public void Unreadable_cell_is_counted_once_and_never_captured_later()
        {
            var journal = new BaselineJournal();
            int captures = 0;

            journal.BeforeWrite("unit|Health", () => { captures++; return null; });
            journal.BeforeWrite("unit|Health", () => { captures++; return () => { }; });

            Assert.Equal(1, captures);
            Assert.Equal(0, journal.Count);
            Assert.Equal(1, journal.UnreadableCount);
            Assert.Equal((0, 0), journal.RestoreAll());
        }

        [Fact]
        public void Capture_that_throws_marks_the_cell_unreadable_and_logs_at_debug()
        {
            var journal = new BaselineJournal();

            journal.BeforeWrite("unit|Speed", () => throw new IndexOutOfRangeException("no row"));

            Assert.Equal(1, journal.UnreadableCount);
            Assert.Contains(Plugin.Logger.Lines("Debug"), l => l == "[TemplateBaseline] Could not read unit|Speed: no row");
        }

        [Fact]
        public void Failed_restore_is_counted_the_others_still_run_and_the_journal_is_kept()
        {
            var journal = new BaselineJournal();
            var restored = new List<string>();
            journal.BeforeWrite("a", () => () => restored.Add("a"));
            journal.BeforeWrite("b", () => () => throw new InvalidOperationException("game refused"));
            journal.BeforeWrite("c", () => () => restored.Add("c"));

            Assert.Equal((2, 1), journal.RestoreAll());
            Assert.Equal((2, 1), journal.RestoreAll());

            Assert.Equal(new[] { "c", "a", "c", "a" }, restored);
            Assert.Equal(2, Plugin.Logger.Lines("Warning").FindAll(l => l == "[TemplateBaseline] Restoring b failed: game refused").Count);
        }

        [Fact]
        public void Null_key_or_capture_is_ignored()
        {
            var journal = new BaselineJournal();

            journal.BeforeWrite(null, () => () => { });
            journal.BeforeWrite("k", null);

            Assert.Equal(0, journal.Count);
            Assert.Equal(0, journal.UnreadableCount);
        }

        [Fact]
        public void Reapply_restores_before_it_applies()
        {
            var journal = new BaselineJournal();
            int game = 10;
            var steps = new List<Action>
            {
                () =>
                {
                    journal.BeforeWrite("cell", () => { int original = game; return () => game = original; });
                    game *= 2; // a multiplier that scales the CURRENT value
                },
            };

            journal.Reapply(steps);
            journal.Reapply(steps);
            journal.Reapply(steps);

            Assert.Equal(20, game);
        }

        [Fact]
        public void Recording_off_keeps_writes_out_of_the_game_wide_baseline()
        {
            int before = TemplateBaseline.Count;
            TemplateBaseline.Recording = false;
            try
            {
                TemplateBaseline.BeforeWrite("unittests|recording-off", () => () => { });
            }
            finally
            {
                TemplateBaseline.Recording = true;
            }

            Assert.Equal(before, TemplateBaseline.Count);
        }
    }
}
