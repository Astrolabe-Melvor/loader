using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests when the live rates are read again (<see cref="LiveRates.Due"/>) and what is left of an earlier reading
    /// (<see cref="LiveRates.Restore"/>): one character's rates must not be another's.
    /// </summary>
    public sealed class LiveRatesTests
    {
        [Theory]
        [InlineData(true, true, 59, false)]
        [InlineData(true, true, 60, true)]
        [InlineData(true, false, 1, true)]    // another character was opened
        [InlineData(false, true, 1, true)]    // the plan was loaded again
        public void Rates_are_read_each_minute_and_at_once_for_another_character_or_plan(bool samePlan, bool sameGame, double age, bool due)
        {
            Assert.Equal(due, LiveRates.Due(samePlan, sameGame, age));
        }

        [Fact]
        public void Every_action_has_the_plans_own_rate_again_before_a_reading()
        {
            var errors = new List<string>();
            PlanData data = PlanData.Parse("{\"gameVersion\":\"0.11.9\",\"items\":{},\"rates\":["
                + "{\"id\":\"Hunting:GreenButterfly\",\"skill\":\"Hunting\",\"name\":\"Green Butterfly\",\"level\":20,\"sec\":268.646,\"xp\":2157,\"out\":[],\"in\":[[\"BasicButterflyKit\",31.54]]},"
                + "{\"id\":\"Hunting:BushlandRabbit\",\"skill\":\"Hunting\",\"name\":\"Bushland Rabbit\",\"level\":15,\"sec\":250,\"xp\":2113,\"out\":[],\"in\":[[\"BasicSnare\",27.63]]}]}", errors.Add)!;
            List<PlanData.Rate> plan = data.Rates.ToList();
            // The last character hunts both trapless, faster.
            for (int i = 0; i < plan.Count; i++) data.Rates[i] = plan[i] with { Xp = 9000, In = new() };

            LiveRates.Restore(data, plan);

            Assert.Empty(errors);
            Assert.Equal(2, data.Rates.Count);
            Assert.Same(plan[0], data.Rates[0]);
            Assert.Same(plan[1], data.Rates[1]);
        }
    }
}
