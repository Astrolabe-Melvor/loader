using System.Collections.Generic;
using Xunit;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests which task a Slayer tasks step fights, with and without a master chosen on the step, and what it says while
    /// that master's task can't be fought. Reading the tasks (<see cref="Slayer.Tasks"/>) needs the game running, so the
    /// tasks here are made by hand.
    /// </summary>
    public sealed class SlayerMasterTests
    {
        const string Low = "melvor2:Low", High = "melvor2:High";
        static readonly HashSet<string> NoSkips = new();
        static readonly Dictionary<string, double> NoFails = new();

        static SlayerTask Task(string master, string monster, bool locked = false) =>
            new(null!, master, Catalog.Local(master), null, monster, "Forest", 0, 50, false, false, default!, default!,
                new ActionRef { Entity = "melvor2:Attack", Target = "melvor2:" + monster, Area = "melvor2:Forest", Label = monster }, locked);

        /// <summary>Lowest master first, as <see cref="Slayer.Tasks"/> lists them.</summary>
        static readonly SlayerTask[] Both = { Task(Low, "Rat"), Task(High, "Dragon") };

        [Fact]
        public void Without_a_master_the_highest_masters_task_is_fought()
        {
            Assert.Equal("melvor2:Dragon", Slayer.Pick(Both, "", NoSkips, NoFails, 0)?.Target);
        }

        [Fact]
        public void Without_a_master_a_task_that_cant_be_fought_falls_back_to_the_next()
        {
            Assert.Equal("melvor2:Rat", Slayer.Pick(new[] { Task(Low, "Rat"), Task(High, "Dragon", locked: true) }, "", NoSkips, NoFails, 0)?.Target);
            Assert.Equal("melvor2:Rat", Slayer.Pick(Both, "", new HashSet<string> { "melvor2:Dragon" }, NoFails, 0)?.Target);
            var failed = new Dictionary<string, double> { ["melvor2:Dragon"] = 100 };
            Assert.Equal("melvor2:Rat", Slayer.Pick(Both, "", NoSkips, failed, 99)?.Target);
            Assert.Equal("melvor2:Dragon", Slayer.Pick(Both, "", NoSkips, failed, 100)?.Target);
        }

        [Fact]
        public void With_a_master_only_that_masters_task_is_fought()
        {
            Assert.Equal("melvor2:Rat", Slayer.Pick(Both, Low, NoSkips, NoFails, 0)?.Target);
            Assert.Equal("melvor2:Dragon", Slayer.Pick(Both, High, NoSkips, NoFails, 0)?.Target);
        }

        [Fact]
        public void With_a_master_there_is_no_fallback_to_another()
        {
            Assert.Null(Slayer.Pick(new[] { Task(Low, "Rat"), Task(High, "Dragon", locked: true) }, High, NoSkips, NoFails, 0));
            Assert.Null(Slayer.Pick(Both, High, new HashSet<string> { "melvor2:Dragon" }, NoFails, 0));
            Assert.Null(Slayer.Pick(new[] { Task(Low, "Rat") }, High, NoSkips, NoFails, 0));
        }

        [Fact]
        public void The_reason_for_waiting_names_the_master_and_what_is_in_the_way()
        {
            Assert.Equal("High isn't unlocked yet", Slayer.WhyWaiting(new[] { Task(Low, "Rat") }, High, "High", NoSkips));
            Assert.Equal("High's task, Dragon, is in an area you can't enter yet (Forest)",
                Slayer.WhyWaiting(new[] { Task(High, "Dragon", locked: true) }, High, "High", NoSkips));
            Assert.Equal("High's task, Dragon, is on your always reroll list",
                Slayer.WhyWaiting(Both, High, "High", new HashSet<string> { "melvor2:Dragon" }));
            Assert.Equal("High has no task you can fight right now",
                Slayer.WhyWaiting(new[] { Task(High, "Dragon") with { Fight = null } }, High, "High", NoSkips));
        }

        [Fact]
        public void The_master_is_read_from_the_steps_action()
        {
            Step any = new() { Action = new ActionRef { Entity = "melvor2:Attack", Target = Slayer.Target } };
            Step one = new() { Action = Slayer.MasterRef("melvor2:Attack", Low, "Low") };
            Step rat = new() { Action = new ActionRef { Entity = "melvor2:Attack", Target = "melvor2:Rat", Area = "melvor2:Forest" } };

            Assert.Equal((true, ""), (any.IsSlayer, any.SlayerMaster));
            Assert.Equal((true, Low), (one.IsSlayer, one.SlayerMaster));
            Assert.Equal((false, ""), (rat.IsSlayer, rat.SlayerMaster));
            Assert.Equal("Slayer tasks: Low", one.Action.Label);
            Assert.Equal(Low, one.Copy().SlayerMaster);
        }
    }
}
