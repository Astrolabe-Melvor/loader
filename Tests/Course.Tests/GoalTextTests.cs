using Xunit;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests the goal as the queue's rows and History write it (<see cref="Step.GoalText"/>). Amounts stay under 1,000:
    /// the text groups thousands by the player's culture.
    /// </summary>
    public sealed class GoalTextTests
    {
        static Step For(Goal goal, int amount, string entity, string target, string area = "") =>
            new() { Action = new ActionRef { Entity = entity, Target = target, Area = area }, Goal = goal, Amount = amount };

        [Theory]
        [InlineData(1, "1 task done")]
        [InlineData(3, "3 tasks done")]
        public void A_slayer_tasks_step_counts_tasks(int amount, string expected)
        {
            Assert.Equal(expected, For(Goal.Times, amount, "melvor2:Attack", Slayer.Target).GoalText());
        }

        [Theory]
        [InlineData(1, "1 run")]
        [InlineData(10, "10 runs")]
        public void A_dungeon_step_counts_runs(int amount, string expected)
        {
            Assert.Equal(expected, For(Goal.Times, amount, "melvor2:Attack", "melvor2:Crypt", area: "melvor2:Crypt").GoalText());
        }

        [Theory]
        [InlineData(1, "1 time")]
        [InlineData(5, "5 times")]
        public void A_monster_step_counts_times(int amount, string expected)
        {
            Assert.Equal(expected, For(Goal.Times, amount, "melvor2:Attack", "melvor2:Chicken", area: "melvor2:Farm").GoalText());
        }

        [Fact]
        public void A_dungeon_step_until_it_stops_waits_for_the_run_to_end()
        {
            Step crypt = For(Goal.UntilStops, 0, "melvor2:Attack", "melvor2:Crypt", area: "melvor2:Crypt");

            Assert.Equal("until the run is done", crypt.GoalText());
        }

        [Fact]
        public void A_skill_step_until_it_stops_waits_for_the_action_to_end()
        {
            Step tree = For(Goal.UntilStops, 0, "melvor2:Woodcutting", "melvor2:MahoganyTree");

            Assert.Equal("until it stops by itself", tree.GoalText());
        }

        [Theory]
        [InlineData(45, "for 45 min")]
        [InlineData(120, "for 2 h")]
        [InlineData(90, "for 1 h 30 min")]
        public void A_timed_step_reads_in_hours_and_minutes(int minutes, string expected)
        {
            Assert.Equal(expected, For(Goal.Minutes, minutes, "melvor2:Woodcutting", "melvor2:MahoganyTree").GoalText());
        }
    }
}
