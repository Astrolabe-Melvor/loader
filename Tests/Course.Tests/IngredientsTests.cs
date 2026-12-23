using System.Collections.Generic;
using GamesByMalcs.Melvor2.Entities.Herblore;
using Xunit;
using Input = Astrolabe.Course.Ingredients.Input;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests the rules of steps that gather their own ingredients (<see cref="Ingredients"/>): when a step is short of
    /// one, what an action is worth when the bank feeds it first and gathering does the rest, and when a step leaves
    /// the action it is on for a better one.
    /// </summary>
    public sealed class IngredientsTests
    {
        const double Never = double.PositiveInfinity;

        [Theory]
        [InlineData(3, 0, true)]     // 3 leather left and a cowl takes 5: it can't start
        [InlineData(5, 0, false)]
        [InlineData(13, 10, true)]   // self-funded: 10 of the 13 are kept aside
        [InlineData(15, 10, false)]
        public void An_action_that_is_not_underway_is_short_below_a_whole_recipe(int have, int keep, bool isShort)
        {
            Assert.Equal(isShort, Ingredients.Short(have, keep, start: 5, underway: false));
        }

        [Theory]
        [InlineData(9, 0, false)]    // a Herblore batch of 10 with one bottle filled: stopping it would waste the brew
        [InlineData(0, 0, true)]
        [InlineData(11, 10, false)]
        [InlineData(10, 10, true)]
        public void An_action_underway_is_short_once_nothing_is_left(int have, int keep, bool isShort)
        {
            Assert.Equal(isShort, Ingredients.Short(have, keep, start: 10, underway: true));
        }

        [Theory]
        [InlineData(HerbloreRecipeState.Preparing, false)]   // the batch before is bottled, and this one not yet brewed
        [InlineData(HerbloreRecipeState.Heating, true)]
        [InlineData(HerbloreRecipeState.Stirring, true)]
        [InlineData(HerbloreRecipeState.Bottling, true)]
        public void A_running_herblore_batch_is_underway_once_it_is_brewing(HerbloreRecipeState state, bool underway)
        {
            Assert.Equal(underway, Ingredients.Underway(running: true, state));
        }

        [Fact]
        public void Any_other_action_is_underway_while_it_runs()
        {
            Assert.True(Ingredients.Underway(running: true, batch: null));
            Assert.False(Ingredients.Underway(running: false, batch: null));
            Assert.False(Ingredients.Underway(running: false, HerbloreRecipeState.Bottling));
        }

        // An hour makes 1,000 worth from 100 ore, which sells at 2 and takes 0.01 hours each to gather.
        static Input Ore(int bank, double hours = 0.01, int start = 1) => new(PerHour: 100, Start: start, Bank: bank, GatherHours: hours, Price: 2);

        static double? Worth(params Input[] inputs) => Ingredients.BankFirst(1000, inputs);

        static void Near(double expected, double? actual) => Assert.Equal(expected, Assert.NotNull(actual), 6);

        [Fact]
        public void Fed_by_the_bank_for_an_hour_it_costs_the_ingredients_sale_value()
        {
            Near(1000 - 200, Worth(Ore(bank: 100)));
            Near(1000 - 200, Worth(Ore(bank: 5000)));
        }

        [Fact]
        public void With_none_in_the_bank_it_costs_the_time_to_gather()
        {
            Near(1000 / 2.0, Worth(Ore(bank: 0)));
        }

        [Fact]
        public void With_some_in_the_bank_the_rest_of_the_hour_is_gathered()
        {
            // 25 from the bank cost 50 in sales; the other 75 take 0.75 hours.
            Near((1000 - 50) / 1.75, Worth(Ore(bank: 25)));
        }

        [Fact]
        public void Each_ingredient_is_split_on_its_own()
        {
            Near((1000 - 200) / 2.0, Worth(Ore(bank: 100), Ore(bank: 0)));
        }

        [Fact]
        public void What_cannot_be_gathered_is_rated_while_the_bank_lasts()
        {
            // Half an hour's stock: 500 made, 100 of ingredients sold off, in half an hour.
            Near((500 - 100) / 0.5, Worth(Ore(bank: 50, hours: Never)));
        }

        [Fact]
        public void The_ingredient_that_runs_out_first_sets_how_long_the_bank_lasts()
        {
            // A quarter of an hour: 25 of each. The second is gathered, 0.25 hours for its 25.
            Near((250 - 50) / 0.5, Worth(Ore(bank: 25, hours: Never), Ore(bank: 0)));
        }

        [Fact]
        public void It_cannot_run_without_a_whole_recipe_of_what_cannot_be_gathered()
        {
            Assert.Null(Worth(Ore(bank: 0, hours: Never)));
            Assert.Null(Worth(Ore(bank: 4, hours: Never, start: 5)));
            Assert.NotNull(Worth(Ore(bank: 5, hours: Never, start: 5)));
        }

        [Fact]
        public void An_action_that_uses_nothing_is_worth_what_it_makes()
        {
            Near(1000, Worth());
        }

        static ActionRef Act(string target) => new() { Entity = "melvor2:Smithing", Target = target, Label = target };

        static List<(ActionRef, double)> Ranked(params (string Target, double Score)[] of)
        {
            var list = new List<(ActionRef, double)>();
            foreach (var (target, score) in of) list.Add((Act(target), score));
            return list;
        }

        [Fact]
        public void A_step_stays_on_its_action_while_another_is_only_a_little_better()
        {
            // Using up the bank lowers an action's rate, so two close ones would take turns at every check.
            Assert.Equal("Iron", Ingredients.Pick(Ranked(("Steel", 105), ("Iron", 100)), Act("Iron"))!.Target);
        }

        [Fact]
        public void A_step_leaves_its_action_for_a_clearly_better_one()
        {
            Assert.Equal("Steel", Ingredients.Pick(Ranked(("Steel", 120), ("Iron", 100)), Act("Iron"))!.Target);
        }

        [Fact]
        public void A_step_whose_action_can_no_longer_run_takes_the_best()
        {
            Assert.Equal("Steel", Ingredients.Pick(Ranked(("Steel", 100)), Act("Iron"))!.Target);
            Assert.Equal("Steel", Ingredients.Pick(Ranked(("Steel", 100)), null)!.Target);
            Assert.Null(Ingredients.Pick(Ranked(), Act("Iron")));
        }

        [Fact]
        public void An_action_with_no_known_rate_gives_way_to_one_with_a_rate()
        {
            Assert.Equal("Steel", Ingredients.Pick(Ranked(("Steel", 100), ("Iron", double.NaN)), Act("Iron"))!.Target);
        }
    }
}
