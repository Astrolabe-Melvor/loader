using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests that a character's own options are in place by the time the queue says it was loaded: an open Course window
    /// reads the rates right then, and time away may run before any frame. Also what a queue file gives the options and
    /// progress of recoveries.
    /// </summary>
    public sealed class QueueOptionsTests : IDisposable
    {
        readonly string _folder = Directory.CreateTempSubdirectory("course-queue-").FullName;

        public void Dispose()
        {
            LiveRates.PickTraps = true;
            Directory.Delete(_folder, recursive: true);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void The_trap_option_is_the_opened_characters_when_the_window_hears_of_it(bool picks)
        {
            Directory.CreateDirectory(Path.Combine(_folder, "queues"));
            File.WriteAllText(Path.Combine(_folder, "queues", "Second.json"), $"{{\"HuntTune\":{(picks ? "true" : "false")}}}");
            var queue = new Queue(_folder, _ => { });
            LiveRates.PickTraps = !picks;   // the last character's
            bool? heard = null;
            queue.Changed += () => heard = LiveRates.PickTraps;

            queue.LoadFor("Second");

            Assert.Equal(picks, queue.State.HuntTune);
            Assert.Equal(picks, heard);
        }

        Queue Load(string json)
        {
            Directory.CreateDirectory(Path.Combine(_folder, "queues"));
            File.WriteAllText(Path.Combine(_folder, "queues", "Second.json"), json);
            var queue = new Queue(_folder, _ => { });
            queue.LoadFor("Second");
            return queue;
        }

        [Fact]
        public void A_queue_from_before_recoveries_gets_them_and_avoids_what_its_plans_do()
        {
            Queue queue = Load("""{"PlanAvoid":["Combat","Shops"],"Steps":[{"Goal":"Times","Amount":5}]}""");

            Assert.True(queue.State.Recover);
            Assert.Equal(WhenShort.Default, queue.State.Steps[0].WhenShort);
            Assert.Equal(new[] { "Combat", "Shops" }, queue.State.RecoverAvoid!.Order());
        }

        [Fact]
        public void What_plans_and_recoveries_avoid_is_then_chosen_apart()
        {
            Queue queue = Load("""{"PlanAvoid":["Combat"]}""");
            queue.SetOption(s => s.PlanAvoid.Clear());

            queue.LoadFor("Second");

            Assert.Empty(queue.State.PlanAvoid);
            Assert.Equal(new[] { "Combat" }, queue.State.RecoverAvoid);
        }

        [Fact]
        public void A_recovery_underway_is_there_after_a_restart()
        {
            Queue queue = Load("""{"Recover":false}""");
            queue.Add(new Step { Recovers = true, WhenShort = WhenShort.MakeMore });
            queue.Add(new Step { Recoveries = 1, WhenShort = WhenShort.Wait });

            queue.LoadFor("Second");

            Assert.False(queue.State.Recover);
            Assert.Equal((true, WhenShort.MakeMore), (queue.State.Steps[0].Recovers, queue.State.Steps[0].WhenShort));
            Assert.Equal((1, WhenShort.Wait), (queue.State.Steps[1].Recoveries, queue.State.Steps[1].WhenShort));
        }
    }
}
