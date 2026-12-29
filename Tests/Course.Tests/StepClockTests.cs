using System.Linq;
using Xunit;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests a step's timers after time away, which runs hours ahead of the clock the game goes back to.
    /// </summary>
    public sealed class StepClockTests
    {
        const double HoursAhead = 28_800;

        [Fact]
        public void After_time_away_no_timer_of_a_step_is_still_ahead()
        {
            // Every double on Step is a time on the queue's clock, so a timer added later is checked too.
            var timers = typeof(Step).GetProperties().Where(p => p.PropertyType == typeof(double)).ToList();
            Assert.Contains(timers, p => p.Name == nameof(Step.RetryAt));
            var step = new Step();
            foreach (var timer in timers) timer.SetValue(step, HoursAhead);
            step.FailedUntil["Oak"] = HoursAhead;

            step.ClockChanged();

            Assert.Empty(timers.Where(p => (double)p.GetValue(step)! != 0).Select(p => p.Name));
            Assert.Empty(step.FailedUntil);
        }

        [Fact]
        public void After_time_away_a_step_has_all_its_refills_and_food_runs_again()
        {
            // A window from 0 isn't over until the game has been open that long, so the counts must start again with it.
            var step = new Step { Refills = 3, FoodRuns = 3 };

            step.ClockChanged();

            Assert.Equal((0, 0), (step.Refills, step.FoodRuns));
        }
    }
}
