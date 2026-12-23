using System.Linq;
using System.Runtime.CompilerServices;
using Astrolabe.UI;
using GamesByMalcs.Melvor2.Data.Items;
using Xunit;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests how a hunt is rated for a plan: with the setup its step will use (<see cref="Hunting.Used"/>), from the
    /// way it is set up now (<see cref="Hunting.Current"/>), and with what a catch uses up
    /// (<see cref="RecipeRate.HuntUses"/>), of which a plan asks for the trap but not the bait
    /// (<see cref="LiveRates.Inputs"/>). The traps and bait are the game's items, made empty, as only which one counts.
    /// </summary>
    public sealed class HuntSetupTests
    {
        static Item NewItem() => (Item)RuntimeHelpers.GetUninitializedObject(typeof(Item));

        [Fact]
        public void Trapless_is_a_setup_that_keeps_everything()
        {
            Hunting.Setup? now = Hunting.Current(trapless: true, trap: NewItem(), chance: 0.65, preserve: 0.1);

            // The game keeps the trap chosen before trapless; trapless is what the hunt uses.
            Assert.NotNull(now);
            Assert.True(now!.Trapless);
            Assert.Null(now.Trap);
            Assert.Equal(1, now.Preserve);
        }

        [Fact]
        public void A_selected_trap_is_the_setup_with_its_preservation()
        {
            Item snare = NewItem();

            Hunting.Setup? now = Hunting.Current(trapless: false, trap: snare, chance: 0.42, preserve: 0.2);

            Assert.Same(snare, now!.Trap);
            Assert.Equal(0.2, now.Preserve);
        }

        [Fact]
        public void No_trap_and_no_trapless_is_no_setup()
        {
            Assert.Null(Hunting.Current(trapless: false, trap: null, chance: 0.5, preserve: 0));
        }

        [Fact]
        public void A_step_that_picks_the_trap_is_rated_with_the_best_one()
        {
            var trapless = new Hunting.Setup(null, true, 0.65, 1);
            var best = new Hunting.Setup(NewItem(), false, 0.8, 0);

            Assert.Same(best, Hunting.Used(pickTraps: true, best: () => best, current: trapless, toMake: () => throw new System.Exception("not asked")));
        }

        [Fact]
        public void A_step_that_leaves_the_trap_is_rated_with_the_setup_now()
        {
            var trapless = new Hunting.Setup(null, true, 0.65, 1);

            Assert.Same(trapless, Hunting.Used(pickTraps: false, best: () => throw new System.Exception("not asked"), current: trapless, toMake: () => throw new System.Exception("not asked")));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void With_no_way_to_trap_it_is_rated_with_the_trap_to_make(bool pickTraps)
        {
            var toMake = new Hunting.Setup(NewItem(), false, 0.5, 0);

            Assert.Same(toMake, Hunting.Used(pickTraps, best: () => null, current: null, toMake: () => toMake));
        }

        [Fact]
        public void The_trap_to_make_is_the_one_the_plan_lists()
        {
            // plan.json's Wild Caribou takes Reinforced Snares and lists its bait too.
            Assert.Equal("ReinforcedSnare", Hunting.TrapToMake(new[] { "BasicSnare", "ReinforcedSnare" }, new[] { "VegeBait", "ReinforcedSnare" }));
        }

        [Fact]
        public void There_is_no_trap_to_make_when_the_plan_lists_none_that_fits()
        {
            Assert.Null(Hunting.TrapToMake(new[] { "BasicSnare" }, new[] { "VegeBait" }));
        }

        [Fact]
        public void A_plan_asks_for_the_trap_but_not_the_bait()
        {
            // A hunt runs without bait, which only helps it, as Fishing's bait does. Planning it in would gather it.
            Item snare = NewItem(), bait = NewItem();

            var uses = RecipeRate.HuntUses(snare, bait, tries: 2, preserve: 0.25);

            var planned = LiveRates.Inputs(uses).ToList();
            Assert.Single(planned);
            Assert.Same(snare, planned[0].Item);
            Assert.Equal(2 * 0.75, planned[0].PerAction, 6);
            Assert.Equal(1, planned[0].ToStart);
        }

        [Fact]
        public void A_trapless_hunt_uses_no_trap()
        {
            var uses = RecipeRate.HuntUses(trap: null, bait: null, tries: 1.5, preserve: 0);

            Assert.Empty(uses);
        }
    }
}
