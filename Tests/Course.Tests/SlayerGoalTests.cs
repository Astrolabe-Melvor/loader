using System;
using Xunit;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests that a Slayer tasks step whose goal is met ends on its next turn, also while it waits. These turns end
    /// before the queue looks at the game, so they run without one.
    /// </summary>
    public sealed class SlayerGoalTests
    {
        static Step Begun(string target, Goal goal, int amount) => new()
        {
            Action = new ActionRef { Entity = "melvor2:Attack", Target = target, Label = "Slayer tasks" },
            Goal = goal, Amount = amount, Begun = true, StartedUtc = DateTime.UtcNow,
        };

        static void EndsOnItsTurn(Step step)
        {
            var queue = new Queue("", _ => { });
            queue.State.Steps.Add(step);

            Assert.True(queue.Run(null!, step, 1));
            Assert.True(step.Finished);
            Assert.Equal("done", step.State);
        }

        [Theory]
        [InlineData(Slayer.Target)]
        [InlineData(Slayer.MasterPrefix + "melvor2:Galan")]
        public void The_last_wanted_task_ends_the_step_before_it_looks_for_another(string target)
        {
            Step step = Begun(target, Goal.Times, 5);
            step.TimesDone = 5;

            EndsOnItsTurn(step);
        }

        [Fact]
        public void Time_that_passes_while_it_waits_ends_the_step()
        {
            Step step = Begun(Slayer.MasterPrefix + "melvor2:Galan", Goal.Minutes, 60);
            step.StartedUtc = DateTime.UtcNow.AddMinutes(-61);
            step.Waiting = true;
            step.RetryAt = 1000;

            EndsOnItsTurn(step);
        }
    }
}
