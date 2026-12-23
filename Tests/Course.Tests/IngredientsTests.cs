using Xunit;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests the rules of steps that gather their own ingredients (<see cref="Ingredients"/>): when a step is short of
    /// one.
    /// </summary>
    public sealed class IngredientsTests
    {
        [Theory]
        [InlineData(3, 0, true)]     // 3 leather left and a cowl takes 5: it can't start
        [InlineData(5, 0, false)]
        [InlineData(13, 10, true)]   // self-funded: 10 of the 13 are kept aside
        [InlineData(15, 10, false)]
        public void An_action_that_is_not_running_is_short_below_a_whole_recipe(int have, int keep, bool isShort)
        {
            Assert.Equal(isShort, Ingredients.Short(have, keep, start: 5, running: false));
        }

        [Theory]
        [InlineData(9, 0, false)]    // a Herblore batch of 10 with one bottle filled: stopping it would waste the brew
        [InlineData(0, 0, true)]
        [InlineData(11, 10, false)]
        [InlineData(10, 10, true)]
        public void A_running_action_is_short_once_nothing_is_left(int have, int keep, bool isShort)
        {
            Assert.Equal(isShort, Ingredients.Short(have, keep, start: 10, running: true));
        }
    }
}
