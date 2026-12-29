using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests the rules of a step's recovery (<see cref="Recovery"/>): which steps get one, when to give up, which plans
    /// are refused, and when its finished steps come off the list.
    /// </summary>
    public sealed class RecoveryTests
    {
        static Step Craft(Goal goal = Goal.MoreItems, WhenShort choice = WhenShort.Default) =>
            new() { Action = new ActionRef { Entity = "melvor2:Crafting", Target = "melvor2:HardLeatherCowl" }, Goal = goal, Amount = 100, WhenShort = choice };

        [Theory]
        [InlineData(WhenShort.Default, true, true)]
        [InlineData(WhenShort.Default, false, false)]
        [InlineData(WhenShort.MakeMore, false, true)]
        [InlineData(WhenShort.Wait, true, false)]
        public void A_steps_own_choice_goes_before_the_option(WhenShort choice, bool option, bool on)
        {
            Assert.Equal(on, Recovery.On(Craft(choice: choice), option));
        }

        [Theory]
        [InlineData(Goal.BankCount, true)]
        [InlineData(Goal.MoreItems, true)]
        [InlineData(Goal.Times, true)]
        [InlineData(Goal.Level, false)]
        [InlineData(Goal.Minutes, false)]
        [InlineData(Goal.UntilStops, false)]
        public void Only_a_step_with_a_set_amount_left_recovers(Goal goal, bool on)
        {
            Assert.Equal(on, Recovery.On(Craft(goal, WhenShort.MakeMore), true));
        }

        [Theory]
        [InlineData(Goal.UntilStops)]
        [InlineData(Goal.ItemLeft)]
        public void A_step_that_may_end_by_using_up_the_bank_does_not_get_more(Goal or)
        {
            Step step = Craft();
            step.Or.Add(new StepGoal { Goal = or, Amount = 3 });

            Assert.False(Recovery.On(step, true));
        }

        [Fact]
        public void Steps_that_pick_their_own_actions_or_only_use_the_bank_do_not_recover()
        {
            Step best = Craft(), sell = Craft();
            best.Action = new ActionRef { Entity = "melvor2:Crafting", Target = Starter.BestTarget };
            sell.Action = new ActionRef { Entity = Starter.SellEntity };

            Assert.False(Recovery.On(best, true));
            Assert.False(Recovery.On(sell, true));
        }

        [Fact]
        public void It_gives_up_after_two_recoveries_with_nothing_done()
        {
            Assert.False(Recovery.GivenUp(0));
            Assert.False(Recovery.GivenUp(1));
            Assert.True(Recovery.GivenUp(2));
        }

        [Fact]
        public void Any_action_of_the_step_starts_the_count_again()
        {
            Step step = Craft();
            step.Begun = true;
            step.Recoveries = 2;

            Assert.False(Recovery.Performed(step, "melvor2:Mining"));
            Assert.Equal(2, step.Recoveries);
            Assert.True(Recovery.Performed(step, "melvor2:Crafting"));
            Assert.Equal(0, step.Recoveries);
        }

        [Fact]
        public void The_idle_action_does_not_count_for_a_step_that_waits()
        {
            Step step = Craft();
            step.Begun = step.Waiting = true;
            step.Recoveries = 2;

            Assert.False(Recovery.Performed(step, "melvor2:Crafting"));
            Assert.Equal(2, step.Recoveries);
        }

        static PlanLine Line(string item = "Leather") => new() { Item = item, ItemName = item, Action = new ActionRef { Target = item } };

        [Fact]
        public void A_plan_of_open_actions_is_taken()
        {
            Assert.Equal("", Recovery.Refusal(new[] { Line("Hide"), Line() }, new[] { "Leather" }));
        }

        [Fact]
        public void A_plan_is_refused_whole_when_one_line_has_a_problem()
        {
            PlanLine spikes = Line("Spike");
            spikes.Problem = "needs Smithing level 80";

            Assert.Equal("Spike: needs Smithing level 80", Recovery.Refusal(new[] { Line(), spikes }, new[] { "Leather", "Spike" }));
        }

        [Fact]
        public void A_plan_that_trains_or_unlocks_is_refused()
        {
            PlanLine level = Line(), unlock = Line();
            level.LevelNeeded = 40;
            unlock.Unlock = new List<Step> { new() };

            Assert.NotEqual("", Recovery.Refusal(new[] { level }, new[] { "Leather" }));
            Assert.NotEqual("", Recovery.Refusal(new[] { unlock }, new[] { "Leather" }));
        }

        [Fact]
        public void A_plan_that_leaves_out_what_is_short_is_refused()
        {
            PlanLine nothing = Line();
            nothing.Action = null;

            Assert.NotEqual("", Recovery.Refusal(new[] { Line() }, new[] { "Leather", "Spike" }));
            Assert.NotEqual("", Recovery.Refusal(new[] { nothing }, new[] { "Leather" }));
        }

        [Fact]
        public void Its_steps_join_the_steps_group_and_take_its_choice()
        {
            Step step = Craft(choice: WhenShort.MakeMore);
            step.Group = "g1";
            step.GroupName = "Cowls";

            Step tan = Assert.Single(Recovery.MarkFor(step, new List<Step> { Craft() }));

            Assert.True(tan.Recovers);
            Assert.Equal(WhenShort.MakeMore, tan.WhenShort);
            Assert.Equal(("g1", "Cowls"), (tan.Group, tan.GroupName));
        }

        static Step Got(bool done = true) => new() { Recovers = true, Done = done };

        [Fact]
        public void Finished_recovery_steps_go_once_the_step_runs_again()
        {
            Step own = new() { Done = true }, got = Got(), step = new() { Begun = true, Waiting = true };
            var steps = new List<Step> { own, got, step };

            Assert.Empty(Recovery.Spent(steps));
            step.Waiting = false;
            Assert.Equal(new[] { got }, Recovery.Spent(steps));
        }

        [Fact]
        public void They_go_when_the_step_ends_without_running_or_is_taken_off()
        {
            Step got = Got();

            Assert.Equal(new[] { got }, Recovery.Spent(new List<Step> { got, new() { Done = true } }));
            Assert.Equal(new[] { got }, Recovery.Spent(new List<Step> { got }));
        }

        [Fact]
        public void They_stay_until_a_step_that_has_not_begun_does()
        {
            Assert.Empty(Recovery.Spent(new List<Step> { Got(), Got(done: false), new() }));
        }

        [Fact]
        public void A_recovery_steps_own_recovery_goes_with_the_rest()
        {
            Step hide = Got(), leather = Got(), step = new() { Begun = true };

            Assert.Equal(new[] { hide, leather }, Recovery.Spent(new List<Step> { hide, leather, step }));
        }

        [Fact]
        public void Starting_over_clears_the_count_and_a_copy_starts_without_one()
        {
            Step step = Craft(choice: WhenShort.Wait);
            step.Recoveries = 2;

            Assert.Equal((WhenShort.Wait, 0), (step.Copy().WhenShort, step.Copy().Recoveries));
            step.Reset();
            Assert.Equal((WhenShort.Wait, 0), (step.WhenShort, step.Recoveries));
        }

        [Fact]
        public void After_time_away_a_step_looks_again_at_once()
        {
            // Time away runs hours ahead of the clock the game goes back to.
            Step step = Craft();
            step.RetryAt = step.RecoverAt = 28_800;

            step.ClockChanged();

            Assert.Equal((0, 0), (step.RetryAt, step.RecoverAt));
        }

        [Fact]
        public void A_hunt_that_can_go_trapless_is_not_short()
        {
            Assert.True(Hunting.CanStart(new Hunting.Setup(null, true, 0.5, 1), _ => 0));
            Assert.False(Hunting.CanStart(null, _ => 0));
        }

        [Fact]
        public void An_edited_recovery_step_is_still_one()
        {
            Step now = Craft();

            Queue.KeepProgress(new Step { Recovers = true, Action = Craft().Action }, now);

            Assert.True(now.Recovers);
        }
    }
}
