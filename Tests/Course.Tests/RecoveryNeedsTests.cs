using System.Collections.Generic;
using System.Linq;
using Xunit;
using Need = Astrolabe.Course.Recovery.Need;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests what the rest of a step uses (<see cref="Recovery.Needs"/>): every ingredient, for item goals and Times
    /// goals, and how many of each its next action needs to start.
    /// </summary>
    public sealed class RecoveryNeedsTests
    {
        static List<Need> Needs(PlanData.Rate rate, params (string? Item, double Left)[] goals) => Recovery.Needs(rate, goals);

        // An Ironsteel Spike Shield from 2 bars and 10 spikes, one every 4 s.
        static readonly PlanData.Rate Shield = new("Smithing:IronsteelSpikeShield", "Smithing", "Ironsteel Spike Shield", 1, 4, 0,
            new List<(string, double)> { ("Shield", 900) }, new List<(string, double)> { ("Bar", 1800), ("Spike", 9000) })
        { Uses = new() { new("Bar", 2, 2), new("Spike", 10, 10) } };

        // A cowl from 5 leather, one every 4 s. Preservation keeps 1 in 5, so each uses 4; a quarter are doubled.
        static readonly PlanData.Rate Cowl = new("Crafting:HardLeatherCowl", "Crafting", "Hard Leather Cowl", 1, 4, 0,
            new List<(string, double)> { ("Cowl", 1125) }, new List<(string, double)> { ("Leather", 3600) })
        { Uses = new() { new("Leather", 5, 4) } };

        // A live Herblore rate: batches of 10 bottles in 50 s, 8 potions and one herb a bottle.
        static readonly PlanData.Rate Potion = new("Herblore:AstrologyPotionP1A", "Herblore", "Astrology Potion I", 1, 50, 0,
            new List<(string, double)> { ("Potion", 5760) }, new List<(string, double)> { ("Herb", 720) })
        { Batch = 10, Done = 10, Uses = new() { new("Herb", 10, 10) } };

        // A hunt that takes 4 traps for each catch on average, with one in the bank to start.
        static readonly PlanData.Rate Hunt = new("Hunting:WildChicken", "Hunting", "Wild Chicken", 1, 60, 0,
            new List<(string, double)> { ("RawChicken", 60) }, new List<(string, double)> { ("Snare", 240) })
        { Uses = new() { new("Snare", 1, 4) } };

        [Fact]
        public void Every_ingredient_is_listed_with_what_the_rest_of_the_step_uses()
        {
            Assert.Equal(new[] { new Need("Bar", 20, 2), new Need("Spike", 100, 10) }, Needs(Shield, ("Shield", 10)));
        }

        [Fact]
        public void Items_to_make_count_doubling_and_preservation_at_their_average()
        {
            // 10 cowls take 8 crafts: 5 leather for the first, 4 on average for the other 7.
            Assert.Equal(new[] { new Need("Leather", 33, 5) }, Needs(Cowl, ("Cowl", 10)));
        }

        [Fact]
        public void Times_left_are_that_many_actions_whatever_they_make()
        {
            Assert.Equal(new[] { new Need("Leather", 41, 5) }, Needs(Cowl, (null, 10)));
        }

        [Fact]
        public void With_several_goals_the_one_that_takes_least_decides()
        {
            Assert.Equal(new[] { new Need("Leather", 9, 5) }, Needs(Cowl, ("Cowl", 100), (null, 2)));
            Assert.Equal(new[] { new Need("Leather", 5, 5) }, Needs(Cowl, ("Cowl", 1), (null, 50)));
        }

        [Fact]
        public void A_goal_already_reached_needs_nothing()
        {
            Assert.Empty(Needs(Cowl, ("Cowl", 0), (null, 5)));
        }

        [Fact]
        public void A_goal_for_an_item_the_action_does_not_make_is_passed_over()
        {
            Assert.Empty(Needs(Cowl, ("Shield", 5)));
            Assert.Equal(new[] { new Need("Leather", 5, 5) }, Needs(Cowl, ("Shield", 5), (null, 1)));
        }

        [Fact]
        public void A_herblore_time_is_one_bottle()
        {
            Assert.Equal(new[] { new Need("Herb", 25, 10) }, Needs(Potion, (null, 25)));
        }

        [Fact]
        public void Fewer_bottles_left_than_a_batch_need_only_their_own_herbs()
        {
            Assert.Equal(new[] { new Need("Herb", 5, 5) }, Needs(Potion, (null, 5)));
            Assert.Equal(new[] { new Need("Herb", 3, 3) }, Needs(Potion, ("Potion", 24)));
        }

        [Fact]
        public void No_less_is_planned_than_the_next_batch_needs_to_start()
        {
            // A bottle keeps its herb half the time: 10 bottles use about 6, but the batch starts with 10.
            PlanData.Rate kept = Potion with { In = new() { ("Herb", 360) }, Uses = new() { new("Herb", 10, 5) } };

            Assert.Equal(new[] { new Need("Herb", 10, 10) }, Needs(kept, (null, 10)));
        }

        [Fact]
        public void One_catch_needs_the_traps_it_takes_on_average_not_only_one_to_start()
        {
            Assert.Equal(new[] { new Need("Snare", 4, 1) }, Needs(Hunt, ("RawChicken", 1)));
            Assert.Equal(new[] { new Need("Snare", 12, 1) }, Needs(Hunt, (null, 3)));
        }

        [Fact]
        public void Without_per_action_amounts_the_average_is_planned()
        {
            Assert.Equal(new[] { new Need("Leather", 32, 1) }, Needs(Cowl with { Uses = new() }, ("Cowl", 10)));
            Assert.Equal(new[] { new Need("Leather", 40, 1) }, Needs(Cowl with { Uses = new() }, (null, 10)));
        }

        [Fact]
        public void An_action_that_uses_nothing_needs_nothing()
        {
            Assert.Empty(Needs(Cowl with { In = new(), Uses = new() }, ("Cowl", 10)));
        }
    }
}
