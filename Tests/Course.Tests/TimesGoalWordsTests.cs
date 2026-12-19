using Xunit;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests the words the Add a step tab puts around a Times goal: the goal's label in the goal list
    /// (<see cref="Step.TimesGoalLabel"/>) and the unit after its amount (<see cref="Step.TimesUnit"/>).
    /// </summary>
    public sealed class TimesGoalWordsTests
    {
        [Theory]
        [InlineData(true, true, "this many runs are done")]
        [InlineData(false, true, "this many kills are done")]
        [InlineData(false, false, "it is done")]
        public void The_label_says_what_is_counted(bool dungeon, bool combat, string expected)
        {
            Assert.Equal(expected, Step.TimesGoalLabel(dungeon, combat));
        }

        [Theory]
        [InlineData(true, false, "tasks")]
        [InlineData(false, true, "runs")]
        [InlineData(false, false, "times")]
        public void The_unit_is_tasks_runs_or_times(bool slayer, bool dungeon, string expected)
        {
            Assert.Equal(expected, Step.TimesUnit(slayer, dungeon));
        }
    }
}
