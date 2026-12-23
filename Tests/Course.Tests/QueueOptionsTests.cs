using System;
using System.IO;
using Xunit;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests that a character's own options are in place by the time the queue says it was loaded: an open Course window
    /// reads the rates right then, and time away may run before any frame.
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
    }
}
