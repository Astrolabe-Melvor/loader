using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests default-folded step groups and left/right-click heading actions (<see cref="GroupFold"/>):
    /// groups start folded; left-click folds an open group or moves a folded group up; right-click opens a folded group
    /// or moves an open group down.
    /// </summary>
    public sealed class GroupFoldTests
    {
        static Step StepOf(string label, string group = "", string groupName = "") =>
            new()
            {
                Action = new ActionRef { Entity = "melvor2:Woodcutting", Target = "melvor2:" + label, Label = label },
                Goal = Goal.Minutes,
                Amount = 10,
                Group = group,
                GroupName = groupName,
            };

        static Queue QueueWith(params Step[] steps)
        {
            var queue = new Queue(Path.GetTempPath(), _ => { });
            queue.State.Steps.AddRange(steps);
            return queue;
        }

        static string[] Labels(Queue queue) => queue.State.Steps.Select(s => s.Action.Label).ToArray();

        [Fact]
        public void Groups_start_folded_by_default()
        {
            var folds = new GroupFold();
            var grouped = Queue.AsGroup(new[] { StepOf("A"), StepOf("B") }, "Plan");
            string g = grouped[0].Group;

            Assert.True(folds.IsFolded(g));
            Assert.False(folds.IsOpen(g));
            Assert.False(folds.IsFolded(""));
            Assert.False(folds.IsOpen(""));
        }

        [Fact]
        public void Left_click_on_an_open_group_folds_it_without_moving_it()
        {
            var queue = QueueWith(
                StepOf("Solo1"),
                StepOf("G1", "g1", "Group 1"),
                StepOf("G2", "g1", "Group 1"),
                StepOf("Solo2"));
            var folds = new GroupFold();
            folds.Open("g1");

            var moved = folds.LeftClick(queue, "g1");

            Assert.Empty(moved);
            Assert.True(folds.IsFolded("g1"));
            Assert.Equal(new[] { "Solo1", "G1", "G2", "Solo2" }, Labels(queue));
            Assert.Equal("", queue.UndoWhat);
        }

        [Fact]
        public void Left_click_on_a_folded_group_moves_it_up_as_a_block()
        {
            var queue = QueueWith(
                StepOf("Solo1"),
                StepOf("G1", "g1", "Group 1"),
                StepOf("G2", "g1", "Group 1"),
                StepOf("Solo2"));
            var folds = new GroupFold();

            var moved = folds.LeftClick(queue, "g1");

            Assert.Equal(new[] { 0, 1 }, moved);
            Assert.True(folds.IsFolded("g1"));
            Assert.Equal(new[] { "G1", "G2", "Solo1", "Solo2" }, Labels(queue));
        }

        [Fact]
        public void Left_click_on_a_folded_group_jumps_over_an_adjacent_group_above()
        {
            var queue = QueueWith(
                StepOf("H1", "h1", "Group H"),
                StepOf("H2", "h1", "Group H"),
                StepOf("H3", "h1", "Group H"),
                StepOf("G1", "g1", "Group G"),
                StepOf("G2", "g1", "Group G"));
            var folds = new GroupFold();

            var moved = folds.LeftClick(queue, "g1");

            Assert.Equal(new[] { 0, 1 }, moved);
            Assert.True(folds.IsFolded("g1"));
            Assert.Equal(new[] { "G1", "G2", "H1", "H2", "H3" }, Labels(queue));
        }

        [Fact]
        public void Left_click_on_a_folded_group_at_the_top_is_a_no_op()
        {
            var queue = QueueWith(
                StepOf("G1", "g1", "Group 1"),
                StepOf("G2", "g1", "Group 1"),
                StepOf("Solo"));
            var folds = new GroupFold();

            var moved = folds.LeftClick(queue, "g1");

            Assert.Empty(moved);
            Assert.True(folds.IsFolded("g1"));
            Assert.Equal(new[] { "G1", "G2", "Solo" }, Labels(queue));
            Assert.Equal("", queue.UndoWhat);
        }

        [Fact]
        public void Right_click_on_a_folded_group_opens_it_without_moving_it()
        {
            var queue = QueueWith(
                StepOf("Solo1"),
                StepOf("G1", "g1", "Group 1"),
                StepOf("G2", "g1", "Group 1"),
                StepOf("Solo2"));
            var folds = new GroupFold();

            var moved = folds.RightClick(queue, "g1");

            Assert.Empty(moved);
            Assert.True(folds.IsOpen("g1"));
            Assert.False(folds.IsFolded("g1"));
            Assert.Equal(new[] { "Solo1", "G1", "G2", "Solo2" }, Labels(queue));
            Assert.Equal("", queue.UndoWhat);
        }

        [Fact]
        public void Right_click_on_an_open_group_moves_it_down_as_a_block()
        {
            var queue = QueueWith(
                StepOf("Solo1"),
                StepOf("G1", "g1", "Group 1"),
                StepOf("G2", "g1", "Group 1"),
                StepOf("Solo2"));
            var folds = new GroupFold();
            folds.Open("g1");

            var moved = folds.RightClick(queue, "g1");

            Assert.Equal(new[] { 2, 3 }, moved);
            Assert.True(folds.IsOpen("g1"));
            Assert.Equal(new[] { "Solo1", "Solo2", "G1", "G2" }, Labels(queue));
        }

        [Fact]
        public void Right_click_on_an_open_group_jumps_over_an_adjacent_group_below()
        {
            var queue = QueueWith(
                StepOf("G1", "g1", "Group G"),
                StepOf("G2", "g1", "Group G"),
                StepOf("H1", "h1", "Group H"),
                StepOf("H2", "h1", "Group H"),
                StepOf("H3", "h1", "Group H"));
            var folds = new GroupFold();
            folds.Open("g1");

            var moved = folds.RightClick(queue, "g1");

            Assert.Equal(new[] { 3, 4 }, moved);
            Assert.True(folds.IsOpen("g1"));
            Assert.Equal(new[] { "H1", "H2", "H3", "G1", "G2" }, Labels(queue));
        }

        [Fact]
        public void Right_click_on_an_open_group_at_the_bottom_is_a_no_op()
        {
            var queue = QueueWith(
                StepOf("Solo"),
                StepOf("G1", "g1", "Group 1"),
                StepOf("G2", "g1", "Group 1"));
            var folds = new GroupFold();
            folds.Open("g1");

            var moved = folds.RightClick(queue, "g1");

            Assert.Empty(moved);
            Assert.True(folds.IsOpen("g1"));
            Assert.Equal(new[] { "Solo", "G1", "G2" }, Labels(queue));
            Assert.Equal("", queue.UndoWhat);
        }

        [Fact]
        public void Single_step_group_folds_opens_and_moves_like_any_other_group()
        {
            var queue = QueueWith(
                StepOf("A"),
                StepOf("G1", "g1", "Single"),
                StepOf("B"));
            var folds = new GroupFold();

            Assert.Equal(new[] { 0 }, folds.LeftClick(queue, "g1"));
            Assert.Equal(new[] { "G1", "A", "B" }, Labels(queue));
            Assert.Empty(folds.LeftClick(queue, "g1"));

            Assert.Empty(folds.RightClick(queue, "g1"));
            Assert.True(folds.IsOpen("g1"));

            Assert.Equal(new[] { 1 }, folds.RightClick(queue, "g1"));
            Assert.Equal(new[] { 2 }, folds.RightClick(queue, "g1"));
            Assert.Equal(new[] { "A", "B", "G1" }, Labels(queue));
            Assert.Empty(folds.RightClick(queue, "g1"));
        }

        [Fact]
        public void Prune_and_Clear_reset_removed_or_reloaded_groups_to_folded()
        {
            var folds = new GroupFold();
            folds.Open("g1");
            folds.Open("g2");

            folds.Prune(new List<Step> { StepOf("G1", "g1", "Group 1") });

            Assert.True(folds.IsOpen("g1"));
            Assert.True(folds.IsFolded("g2"));

            folds.Clear();

            Assert.True(folds.IsFolded("g1"));
        }

        [Fact]
        public void Toggle_switches_between_folded_and_open()
        {
            var folds = new GroupFold();

            Assert.True(folds.IsFolded("g1"));
            Assert.True(folds.Toggle("g1"));
            Assert.True(folds.IsOpen("g1"));
            Assert.False(folds.Toggle("g1"));
            Assert.True(folds.IsFolded("g1"));
        }
    }
}
