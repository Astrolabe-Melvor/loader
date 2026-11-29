using System.IO;
using System.Text.Json;
using Godot;
using MelvorModLoader;
using Astrolabe.UI;

namespace Astrolabe.Spyglass;

/// <summary>Astrolabe Spyglass: look up any item's sources, uses and unlocks in game, and plan it in Course.</summary>
public sealed class SpyglassMod : IMod
{
    SpyglassWindow? _window;
    ModWindow? _entry;
    TooltipSources? _tips;
    string _folder = "";
    System.Action<string> _log = _ => { };

    sealed class Settings { public bool Tooltips { get; set; } = true; }
    Settings _settings = new();
    string SettingsFile => Path.Combine(_folder, "settings.json");

    public void OnLoad(ModContext ctx)
    {
        _folder = ctx.Directory;
        _log = ctx.Log;
        try { if (File.Exists(SettingsFile)) _settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsFile)) ?? new(); }
        catch { _settings = new(); }
        _entry = ctx.AddWindow("Spyglass", Toggle, Key.F10);
        _entry.Changed += () => _window?.SetKeyLabel(_entry.KeyLabel);
        _tips = new TooltipSources(_folder, _log, () => _entry?.KeyLabel ?? "") { On = _settings.Tooltips };
        // Other mods can open an item here: Messages.Publish("spyglass.show", "item id").
        Messages.Subscribe("spyglass.show", d => { if (d is string id) { Ensure(); _window!.LookUp(id); } });
        Lookup.Get(_folder, _log);   // start the download early
        // The game updated: items may have changed, so fetch fresh data instead of waiting a day.
        Messages.Subscribe("loader.gameupdated", _ => Lookup.Refresh(_folder, _log));
        ctx.Frame += () => _window?.Tick();
        ctx.Log("Ready. F10 opens Spyglass, or looks up the item under the mouse.");
    }

    void SetTips(bool on)
    {
        _settings.Tooltips = on;
        if (_tips != null) _tips.On = on;
        try { File.WriteAllText(SettingsFile, JsonSerializer.Serialize(_settings)); } catch { }
    }

    void Ensure()
    {
        if (_window != null) return;
        _window = new SpyglassWindow(_folder, _log, _settings.Tooltips, SetTips);
        _window.SetKeyLabel(_entry!.KeyLabel);
    }

    /// <summary>
    /// The Spyglass key: over an item (bank slot, shop, drop list, anything with an item tooltip) it opens Spyglass on
    /// that item; anywhere else, or over the item already shown, it opens or closes the window.
    /// </summary>
    void Toggle()
    {
        Ensure();
        GamesByMalcs.Melvor2.Data.Items.Item? item = _tips?.Hovered();
        string? local = item?.Id.StartsWith("MelvorBase:") == true ? item.Id["MelvorBase:".Length..] : null;
        if (local != null && !(_window!.Visible && _window.Current == local)) _window.LookUp(item!.Id);
        else _window!.Toggle();
    }
}
