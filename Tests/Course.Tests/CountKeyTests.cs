using Xunit;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests what a step's Times goal counts (<see cref="Step.CountKey"/>): the queue adds one to the running step
    /// whenever the game reports something under the same key.
    /// </summary>
    public sealed class CountKeyTests
    {
        static Step Times(string entity, string target, string area = "") =>
            new() { Action = new ActionRef { Entity = entity, Target = target, Area = area }, Goal = Goal.Times, Amount = 5 };

        [Fact]
        public void A_slayer_tasks_step_counts_finished_tasks()
        {
            Assert.Equal(Slayer.DoneKey, Times("melvor2:Attack", Slayer.Target).CountKey);
        }

        [Fact]
        public void A_slayer_tasks_step_for_one_master_counts_only_that_masters_tasks()
        {
            string galan = Times("melvor2:Attack", Slayer.MasterPrefix + "melvor2:Galan").CountKey;

            Assert.Equal(Slayer.MasterDoneKey("melvor2:Galan"), galan);
            Assert.NotEqual(Slayer.DoneKey, galan);
            Assert.NotEqual(Slayer.MasterDoneKey("melvor2:Other"), galan);
        }

        [Fact]
        public void A_dungeon_step_counts_finished_runs_of_that_dungeon()
        {
            Step crypt = Times("melvor2:Attack", "melvor2:Crypt", area: "melvor2:Crypt");

            Assert.Equal(Queue.DungeonRunKey + "melvor2:Crypt", crypt.CountKey);
        }

        [Fact]
        public void A_monster_step_counts_the_combat_skills_kills()
        {
            Step chicken = Times("melvor2:Attack", "melvor2:Chicken", area: "melvor2:Farm");

            Assert.Equal("melvor2:Attack", chicken.CountKey);
        }

        [Fact]
        public void A_skill_step_counts_the_skills_actions()
        {
            Step tree = Times("melvor2:Woodcutting", "melvor2:MahoganyTree");

            Assert.Equal("melvor2:Woodcutting", tree.CountKey);
        }
    }
}
