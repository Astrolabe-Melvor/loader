using System;
using System.Reflection;
using GamesByMalcs.Melvor2.Components.Inventories;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Tooltips;
using GamesByMalcs.Melvor2.UIServices;
using Godot;
using MelvorModLoader;

namespace Astrolabe.Spyglass;

/// <summary>Reads the native tooltip's actual binding; never infers an item from text or an icon.</summary>
sealed class ItemHover
{
    const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly PropertyInfo? PanelProperty = typeof(ItemInfoTooltip).GetProperty("ItemInfo", PrivateInstance);
    static readonly PropertyInfo? ItemProperty = typeof(ItemInfoPanel).GetProperty("Item", PrivateInstance);
    static readonly PropertyInfo? StackProperty = typeof(ItemInfoPanel).GetProperty("ItemStack", PrivateInstance);
    readonly string _folder;
    readonly Action<string> _log;
    ItemInfoTooltip? _tooltip;
    Label? _sources;
    bool _disabled;
    ulong _nextSearch;

    public ItemHover(string folder, Action<string> log) { _folder = folder; _log = log; }

    ItemInfoPanel? Panel => PanelProperty?.GetValue(_tooltip) as ItemInfoPanel;
    Item? BoundItem => Panel is ItemInfoPanel panel
        ? (StackProperty?.GetValue(panel) as IReadonlyItemStack)?.Item ?? ItemProperty?.GetValue(panel) as Item : null;

    bool FindTooltip()
    {
        if (_disabled) return false;
        if (_tooltip != null && GodotObject.IsInstanceValid(_tooltip) && _tooltip.IsInsideTree()) return true;
        _tooltip = null;
        _sources = null;
        if (Time.GetTicksMsec() < _nextSearch) return false;
        _nextSearch = Time.GetTicksMsec() + 500;
        _tooltip = GameAccess.FindNode<ItemInfoTooltip>();
        return _tooltip != null;
    }

    public Item? Hovered()
    {
        try
        {
            Control? hovered = ((SceneTree)Engine.GetMainLoop()).Root.GetViewport().GuiGetHoveredControl();
            for (Node? node = hovered; node != null; node = node.GetParent())
            {
                // The public stack binding also works before a tooltip becomes visible.
                if (node is ItemStackButton button && button.Stack != null) return button.Stack.Item;
                foreach (Node child in node.GetChildren())
                    if (child is ServiceLocatedItemTooltip binding && binding.Labelling == node)
                        return binding.ItemStack?.Item ?? binding.Item;
            }
            if (!FindTooltip() || !_tooltip!.IsVisibleInTree()) return null;
            Control? target = _tooltip.CurrentTarget;
            if (target == null || !GodotObject.IsInstanceValid(target) || !target.IsVisibleInTree()) return null;
            // Interactive tooltips may remain open after leaving the source.
            for (Node? node = hovered; node != null; node = node.GetParent())
                if (node == target) return BoundItem;
        }
        catch (Exception e)
        {
            _log("Could not read hovered item: " + e.Message);
        }
        return null;
    }

    public void Tick(string key)
    {
        try
        {
            if (!FindTooltip() || !_tooltip!.IsVisibleInTree()) return;
            if (PanelProperty == null || ItemProperty == null || StackProperty == null)
                throw new InvalidOperationException("Native item tooltip binding is not supported by this game version.");
            Item? item = BoundItem;
            if (_sources == null)
            {
                ItemInfoPanel? panel = Panel;
                if (panel == null || panel.GetChildCount() != 1) throw new InvalidOperationException("Unexpected native item tooltip layout.");
                // PanelContainer fits one content child. Preserve that child and
                // its bindings, and put our plain label underneath it.
                Node content = panel.GetChild(0);
                var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                panel.AddChild(column);
                content.Reparent(column);
                _sources = new Label
                {
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                    CustomMinimumSize = new Vector2(300, 0),
                    MouseFilter = Control.MouseFilterEnum.Ignore
                };
                column.AddChild(_sources);
            }
            _sources.Visible = item != null;
            if (item == null) return;
            Lookup? data = Lookup.Get(_folder, _log);
            string id = item.Id.StartsWith("MelvorBase:", StringComparison.Ordinal) ? item.Id["MelvorBase:".Length..] : item.Id;
            string text = "How to get it (Spyglass)\n";
            if (data == null) text += "Item data: " + Lookup.State + ".";
            else
            {
                data.Items.TryGetValue(id, out Entry? entry);
                text += SourceSummary.Format(entry);
            }
            text += key.Length > 0 ? $"\n{key}: look up this item" : "\nOpen Spyglass for details";
            if (_sources.Text != text) _sources.Text = text;
        }
        catch (Exception e)
        {
            _disabled = true;
            if (_sources != null && GodotObject.IsInstanceValid(_sources)) _sources.Visible = false;
            _log("Native item tooltip integration disabled: " + e.Message);
        }
    }
}
