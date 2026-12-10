// Minimal game surface for exercising the real Belts.Apply without the game runtime.
// Equipping models the native additive API and atomic inventory transaction on swaps.
using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Components.Toolbelt;
using GamesByMalcs.Melvor2.Components.ToolbeltEquipping;

namespace GamesByMalcs.Melvor2
{
    public sealed class Game
    {
        public Entities.Registry Entities { get; } = new();
        public Dictionary<string, Item> Items { get; } = new();
        public Dictionary<string, long> Bank { get; } = new();
    }
}
namespace GamesByMalcs.Melvor2.Entities
{
    public class GameEntity { }
    public sealed class Registry
    {
        public GameEntity? Owner;
        public bool TryGetObjectById(string id, out GameEntity? entity) { entity = Owner; return entity != null; }
    }
}
namespace GamesByMalcs.Melvor2.Data.Items
{
    public sealed class Item
    {
        public string Id { get; init; } = "";
        public string DisplayName => Id;
        public Capabilities Capabilities { get; } = new();
    }
    public sealed class Capabilities
    {
        public ToolbeltCapability? Value;
        public bool TryGet<T>(out T? value) where T : class { value = Value as T; return value != null; }
    }
}
namespace GamesByMalcs.Melvor2.Components.Toolbelt
{
    public sealed class Requirements { public bool AreMet = true; }
    public sealed class ToolbeltCapability
    {
        public bool CanEquipQuantity = true;
        public List<object> ConsumesOn { get; } = new() { new() };
        public string FitsInSlot = "potion";
        public Requirements Requirements { get; } = new();
    }
    public sealed class ToolbeltSlot
    {
        public string Id = "potion";
        public string DisplayName => Id;
        public string FitsType = "potion";
        public Requirements UnlockRequirements { get; } = new();
    }
    public sealed class Equipped { public Item Item = null!; }
    public interface IActiveToolbeltSlot { Equipped? Equipped { get; } int Quantity { get; } }
    public sealed class ActiveSlot : IActiveToolbeltSlot
    {
        public Equipped? Equipped { get; set; }
        public int Quantity { get; set; }
    }
    public sealed class ToolbeltComponent
    {
        public sealed class Configuration { public List<ToolbeltSlot> ToolbeltSlots { get; } = new() { new() }; }
        public Configuration Config { get; } = new();
        public ActiveSlot Active { get; } = new();
        public bool TryGetActiveSlot(ToolbeltSlot slot, out IActiveToolbeltSlot? active) { active = Active; return true; }
        public bool IsItemEquipped(Item item) => Active.Equipped?.Item == item;
    }
}
namespace GamesByMalcs.Melvor2.Components.ToolbeltEquipping
{
    public interface IToolbeltEntity
    {
        ToolbeltComponent Toolbelt { get; }
        Equipping ToolbeltEquipping { get; }
    }
    public sealed class Owner : Entities.GameEntity, IToolbeltEntity
    {
        public ToolbeltComponent Toolbelt { get; } = new();
        public Equipping ToolbeltEquipping { get; }
        public Owner(Game game) { ToolbeltEquipping = new(game, Toolbelt); game.Entities.Owner = this; }
    }
    public sealed class Equipping(Game game, ToolbeltComponent belt)
    {
        public int Calls;
        public bool Reject;
        public void EquipItem(Item item, int quantity, ToolbeltSlot slot)
        {
            if (quantity <= 0) throw new ArgumentOutOfRangeException(nameof(quantity));
            Calls++;
            if (Reject || !item.Capabilities.Value!.Requirements.AreMet) return;
            var active = belt.Active;
            bool same = belt.IsItemEquipped(item);
            if (same) quantity = Math.Min(quantity, int.MaxValue - active.Quantity);
            if (game.Bank.GetValueOrDefault(item.Id) < quantity) return;
            game.Bank[item.Id] -= quantity;
            if (!same && active.Equipped is { } old)
                game.Bank[old.Item.Id] = game.Bank.GetValueOrDefault(old.Item.Id) + active.Quantity;
            active.Quantity = same ? active.Quantity + quantity : quantity;
            active.Equipped = new() { Item = item };
        }
        public void UnequipSlot(ToolbeltSlot slot) => throw new Exception("Unexpected unequip");
    }
}
namespace Astrolabe.Course
{
    static class Queue
    {
        public static long BankCount(Game game, string id) => game.Bank.GetValueOrDefault(id);
    }
    static class Catalog
    {
        public static Item? FindItem(Game game, string id) => game.Items.GetValueOrDefault(id);
        public sealed class Stack { public int Quantity { get; set; } public Item Item = null!; }
        public sealed class Inventory { public List<Stack> Stacks { get; } = new(); }
        public sealed class Action { public Inventory Inventory { get; } = new(); }
        public static Action? AnyAction(Game game) => null;
    }
}
