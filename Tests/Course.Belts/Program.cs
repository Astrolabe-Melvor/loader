using System;
using System.Collections.Generic;
using Astrolabe.Course;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Toolbelt;
using GamesByMalcs.Melvor2.Components.ToolbeltEquipping;
using GamesByMalcs.Melvor2.Data.Items;

int passed = 0;
void Check(string name, int refill, long bank, int equipped, int expected, long remaining,
    bool same = true, bool consumable = true, bool reject = false, bool unlocked = true, bool depleted = false)
{
    var game = new Game();
    var owner = new Owner(game);
    var item = new Item { Id = "potion" };
    item.Capabilities.Value = new ToolbeltCapability { CanEquipQuantity = consumable };
    game.Items[item.Id] = item;
    game.Bank[item.Id] = bank;
    var old = new Item { Id = "old" };
    if (equipped > 0 || depleted)
    {
        owner.Toolbelt.Active.Equipped = new() { Item = same ? item : old };
        owner.Toolbelt.Active.Quantity = equipped;
    }
    owner.Toolbelt.Config.ToolbeltSlots[0].UnlockRequirements.AreMet = unlocked;
    owner.ToolbeltEquipping.Reject = reject;
    var slot = new BeltSlot { Slot = "potion", Item = item.Id, Refill = refill };
    var set = new BeltSet { Skill = "skill", Slots = new() { slot } };
    if (refill > 0 && (equipped <= 0 || !same) && unlocked && Belts.OutOf(game, set) == null)
        throw new Exception(name + ": depletion not detected");
    var message = Belts.Apply(game, set);
    if (owner.Toolbelt.Active.Quantity != expected || game.Bank[item.Id] != remaining)
        throw new Exception($"{name}: equipped {owner.Toolbelt.Active.Quantity}, bank {game.Bank[item.Id]}");
    if (same && equipped >= refill && refill > 0 && owner.ToolbeltEquipping.Calls != 0)
        throw new Exception(name + ": unnecessary equip");
    if (!same && !reject && unlocked && bank > 0 && game.Bank.GetValueOrDefault(old.Id) != equipped)
        throw new Exception(name + ": lost replaced items");
    if (reject && same && message.Contains("topped up")) throw new Exception(name + ": false success");
    // Applying again must not withdraw a second batch once the configured total is reached.
    if (refill > 0 && consumable && !reject && unlocked && expected >= refill)
    {
        int calls = owner.ToolbeltEquipping.Calls;
        Belts.Apply(game, set);
        if (owner.ToolbeltEquipping.Calls != calls || game.Bank[item.Id] != remaining)
            throw new Exception(name + ": repeated Apply withdrew more");
    }
    // Queue.Refill uses OutOf followed by Apply only after depletion.
    if (refill > 0 && expected > 0 && same && Belts.OutOf(game, set) != null)
        throw new Exception(name + ": early refill");
    Console.WriteLine("PASS " + name);
    passed++;
}
Check("configured empty slot preserves bank", 10, 100, 0, 10, 90);
Check("partial stock", 10, 3, 0, 3, 0);
Check("top up only shortfall", 10, 100, 4, 10, 94);
Check("partial top up", 10, 3, 4, 7, 0);
Check("already at target", 10, 100, 10, 10, 100);
Check("above target left alone", 10, 100, 20, 20, 100);
Check("empty bank empty slot", 10, 0, 0, 0, 0);
Check("empty bank equipped", 10, 0, 4, 4, 0);
Check("unconfigured whole bank", 0, 100, 0, 100, 0);
Check("unconfigured additive", 0, 100, 4, 104, 0);
Check("negative configuration retains legacy", -1, 100, 4, 104, 0);
Check("different potion returned atomically", 10, 100, 4, 10, 90, same: false);
Check("failed swap retains old potion", 10, 100, 4, 4, 100, same: false, reject: true);
Check("failed top up reports failure", 10, 100, 4, 4, 100, reject: true);
Check("locked slot untouched", 10, 100, 0, 0, 100, unlocked: false);
Check("nonstackable equipment takes one", 10, 100, 0, 1, 99, consumable: false);
Check("large bank configured", 10, long.MaxValue, 0, 10, long.MaxValue - 10);
Check("large bank unconfigured", 0, long.MaxValue, 0, int.MaxValue, long.MaxValue - int.MaxValue);
Check("large target shortfall", int.MaxValue, long.MaxValue, int.MaxValue - 2, int.MaxValue, long.MaxValue - 2);
Check("automatic refill after depletion", 10, 90, 0, 10, 80);
Check("depleted equipped stack refills", 10, 90, 0, 10, 80, depleted: true);
Check("depleted equipped stack empty bank", 10, 0, 0, 0, 0, depleted: true);
Console.WriteLine($"{passed} scenarios passed.");
