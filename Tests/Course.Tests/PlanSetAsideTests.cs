using System.Collections.Generic;
using Xunit;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests what a plan for several items keeps of the bank (<see cref="Planner.SetAside"/>): an Ironsteel Spike Shield
    /// takes bars and spikes, and the spikes are made from bars, which must not be the shield's.
    /// </summary>
    public sealed class PlanSetAsideTests
    {
        static readonly Dictionary<string, int> Bank = new() { ["IronsteelBar"] = 30, ["IronsteelSpike"] = 2 };

        static Dictionary<string, double> SetAside(params (string, int)[] wants) =>
            Planner.SetAside(wants, item => Bank.TryGetValue(item, out int n) ? n : 0);

        [Fact]
        public void What_is_wanted_is_kept_from_the_other_items_ingredients()
        {
            Assert.Equal(20, SetAside(("IronsteelBar", 20), ("IronsteelSpike", 10))["IronsteelBar"]);
        }

        [Fact]
        public void No_more_is_kept_than_the_bank_holds()
        {
            Assert.Equal(2, SetAside(("IronsteelBar", 20), ("IronsteelSpike", 10))["IronsteelSpike"]);
        }
    }
}
