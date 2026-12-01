using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using Godot;
using MelvorModLoader;
using Astrolabe.UI;
using GamesByMalcs.Melvor2.Data.Currencies;

namespace Astrolabe.Hold;

/// <summary>F9: what the bank is worth, a rule per item (keep some, or always sell), shop rules, and a history of both.</summary>
sealed class HoldWindow
{
    readonly Keeper _k;
    readonly KitWindow _win;
    readonly Button[] _tabButtons = new Button[4];
    readonly Control[] _panels = new Control[4];

    // cleanup
    readonly Label _cleanSummary, _cleanMsg;
    readonly Tree _clean;
    readonly HashSet<string> _cleanTicked = new();
    List<CleanRow> _cleanRows = new();
    int _tab;

    readonly Label _summary, _due, _ruleFor, _soldTotal;
    OptionButton _soldShow = null!;
    Control _soldTop = null!;
    readonly Dictionary<string, bool> _soldOpen = new();
    readonly Dictionary<string, bool> _cleanOpen = new();
    List<string> _tabNames = new();
    readonly HFlowContainer _tabs;
    readonly LineEdit _search;
    readonly OptionButton _show, _rule;
    readonly SpinBox _keep;
    readonly Button _apply, _sellNow, _sellRules;
    readonly CheckBox _auto;
    readonly Tree _table, _sold;
    int _tabFilter = -1;
    string? _selected;
    List<Row> _rows = new();

    // shop
    readonly Label _shopSummary, _offerFor, _buyDue, _buyMsg, _makeNote;
    readonly Button _makeIt;
    readonly Control _makeRow;
    readonly LineEdit _shopSearch;
    readonly OptionButton _shopShow, _shopCat, _buyRule;
    readonly SpinBox _buyKeep, _buyQty;
    readonly Button _saveBuy, _buyNow, _buyRules, _ruleAll, _up, _down;
    readonly OptionButton _order;
    readonly CheckBox _autoBuy;
    readonly Tree _shop;
    readonly HFlowContainer _reserves;
    string? _offer;
    List<Offer> _offers = new();

    public HoldWindow(Keeper k)
    {
        _k = k;
        _win = new KitWindow("Hold", "what your bank is worth, what to keep, and what to buy", new Vector2(980, 0));
        _win.SetPage("tab0");   // each tab has its own size
        _win.SetHelp(Help.Text);

        var tabRow = new HBoxContainer();
        string[] names = { "Bank", "Shop", "History", "Cleanup" };
        for (int i = 0; i < names.Length; i++)
        {
            int at = i;
            _tabButtons[i] = Kit.Btn(names[i], () => Show(at));
            _tabButtons[i].ThemeTypeVariation = "Tab";
            _tabButtons[i].ToggleMode = true;
            tabRow.AddChild(_tabButtons[i]);
        }
        tabRow.MoveChild(_tabButtons[3], 1);   // Cleanup sits next to Bank
        _tabButtons[3].TooltipText = "What in your bank is safe to sell: spare gear, gear you've outgrown, and items nothing uses";
        _win.Body.AddChild(tabRow);

        // ---- bank ----
        var bank = Panel(0);
        _summary = Kit.Label("", null, 14);
        bank.AddChild(_summary);
        _tabs = new HFlowContainer();
        _tabs.AddThemeConstantOverride("h_separation", 6);
        bank.AddChild(_tabs);

        _search = new LineEdit { PlaceholderText = "Search the bank", CustomMinimumSize = new Vector2(260, 0) };
        _search.TextChanged += _ => Fill();
        _show = new OptionButton { CustomMinimumSize = new Vector2(220, 0) };
        foreach (string s in new[] { "Everything, most valuable first", "Only items with a rule", "Only items without a rule", "Worth nothing to sell" }) _show.AddItem(s);
        _show.ItemSelected += _ => Fill();
        bank.AddChild(Kit.Row(_search, _show));

        _table = new Tree { Columns = 6, ColumnTitlesVisible = true, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row, CustomMinimumSize = new Vector2(0, 300), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        string[] cols = { "Item", "In the bank", "Sells for", "Worth", "Tab", "Rule" };
        int[] widths = { 260, 100, 90, 100, 130, 190 };
        for (int c = 0; c < cols.Length; c++)
        {
            _table.SetColumnTitle(c, cols[c]);
            _table.SetColumnTitleAlignment(c, HorizontalAlignment.Left);
            _table.SetColumnCustomMinimumWidth(c, widths[c]);
            _table.SetColumnExpand(c, c == 0);
        }
        _table.ItemSelected += () => Select(_table.GetSelected()?.GetMetadata(0).AsString());
        bank.AddChild(_table);

        // Rule for the selected item.
        _ruleFor = Kit.Label("Pick an item to give it a rule or sell it.", null, 13, "Dim");
        _ruleFor.CustomMinimumSize = new Vector2(250, 0);
        _rule = new OptionButton { CustomMinimumSize = new Vector2(230, 0) };
        _rule.AddItem("No rule");
        _rule.AddItem("Keep some, sell the rest");
        _rule.AddItem("Junk: always sell all");
        _rule.ItemSelected += _ => { _keep!.Visible = _rule.Selected == 1; };
        _keep = Kit.Spin(new SpinBox { MinValue = 0, MaxValue = 100_000_000, Value = 100, Prefix = "keep", CustomMinimumSize = new Vector2(150, 0), Visible = false });
        _apply = Kit.Btn("Save rule", SaveRule, action: true);
        _sellNow = Kit.Btn("Sell all now", () => SellSelected());
        bank.AddChild(Kit.Row(_ruleFor, _rule, _keep, _apply, _sellNow));

        _due = Kit.Label("", null, 13, "Dim");
        _due.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _sellRules = Kit.Btn("Sell by my rules now", () =>
        {
            if (KitGame.Current is not Game g) return;
            var due = _k.Due(g);
            if (due.Count > 0) Messages.Publish("anchor.backup", $"before Hold sold by its rules ({due.Count} item{(due.Count == 1 ? "" : "s")})");
            _k.SellByRules(g, auto: false);
        }, action: true);
        _auto = Kit.Check("Sell by my rules automatically", false, on => _k.SetAuto(on), "Checked every 10 seconds while you play. Locked bank stacks are never sold.");
        bank.AddChild(Kit.Row(_due, _auto, _sellRules));

        // Bury all and Open all: a confirm line first, saying what they would use and give.
        Button buryBtn = WithTip(Kit.Btn("Bury all", () => AskBulk(bury: true)), "Bury every buryable item (bones and the like) for its currency. Locked stacks and what your rules keep are left.");
        Button openBtn = WithTip(Kit.Btn("Open all", () => AskBulk(bury: false)), "Open every chest and pack you can open. Locked stacks and what your rules keep are left; stops when the bank is full.");
        _bulkMsg = Kit.Label("", null, 13, "Dim");
        _bulkMsg.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _bulkMsg.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _bulkMsg.CustomMinimumSize = new Vector2(400, 0);
        _bulkYes = Kit.Btn("Yes", DoBulk, action: true);
        _bulkNo = Kit.Btn("Cancel", () => { _bulkLines = null; _bulkYes.Visible = _bulkNo.Visible = false; Say(_bulkMsg, ""); });
        _bulkYes.Visible = _bulkNo.Visible = false;
        _bulkMsg.Visible = false;
        bank.AddChild(Kit.Row(buryBtn, openBtn, _bulkMsg, _bulkYes, _bulkNo));

        // ---- shop ----
        var shop = Panel(1);
        _shopSummary = Kit.Label("", null, 14);
        shop.AddChild(_shopSummary);
        _shopSearch = new LineEdit { PlaceholderText = "Search the shop", CustomMinimumSize = new Vector2(240, 0) };
        _shopSearch.TextChanged += _ => FillShop();
        _shopShow = new OptionButton { CustomMinimumSize = new Vector2(230, 0) };
        foreach (string s in new[] { "Ready to buy now", "Everything you can see", "Never bought", "Upgrades (buy limit)", "Items (no buy limit)", "Only purchases with a rule", "Owned or bought before" }) _shopShow.AddItem(s);
        _shopShow.Select(1);
        _shopShow.ItemSelected += _ => FillShop();
        _shopCat = new OptionButton { CustomMinimumSize = new Vector2(200, 0) };
        _shopCat.ItemSelected += _ => FillShop();
        shop.AddChild(Kit.Row(_shopSearch, _shopShow, _shopCat));

        _shop = new Tree { Columns = 5, ColumnTitlesVisible = true, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row, CustomMinimumSize = new Vector2(0, 280), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        string[] shcols = { "Purchase", "Category", "Costs", "Status", "Rule" };
        int[] shw = { 230, 110, 150, 210, 160 };
        for (int c = 0; c < shcols.Length; c++)
        {
            _shop.SetColumnTitle(c, shcols[c]);
            _shop.SetColumnTitleAlignment(c, HorizontalAlignment.Left);
            _shop.SetColumnCustomMinimumWidth(c, shw[c]);
            _shop.SetColumnExpand(c, c is 0 or 3 or 4);
            _shop.SetColumnClipContent(c, true);
        }
        _shop.ItemSelected += () => SelectOffer(_shop.GetSelected()?.GetMetadata(0).AsString());
        shop.AddChild(_shop);

        // Rule and buy for the selected purchase. The rule list only offers what fits the purchase.
        _offerFor = Kit.Label("Pick a purchase to give it a rule or buy it.", null, 13, "Dim");
        _offerFor.CustomMinimumSize = new Vector2(240, 0);
        _buyRule = new OptionButton { CustomMinimumSize = new Vector2(220, 0) };
        _buyRule.ItemSelected += _ => _buyKeep!.Visible = _buyRule.GetSelectedId() == 3;
        _buyKeep = Kit.Spin(new SpinBox { MinValue = 1, MaxValue = 100_000_000, Value = 100, Prefix = "keep", CustomMinimumSize = new Vector2(170, 0), Visible = false });
        _saveBuy = Kit.Btn("Save rule", SaveBuyRule, action: true);
        _up = Kit.Btn("Earlier", () => Move(-1));
        _up.TooltipText = "Buy this one before the rule above it.";
        _down = Kit.Btn("Later", () => Move(1));
        _down.TooltipText = "Buy this one after the rule below it.";
        _buyQty = Kit.Spin(new SpinBox { MinValue = 1, MaxValue = 100_000, Value = 1, Prefix = "x", CustomMinimumSize = new Vector2(110, 0) });
        _buyQty.ValueChanged += _ =>
        {
            UpdateBuyButton();
            Offer? o = _offers.FirstOrDefault(x => x.P.Id == _offer);
            if (o != null) UpdateMake(o, _k.Book.Buy.GetValueOrDefault(o.P.Id));
        };
        _buyNow = Kit.Btn("Buy", BuySelected);
        shop.AddChild(Kit.Row(_offerFor, _buyRule, _buyKeep, _saveBuy, _up, _down, Kit.Spacer(), _buyQty, _buyNow));
        _buyMsg = Kit.Label("", null, 13, "Dim");
        shop.AddChild(_buyMsg);
        _buyMsg.Visible = false;   // takes no room until there's something to say
        // An item a skill makes can be made instead of bought: Course plans it (shows only with Course installed).
        _makeNote = Kit.Label("", null, 13, "Dim");
        _makeIt = Kit.Btn("Make them with Course", MakeSelected);
        _makeIt.TooltipText = "Opens Course's planner on this item, with what your stock rule is short of (or what you'd buy). Add the steps there.";
        _makeRow = Kit.Row(_makeNote, _makeIt);
        _makeRow.Visible = false;
        shop.AddChild(_makeRow);

        _order = new OptionButton { CustomMinimumSize = new Vector2(300, 0) };
        _order.AddItem("Cheapest first");
        _order.AddItem("In my order, saving up for each");
        _order.TooltipText = "Cheapest first: when money is short, the rules that take the smallest share of what you have go first.\n"
            + "In my order: rules go in the order shown by #. One you can't afford yet makes later rules that cost the same currency or item wait, so it gets saved up for. Use Earlier and Later to change the order.";
        _order.ItemSelected += i => _k.SetMyOrder(i == 1);
        _reserves = new HFlowContainer();
        _reserves.AddThemeConstantOverride("h_separation", 8);
        shop.AddChild(Kit.Row(Kit.Label("Buy order:", null, 13), _order));
        shop.AddChild(_reserves);

        _buyDue = Kit.Label("", null, 13, "Dim");
        _buyDue.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _buyDue.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _ruleAll = Kit.Ask("Add a buy rule to every upgrade shown", "Press again to add them", RuleAllUpgrades);
        _ruleAll.TooltipText = "Gives every upgrade in the table above that you don't own yet the rule 'Buy as soon as I can'. Filter the table first to pick which.";
        _autoBuy = Kit.Check("Buy by my shop rules automatically", false, on => _k.SetAutoBuy(on), "Checked every 10 seconds while you play. Never spends below your reserves or an item's keep amount.");
        _buyRules = Kit.Btn("Buy by my rules now", () => { if (KitGame.Current is Game g) Report(_k.Shop.BuyByRules(g, auto: false)); }, action: true);
        shop.AddChild(Kit.Row(_buyDue, _ruleAll, _autoBuy, _buyRules));

        // ---- history ----
        var sold = Panel(2);
        _soldTotal = Kit.Label("", null, 14);
        _soldShow = new OptionButton { CustomMinimumSize = new Vector2(220, 0) };
        foreach (string s in new[] { "Sales and purchases", "Only sales", "Only purchases" }) _soldShow.AddItem(s);
        _soldShow.ItemSelected += _ => FillSold();
        _soldTop = Kit.Row(Kit.Label("Show", null, 13, "Dim"), _soldShow, Kit.Spacer(),
            WithTip(Kit.Btn("Open all", () => Kit.FoldAll(_sold!, false)), "Open every day"),
            WithTip(Kit.Btn("Fold all", () => Kit.FoldAll(_sold!, true)), "Fold every day"));
        sold.AddChild(_soldTotal);
        sold.AddChild(_soldTop);
        _sold = new Tree { Columns = 5, ColumnTitlesVisible = true, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row, CustomMinimumSize = new Vector2(0, 420), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        Kit.FoldDays(_sold, _soldOpen);
        string[] scol = { "Time", "What", "Amount", "GP", "Paid with" };
        int[] sw = { 90, 300, 90, 110, 220 };
        for (int c = 0; c < scol.Length; c++)
        {
            _sold.SetColumnTitle(c, scol[c]);
            _sold.SetColumnTitleAlignment(c, HorizontalAlignment.Left);
            _sold.SetColumnCustomMinimumWidth(c, sw[c]);
            _sold.SetColumnExpand(c, c == 1);
        }
        sold.AddChild(_sold);

        // ---- cleanup ----
        var clean = Panel(3);
        _cleanSummary = Kit.Label("", null, 14);
        _cleanSummary.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _cleanSummary.CustomMinimumSize = new Vector2(900, 0);
        clean.AddChild(_cleanSummary);
        _clean = new Tree { Columns = 5, ColumnTitlesVisible = true, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row, CustomMinimumSize = new Vector2(0, 280), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        string[] ccol = { "Item", "Why", "In the bank", "Keep", "Sells for" };
        int[] cw = { 280, 260, 100, 70, 110 };
        for (int c = 0; c < ccol.Length; c++)
        {
            _clean.SetColumnTitle(c, ccol[c]);
            _clean.SetColumnTitleAlignment(c, HorizontalAlignment.Left);
            _clean.SetColumnCustomMinimumWidth(c, cw[c]);
            _clean.SetColumnExpand(c, c is 0 or 1);
        }
        _clean.ItemCollapsed += it => { if (it.GetMetadata(0).AsString().StartsWith("group:")) _cleanOpen[it.GetMetadata(0).AsString()] = !it.Collapsed; };
        _clean.ItemSelected += () =>
        {
            TreeItem? it = _clean.GetSelected();
            if (it == null || !it.GetMetadata(0).AsString().StartsWith("group:")) return;
            it.Collapsed = !it.Collapsed;
            Callable.From(() => _clean.DeselectAll()).CallDeferred();
        };
        _clean.ItemEdited += () =>
        {
            TreeItem? it = _clean.GetEdited();
            if (it == null || it.GetMetadata(0).VariantType == Variant.Type.Nil) return;
            string id = it.GetMetadata(0).AsString();
            if (it.IsChecked(0)) _cleanTicked.Add(id); else _cleanTicked.Remove(id);
            UpdateCleanButtons();
        };
        clean.AddChild(_clean);
        _cleanSell = Kit.Btn("Sell ticked", SellTicked, action: true);
        _cleanSell.TooltipText = "Sell each ticked item down to its Keep amount, now";
        _cleanRule = Kit.Btn("Give ticked a rule", RuleTicked);
        _cleanRule.TooltipText = "Give each ticked item a Hold rule (keep that many, sell the rest), so Sell by my rules or the automatic sale takes care of it from now on";
        clean.AddChild(Kit.Row(
            WithTip(Kit.Btn("Tick all", () => { bool all = _cleanRows.All(r => _cleanTicked.Contains(r.Bank.Item.Id)); _cleanTicked.Clear(); if (!all) foreach (CleanRow r in _cleanRows) _cleanTicked.Add(r.Bank.Item.Id); FillCleanup(); }), "Tick every item, or clear the ticks"),
            _cleanRule, _cleanRetry = Kit.Btn("Try again", () => { Cleanup.Retry(now: true); FillCleanup(); }), Kit.Spacer(), _cleanSell));
        _cleanRetry.Visible = false;
        _cleanMsg = Kit.Label("", null, 13, "Dim");
        _cleanMsg.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _cleanMsg.CustomMinimumSize = new Vector2(900, 0);
        clean.AddChild(_cleanMsg);
        _cleanMsg.Visible = false;   // shown once there's something to say

        _win.Opened += () => Show(_tab);
        // GP and levels change as you play: refresh the shop tab every few seconds while it is open.
        var timer = new Godot.Timer { WaitTime = 3, Autostart = true };
        timer.Timeout += () =>
        {
            if (_win.Visible && _tab == 1 && KitGame.Current is Game g) RefreshShop(g);
            // Bank tabs can be renamed in the game: pick the new names up while the Bank tab is open.
            if (_win.Visible && _tab == 0 && KitGame.Current is Game bg && !_k.TabNames(bg).SequenceEqual(_tabNames)) Refresh();
            if (_win.Visible && _tab == 3 && !Cleanup.Ready) FillCleanup();   // the item data is still downloading, or retrying
        };
        _win.Root.AddChild(timer);
        _k.Changed += () => { if (_win.Visible) Refresh(); };

        _win.SetTours(
            ("The basics (start here)", new[]
            {
                new TourStep("What Hold does", "Hold shows what your bank is worth, sells what you don't need by rules you set, and buys shop upgrades and supplies when you can afford them. Each tab has its own tour under [b]Tour[/b]."),
                new TourStep("Tabs", "[b]Bank[/b]: what you have and your keep-or-sell rules. [b]Cleanup[/b]: what's safe to sell. [b]Shop[/b]: buy rules. [b]History[/b]: everything Hold sold or bought.", () => _tabButtons[0].GetParent() as Control, () => Show(0)),
                new TourStep("Your bank", "Every item, most valuable first. Pick a row to give it a rule or sell it.", () => _table, () => Show(0)),
                new TourStep("Selling by rules", "[b]Sell by my rules now[/b] applies every rule once; tick the box to do it every 10 seconds while you play. Locked bank stacks are never sold.", () => _sellRules.GetParent() as Control, () => Show(0)),
            }),
            ("Bank", new[]
            {
                new TourStep("Bank tabs", "Your bank's tabs, named as in the game, with what each is worth. Click one to see only that tab; rename a tab in the game and it changes here too.", () => _tabs, () => Show(0)),
                new TourStep("Search and show", "Search by name, or show only items with a rule, without one, or worth nothing to sell.", () => _search.GetParent() as Control, () => Show(0)),
                new TourStep("Your bank", "Every item with what it sells for, its worth, its tab and its rule. The top row starts picked.", () => _table, () => Show(0)),
                new TourStep("Rules", "Give the picked item a rule: keep some and sell the rest, or junk (always sell it all). [b]Sell all[/b] sells it straight away.", () => _rule.GetParent() as Control, () => Show(0)),
                new TourStep("Selling", "What your rules would sell now. [b]Sell by my rules now[/b] does it once; the box does it every 10 seconds while you play.", () => _sellRules.GetParent() as Control, () => Show(0)),
                new TourStep("Bury all, Open all", "Bury every buryable item for its currency, or open every chest and pack. A line says what they'd use and give, and nothing happens until you confirm.", () => buryBtn.GetParent() as Control, () => Show(0)),
            }),
            ("Cleanup", new[]
            {
                new TourStep("What's safe to sell", "Spare copies of gear, gear you've outgrown, and items nothing uses, in groups that fold (click one). Hover a group's name for exactly what it means. Locked stacks are never listed.", () => _clean, () => Show(3)),
                new TourStep("Sell or make a rule", "Tick items, then sell them down to the Keep amount now, or give them a rule so selling by rules takes care of them from now on.", () => _cleanSell.GetParent() as Control, () => Show(3)),
            }),
            ("Shop", new[]
            {
                new TourStep("Find a purchase", "Search, show what you can buy now, upgrades, items or what has a rule, and pick a category.", () => _shopSearch.GetParent() as Control, () => Show(1)),
                new TourStep("The shop", "Every purchase you can see with its cost, whether you can buy it, and its rule. Hover a category for its section.", () => _shop, () => Show(1)),
                new TourStep("Rules and buying", "Give the picked purchase a rule (buy as soon as I can, buy once, or keep some stocked), or buy it now.", () => _buyRule.GetParent() as Control, () => Show(1)),
                new TourStep("Buy order and reserves", "Which rules buy first when money is short, and how much gold or other currency to always keep back.", () => _order.GetParent() as Control, () => Show(1)),
                new TourStep("Buying by rules", "What your rules would buy now. [b]Buy by my rules now[/b] does it once; the box does it every 10 seconds. [b]Add a buy rule to every upgrade shown[/b] asks twice.", () => _buyRules.GetParent() as Control, () => Show(1)),
            }),
            ("History", new[]
            {
                new TourStep("Totals", "What Hold sold and spent today, and since you started using it. Show only sales or only purchases.", () => _soldTop, () => Show(2)),
                new TourStep("By day", "Every sale and purchase, newest first. Each day folds (click it) and says what was sold and spent; today and yesterday start open.", () => _sold, () => Show(2)),
            }));
    }

    public void Toggle() => _win.Toggle();
    public void SetKeyLabel(string key) => _win.CloseText = key.Length > 0 ? $"Close ({key})" : "Close";

    VBoxContainer Panel(int index)
    {
        var card = new PanelContainer { ThemeTypeVariation = "Card", Visible = index == 0, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        var box = new VBoxContainer();
        card.AddChild(box);
        _panels[index] = card;
        _win.Body.AddChild(card);
        return box;
    }

    void Show(int which)
    {
        _tab = which;
        for (int i = 0; i < _panels.Length; i++)
        {
            _panels[i].Visible = i == which;
            _tabButtons[i].SetPressedNoSignal(i == which);
        }
        _win.SetPage("tab" + which);
        Refresh();
    }

    static string Num(double v)
    {
        double a = Math.Abs(v);
        return a >= 1e9 ? $"{v / 1e9:0.##}B" : a >= 1e6 ? $"{v / 1e6:0.##}M" : a >= 1e4 ? $"{v / 1e3:0.#}k" : $"{v:N0}";
    }

    string TabName(int tab) => tab >= 0 && tab < _tabNames.Count ? _tabNames[tab] : $"Tab {tab + 1}";

    string RuleText(string id) =>
        !_k.Book.Keep.TryGetValue(id, out long keep) ? "" : keep == 0 ? "junk: sell all" : $"keep {keep:N0}, sell the rest";

    void Refresh()
    {
        Game? game = KitGame.Current;
        if (game == null) { _summary.Text = "Load a character to see the bank."; return; }
        _auto.SetPressedNoSignal(_k.Book.Auto);
        _autoBuy.SetPressedNoSignal(_k.Book.AutoBuy);
        _order.Select(_k.Book.MyOrder ? 1 : 0);
        if (_tab == 1) { RefreshShop(game); return; }
        if (_tab == 2) { FillSold(); return; }
        if (_tab == 3) { FillCleanup(); return; }

        _rows = _k.Rows(game);
        var (used, max) = _k.Slots(game);
        _summary.Text = $"{used} of {max} slots used. The bank sells for {Num(_rows.Sum(r => r.Worth))} GP in all.";

        // One button per bank tab, named as in the game, with what it is worth; click to show just that tab.
        _tabNames = _k.TabNames(game);
        foreach (Node n in _tabs.GetChildren()) { _tabs.RemoveChild(n); n.QueueFree(); }
        var all = Kit.Btn("All tabs", () => { _tabFilter = -1; Refresh(); });
        all.ThemeTypeVariation = "Tab";
        all.ToggleMode = true;
        all.SetPressedNoSignal(_tabFilter < 0);
        _tabs.AddChild(all);
        foreach (var g in _rows.GroupBy(r => r.Tab).OrderBy(g => g.Key))
        {
            int tab = g.Key;
            var b = Kit.Btn($"{TabName(tab)}  {Num(g.Sum(r => r.Worth))}", () => { _tabFilter = tab; Refresh(); });
            b.Icon = Kit.Icon(g.OrderByDescending(r => r.Worth).First().Item.Icon, 18);
            b.ThemeTypeVariation = "Tab";
            b.ToggleMode = true;
            b.TooltipText = $"Tab {tab + 1}: {TabName(tab)}, {g.Count()} stacks worth {Num(g.Sum(r => r.Worth))} GP";
            b.SetPressedNoSignal(_tabFilter == tab);
            _tabs.AddChild(b);
        }

        var due = _k.Due(game);
        _due.Text = _k.Book.Keep.Count == 0
            ? "No rules yet. Pick an item below the table to give it one."
            : due.Count == 0 ? $"{_k.Book.Keep.Count} {(_k.Book.Keep.Count == 1 ? "rule" : "rules")}. Nothing to sell right now."
            : $"{_k.Book.Keep.Count} {(_k.Book.Keep.Count == 1 ? "rule" : "rules")}. Would sell {due.Count} {(due.Count == 1 ? "stack" : "stacks")} now for about {Num(due.Sum(d => d.Sell * d.Row.Price))} GP.";
        _sellRules.Disabled = due.Count == 0;
        Fill();
    }

    void Fill()
    {
        Game? game = KitGame.Current;
        _table.Clear();
        TreeItem root = _table.CreateItem();
        string q = _search.Text.Trim();
        IEnumerable<Row> rows = _rows.Where(r => _tabFilter < 0 || r.Tab == _tabFilter);
        if (q.Length > 0) rows = rows.Where(r => r.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
        rows = _show.Selected switch
        {
            1 => rows.Where(r => _k.Book.Keep.ContainsKey(r.Item.Id)),
            2 => rows.Where(r => !_k.Book.Keep.ContainsKey(r.Item.Id)),
            3 => rows.Where(r => r.Price == 0),
            _ => rows,
        };
        var shownRows = rows.OrderByDescending(r => r.Worth).ThenBy(r => r.Name).ToList();
        if (_selected == null || shownRows.All(r => r.Item.Id != _selected)) _selected = shownRows.FirstOrDefault()?.Item.Id;
        foreach (Row r in shownRows)
        {
            TreeItem t = _table.CreateItem(root);
            t.SetMetadata(0, r.Item.Id);
            t.SetText(0, r.Name);
            t.SetIcon(0, Kit.Icon(r.Item.Icon, 18));
            t.SetText(1, r.Qty.ToString("N0"));
            t.SetText(2, r.Price > 0 ? Num(r.Price) : "nothing");
            t.SetText(3, r.Worth > 0 ? Num(r.Worth) : "");
            t.SetText(4, TabName(r.Tab));
            t.SetTooltipText(4, $"Tab {r.Tab + 1}: {TabName(r.Tab)}");
            t.SetText(5, r.Locked ? "locked, never sold" : RuleText(r.Item.Id));
            t.SetCustomColor(4, Kit.Dim);
            if (r.Locked) t.SetCustomColor(5, Kit.Dim);
            else if (_k.Book.Keep.TryGetValue(r.Item.Id, out long keep)) t.SetCustomColor(5, keep == 0 ? Kit.Gold : Kit.Link);
            if (r.Item.Id == _selected) t.Select(0);
        }
        Select(_selected);
    }

    void Select(string? id)
    {
        _selected = id;
        Row? r = _rows.FirstOrDefault(x => x.Item.Id == id);
        bool on = r != null;
        _rule.Disabled = _apply.Disabled = !on;
        _sellNow.Disabled = !on || r!.Locked || r.Qty == 0;
        if (r == null) { _ruleFor.Text = "Pick an item to give it a rule or sell it."; _keep.Visible = false; return; }
        _ruleFor.Text = $"{r.Name} ({r.Qty:N0}, {Num(r.Worth)} GP)";
        if (!_k.Book.Keep.TryGetValue(r.Item.Id, out long keep)) { _rule.Select(0); _keep.Visible = false; }
        else if (keep == 0) { _rule.Select(2); _keep.Visible = false; }
        else { _rule.Select(1); _keep.Value = keep; _keep.Visible = true; }
        _sellNow.Text = r.Locked ? "Locked" : $"Sell all for {Num(r.Worth)} GP";
    }

    void SaveRule()
    {
        if (_selected == null) return;
        _k.SetRule(_selected, _rule.Selected switch { 1 => (long)_keep.Value, 2 => 0, _ => null });
    }

    void SellSelected()
    {
        if (_selected == null || KitGame.Current is not Game game) return;
        Row? r = _rows.FirstOrDefault(x => x.Item.Id == _selected);
        if (r == null || r.Locked || r.Qty <= 0) return;
        // Anchor (when installed) backs the save up first, so a sale can be undone.
        Messages.Publish("anchor.backup", $"before Hold sold all {r.Qty:N0} {r.Name}");
        _k.Sell(game, r.Item, r.Qty);
    }

    void FillSold()
    {
        _sold.Clear();
        TreeItem root = _sold.CreateItem();
        var today = _k.Book.Sold.Where(s => s.Time.Date == DateTime.Today).ToList();
        var spent = _k.Book.Bought.Where(b => b.Time.Date == DateTime.Today).ToList();
        _soldTotal.Text = $"Today: sold {Num(today.Sum(s => s.Gp))} GP, spent {Num(spent.Sum(b => b.Gp))} GP. "
            + $"Since you started using Hold: sold {Num(_k.Book.Sold.Sum(s => s.Gp))} GP, spent {Num(_k.Book.Bought.Sum(b => b.Gp))} GP.";
        int show = _soldShow.Selected;
        var none = Enumerable.Empty<(DateTime Time, string What, long Qty, long Gp, string Paid)>();
        var lines = (show == 2 ? none : _k.Book.Sold.Select(s => (s.Time, What: "Sold " + s.Name + (s.Auto ? " (by rule)" : ""), Qty: s.Qty, Gp: s.Gp, Paid: "")))
            .Concat(show == 1 ? none : _k.Book.Bought.Select(b => (b.Time, What: "Bought " + b.Name + (b.Auto ? " (by rule)" : ""), Qty: (long)b.Qty, Gp: -b.Gp, Paid: b.Cost)))
            .OrderByDescending(l => l.Time).ToList();
        foreach (var day in lines.GroupBy(l => l.Time.Date))
        {
            long gotGp = day.Where(l => l.Gp > 0).Sum(l => l.Gp), paidGp = -day.Where(l => l.Gp < 0).Sum(l => l.Gp);
            var parts = new List<string>();
            if (gotGp > 0) parts.Add($"sold {Num(gotGp)} GP");
            if (paidGp > 0) parts.Add($"spent {Num(paidGp)} GP");
            if (parts.Count == 0) parts.Add($"{day.Count()} line{(day.Count() == 1 ? "" : "s")}");
            TreeItem d = Kit.Day(_sold, root, day.Key, string.Join(", ", parts), _soldOpen, col: 1);
            foreach (var l in day)
            {
                TreeItem t = _sold.CreateItem(d);
                t.SetText(0, l.Time.ToString("HH:mm"));
                t.SetCustomColor(0, Kit.Dim);
                t.SetText(1, l.What);
                t.SetText(2, l.Qty.ToString("N0"));
                t.SetText(3, l.Gp > 0 ? "+" + Num(l.Gp) : l.Gp < 0 ? "-" + Num(-l.Gp) : "");
                t.SetCustomColor(3, l.Gp >= 0 ? Kit.Gold : Kit.Bad);
                t.SetText(4, l.Paid);
                t.SetCustomColor(4, Kit.Dim);
            }
        }
        if (lines.Count == 0)
        {
            TreeItem t = _sold.CreateItem(root);
            t.SetText(1, _k.Book.Sold.Count == 0 && _k.Book.Bought.Count == 0 ? "Nothing sold or bought through Hold yet." : "Nothing of that kind yet.");
            t.SetCustomColor(1, Kit.Dim);
        }
    }

    // ---- shop ----

    static string RuleText(BuyRule r, Offer? o) =>
        r.Item.Length == 0 ? "buy as soon as I can" : r.Once ? "buy once" : $"keep {r.Keep:N0}" + (o?.Gives != null ? $" {o.Gives.DisplayName}" : "");

    void RefreshShop(Game game)
    {
        _offers = _k.Shop.Offers(game);
        if (_offers.Count == 0) { _shopSummary.Text = "The shop is not loaded yet."; return; }
        int ready = _offers.Count(o => o.State == State.Ready);
        int rules = _k.Book.Buy.Count;
        _shopSummary.Text = $"{ready} purchase{(ready == 1 ? "" : "s")} you can buy now, {_offers.Count(o => o.State == State.Locked)} still locked. {rules} shop {(rules == 1 ? "rule" : "rules")}.";

        // Category list, keeping the current pick; rebuilt only when the categories change (an open list stays open).
        var cats = _offers.Select(o => o.Category).Distinct().ToList();
        if (!cats.SequenceEqual(_cats))
        {
            _cats = cats;
            string cat = _shopCat.ItemCount > 0 ? _shopCat.GetItemText(_shopCat.Selected) : "All categories";
            _shopCat.Clear();
            _shopCat.AddItem("All categories");
            foreach (string c in cats) _shopCat.AddItem(c);
            for (int i = 0; i < _shopCat.ItemCount; i++) if (_shopCat.GetItemText(i) == cat) _shopCat.Select(i);
        }

        // Reserves: one box per currency you hold; rebuilt only when that set changes, so typing is never cut off.
        if (_reserveFor != _k.Character) { _reserveFor = _k.Character; _reserveKey = ""; }
        var currencies = Shopper.Currencies(game);
        string key = string.Join("|", currencies.Select(c => c.Id));
        if (key != _reserveKey)
        {
            _reserveKey = key;
            foreach (Node n in _reserves.GetChildren()) { _reserves.RemoveChild(n); n.QueueFree(); }
            _reserves.AddChild(Kit.Label("Never spend below:", null, 13));
            foreach (Currency c in currencies)
            {
                string id = c.Id;
                var box = Kit.Spin(new SpinBox { MinValue = 0, MaxValue = 1e15, Value = _k.Shop.Reserve(id), CustomMinimumSize = new Vector2(150, 0) });
                box.Suffix = id == Shopper.Gold ? "GP" : c.DisplayNameShort.ToString();
                box.TooltipText = $"Shop rules never take your {c.DisplayName} below this. Item costs never go below the item's keep amount in Rules.";
                box.ValueChanged += v => _k.SetReserve(id, (long)v);
                _reserves.AddChild(box);
            }
        }

        var (due, waiting) = _k.Shop.Plan(game);
        string wait = waiting.Length > 0 ? $" Saving up for {waiting}." : "";
        _buyDue.Text = _k.Book.Buy.Count == 0
            ? "No shop rules yet. Pick a purchase to give it one."
            : due.Count == 0 ? "Nothing to buy by your rules right now." + wait
            : "Would buy now: " + string.Join(", ", due.Take(4).Select(d => d.Qty > 1 ? $"{d.Qty} x {d.P.DisplayName}" : d.P.DisplayName.ToString())) + (due.Count > 4 ? $" and {due.Count - 4} more" : "") + "." + wait;
        _buyRules.Disabled = due.Count == 0;
        FillShop();
    }

    IEnumerable<Offer> ShownOffers()
    {
        string q = _shopSearch.Text.Trim();
        IEnumerable<Offer> rows = _offers;
        if (_shopCat.Selected > 0) { string c = _shopCat.GetItemText(_shopCat.Selected); rows = rows.Where(o => o.Category == c); }
        if (q.Length > 0) rows = rows.Where(o => o.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || o.Section.Contains(q, StringComparison.OrdinalIgnoreCase)
            || (o.Gives?.DisplayName.ToString().Contains(q, StringComparison.OrdinalIgnoreCase) ?? false));
        return _shopShow.Selected switch
        {
            0 => rows.Where(o => o.State == State.Ready),
            2 => rows.Where(o => o.Times == 0),
            3 => rows.Where(o => o.Kind == Kind.Upgrade),
            4 => rows.Where(o => o.Kind == Kind.Item),
            5 => rows.Where(o => _k.Book.Buy.ContainsKey(o.P.Id)),
            6 => rows.Where(o => o.Times > 0),
            _ => rows,
        };
    }

    List<string> _shownIds = new();
    List<string> _cats = new();
    string _reserveKey = "", _reserveFor = "";

    void FillShop()
    {
        var shown = ShownOffers().ToList();
        var order = _k.RuleOrder();
        if (_shopShow.Selected == 5 && _k.Book.MyOrder) shown = shown.OrderBy(o => order.IndexOf(o.P.Id)).ToList();
        var ids = shown.Select(o => o.P.Id).ToList();
        UpdateShopButtons(shown);
        // Same rows as last time (after a purchase, or the timer): update them in place, keeping the scroll position.
        if (ids.Count > 0 && ids.SequenceEqual(_shownIds) && _shop.GetRoot() is TreeItem existing)
        {
            int n = 0;
            for (TreeItem? t = existing.GetFirstChild(); t != null && n < shown.Count; t = t.GetNext(), n++) SetShopRow(t, shown[n], order);
            SelectOffer(_offer);
            return;
        }
        _shownIds = ids;
        if (_offer == null || !ids.Contains(_offer)) _offer = shown.FirstOrDefault()?.P.Id;   // the top row starts picked
        _shop.Clear();
        TreeItem root = _shop.CreateItem();
        foreach (Offer o in shown)
        {
            TreeItem t = _shop.CreateItem(root);
            SetShopRow(t, o, order);
            if (o.P.Id == _offer) t.Select(0);
        }
        if (shown.Count == 0)
        {
            TreeItem t = _shop.CreateItem(root);
            t.SetText(0, _shopShow.Selected == 0 ? "Nothing you can buy right now." : "Nothing matches.");
            t.SetCustomColor(0, Kit.Dim);
        }
        // The pick is always a row in the table, so the buttons never act on a row you cannot see.
        SelectOffer(_offer);
    }

    void SetShopRow(TreeItem t, Offer o, List<string> order)
    {
        t.SetMetadata(0, o.P.Id);
        t.SetText(0, o.Name);
        t.SetTooltipText(0, o.Name);
        // Some purchases have no icon of their own; the item they give always does.
        t.SetIcon(0, Kit.Icon(o.Gives?.Icon ?? o.P.Icon, 18));
        t.SetText(1, o.Category);
        t.SetTooltipText(1, o.Section.Length > 0 ? $"{o.Category}: {o.Section}" : o.Category);
        t.SetCustomColor(1, Kit.Dim);
        t.SetText(2, o.State == State.Owned ? "" : o.Cost);
        t.SetText(3, o.Note);
        t.SetTooltipText(3, o.Note);
        t.SetCustomColor(3, o.State switch { State.Ready => Kit.Good, State.Short => Kit.Gold, _ => Kit.Dim });
        if (_k.Book.Buy.TryGetValue(o.P.Id, out BuyRule? r))
        {
            t.SetText(4, (_k.Book.MyOrder ? $"#{order.IndexOf(o.P.Id) + 1} " : "") + RuleText(r, o));
            t.SetTooltipText(4, t.GetText(4));
            t.SetCustomColor(4, Kit.Link);
        }
        else t.SetText(4, "");
    }

    void UpdateShopButtons(List<Offer> shown) =>
        _ruleAll.Disabled = !shown.Any(o => o.Kind == Kind.Upgrade && o.State != State.Owned && !_k.Book.Buy.ContainsKey(o.P.Id));

    void SelectOffer(string? id)
    {
        _offer = id;
        Offer? o = _offers.FirstOrDefault(x => x.P.Id == id);
        _buyRule.Clear();
        _buyRule.AddItem("No rule", 0);
        if (o == null)
        {
            _offerFor.Text = "Pick a purchase to give it a rule or buy it.";
            _buyRule.Disabled = _saveBuy.Disabled = _buyNow.Disabled = true;
            _up.Visible = _down.Visible = false;
            _buyKeep.Visible = false;
            _buyQty.Visible = false;
            _makeRow.Visible = false;
            return;
        }
        _offerFor.Text = o.Name + (o.Kind == Kind.Item && o.Gives != null && o.PerPack > 1 ? $" ({o.PerPack:N0} {o.Gives.DisplayName} each)" : "");

        // Only rules that fit: upgrades get "buy as soon as I can", items get "buy once" (not bought yet) or "keep N", others none.
        bool owned = o.State == State.Owned;
        _k.Book.Buy.TryGetValue(o.P.Id, out BuyRule? r);
        if (o.Kind == Kind.Upgrade && (!owned || r != null)) _buyRule.AddItem("Buy as soon as I can", 1);
        if (o.Kind == Kind.Item && o.Gives != null && (o.Times == 0 || r?.Once == true)) _buyRule.AddItem("Buy once as soon as I can", 2);
        if (o.Kind == Kind.Item && o.Gives != null) _buyRule.AddItem($"Keep {o.Gives.DisplayName} stocked", 3);
        _buyRule.Disabled = _buyRule.ItemCount == 1;
        _buyRule.TooltipText = owned ? "Already owned." : o.Kind == Kind.Other ? "This purchase gives no item, so it can only be bought by hand." : "";
        int sel = r == null ? 0 : r.Item.Length == 0 ? 1 : r.Once ? 2 : 3;
        int idx = _buyRule.GetItemIndex(sel);
        _buyRule.Select(idx < 0 ? 0 : idx);
        if (r != null && r.Item.Length > 0 && !r.Once) _buyKeep.Value = r.Keep;
        else if (o.Kind == Kind.Item) _buyKeep.Value = Math.Max(1, o.PerPack);
        _buyKeep.Suffix = o.Gives?.DisplayName.ToString() ?? "";
        _buyKeep.Visible = _buyRule.GetSelectedId() == 3;
        _saveBuy.Disabled = _buyRule.Disabled;
        var ord = _k.RuleOrder();
        int pos = ord.IndexOf(o.P.Id);
        _up.Visible = _down.Visible = _k.Book.MyOrder && pos >= 0;
        _up.Disabled = pos <= 0;
        _down.Disabled = pos < 0 || pos >= ord.Count - 1;

        _buyQty.Visible = o.Kind != Kind.Upgrade || o.P.DefaultBuyLimit > 1;
        if (!_buyQty.Visible) _buyQty.Value = 1;
        Say(_buyMsg, o.State == State.Locked ? o.Note : "");
        UpdateBuyButton();
        UpdateMake(o, r);
    }

    /// <summary>For an item a skill makes: which skill, and a button to plan making it in Course instead of buying.</summary>
    void UpdateMake(Offer o, BuyRule? r)
    {
        _makeRow.Visible = false;
        if (o.Kind != Kind.Item || o.Gives == null || !Messages.HasListener("course.plan") || KitGame.Current is not Game game) return;
        (string Skill, double PerHour)? maker = null;
        Messages.Publish("course.makes", (o.Gives.Id, (Action<string, double>)((skill, perHour) => maker = (skill, perHour))));
        if (maker is not { } m) return;
        long have = Keeper.Count(game, o.Gives);
        long amount = r != null && r.Item.Length > 0 && !r.Once && r.Keep > have ? r.Keep - have
            : Math.Max(1, (long)_buyQty.Value * Math.Max(1, o.PerPack));
        _makeAmount = (int)Math.Min(amount, 1_000_000);
        string rate = m.PerHour >= 100 ? $"{m.PerHour:N0}" : $"{m.PerHour:0.#}";
        _makeNote.Text = $"{m.Skill} makes {o.Gives.DisplayName} (about {rate} an hour at base speed).";
        _makeIt.Text = $"Make {_makeAmount:N0} with Course";
        _makeRow.Visible = true;
    }

    int _makeAmount;

    void MakeSelected()
    {
        Offer? o = _offers.FirstOrDefault(x => x.P.Id == _offer);
        if (o?.Gives == null || _makeAmount <= 0) return;
        string id = o.Gives.Id;
        Messages.Publish("course.plan", (id[(id.IndexOf(':') + 1)..], _makeAmount));
    }

    void UpdateBuyButton()
    {
        Offer? o = _offers.FirstOrDefault(x => x.P.Id == _offer);
        if (o == null || KitGame.Current is not Game game || Shopper.Shop(game) is not { } shop) { _buyNow.Disabled = true; return; }
        int qty = (int)_buyQty.Value;
        int can = o.State is State.Owned or State.Locked ? 0 : _k.Shop.Affordable(shop, o.P);
        _buyNow.Disabled = can < qty;
        _buyNow.Text = o.State == State.Owned ? "Owned" : o.State == State.Locked ? "Locked" : $"Buy for {Shopper.CostText(o.P, qty)}";
        _buyNow.TooltipText = can < qty && o.State is State.Ready or State.Short
            ? (can == 0 ? "Can't afford it without going under your reserves or keep amounts." : $"You can afford {can} without going under your reserves.")
            : "";
    }

    void SaveBuyRule()
    {
        Offer? o = _offers.FirstOrDefault(x => x.P.Id == _offer);
        if (o == null) return;
        _k.SetBuyRule(o.P.Id, _buyRule.GetSelectedId() switch
        {
            1 => new BuyRule(),
            2 when o.Gives != null => new BuyRule { Item = o.Gives.Id, Once = true },
            3 when o.Gives != null => new BuyRule { Item = o.Gives.Id, Keep = (long)_buyKeep.Value },
            _ => null,
        });
    }

    void RuleAllUpgrades()
    {
        int n = 0;
        foreach (Offer o in ShownOffers().Where(o => o.Kind == Kind.Upgrade && o.State != State.Owned && !_k.Book.Buy.ContainsKey(o.P.Id)).ToList())
        {
            _k.Book.Buy[o.P.Id] = new BuyRule();
            if (!_k.Book.BuyOrder.Contains(o.P.Id)) _k.Book.BuyOrder.Add(o.P.Id);
            n++;
        }
        _k.Commit();
        Say(_buyMsg, n == 0 ? "Every upgrade shown already has a rule or is owned." : $"Added 'buy as soon as I can' to {n} upgrade{(n == 1 ? "" : "s")}.");
    }

    void Move(int by)
    {
        if (_offer != null) _k.MoveRule(_offer, by);
    }

    void BuySelected()
    {
        Offer? o = _offers.FirstOrDefault(x => x.P.Id == _offer);
        if (o == null || KitGame.Current is not Game game) return;
        string? err = _k.Shop.Buy(game, o.P, (int)_buyQty.Value);
        Say(_buyMsg, err ?? $"Bought {o.Name}.");
    }

    Button _cleanSell = null!, _cleanRule = null!, _cleanRetry = null!;

    Label _bulkMsg = null!;
    Button _bulkYes = null!, _bulkNo = null!;
    List<BulkLine>? _bulkLines;
    bool _bulkBury;

    void AskBulk(bool bury)
    {
        if (KitGame.Current is not Game game) return;
        _bulkBury = bury;
        _bulkLines = bury ? Bulk.Buryable(game, _k) : Bulk.Openable(game, _k);
        if (_bulkLines.Count == 0)
        {
            _bulkYes.Visible = _bulkNo.Visible = false;
            Say(_bulkMsg, bury ? "Nothing to bury." : "Nothing to open.");
            return;
        }
        string names = string.Join(", ", _bulkLines.Take(5).Select(l => $"{l.Qty:N0} {l.Name}")) + (_bulkLines.Count > 5 ? $" and {_bulkLines.Count - 5} more" : "");
        string gain = bury ? " for " + string.Join(", ", _bulkLines.GroupBy(l => l.Currency).Select(g => $"{g.Sum(l => l.Gain):N0} {g.Key}")) : "";
        Say(_bulkMsg, (bury ? "Bury " : "Open ") + names + gain + "?");
        _bulkYes.Text = bury ? "Bury" : "Open";
        _bulkYes.Visible = _bulkNo.Visible = true;
    }

    void DoBulk()
    {
        _bulkYes.Visible = _bulkNo.Visible = false;
        if (KitGame.Current is not Game game || _bulkLines == null) return;
        Say(_bulkMsg, _bulkBury ? Bulk.BuryAll(game, _bulkLines) : Bulk.OpenAll(game, _bulkLines));
        _bulkLines = null;
        Refresh();
    }

    static void Say(Label l, string text) { l.Text = text; l.Visible = text.Length > 0; }

    static T WithTip<T>(T c, string tip) where T : Control { c.TooltipText = tip; return c; }

    void FillCleanup()
    {
        Game? game = KitGame.Current;
        _clean.Clear();
        TreeItem root = _clean.CreateItem();
        if (game == null) { _cleanSummary.Text = "Load a character to see the bank."; _cleanRows.Clear(); UpdateCleanButtons(); return; }
        if (!Cleanup.Ready)
        {
            Cleanup.Retry(now: false);
            _cleanSummary.Text = Cleanup.Loading ? $"Getting the item data ({Cleanup.State})..."
                : "Couldn't get the item data. Cleanup needs Astrolabe Tools running on this PC, or the internet (it downloads cleanup.json from the wiki). It tries again every minute; Try again does it now.";
            _cleanRetry.Visible = !Cleanup.Loading;
            _cleanRows.Clear();
            UpdateCleanButtons();
            return;
        }
        _cleanRetry.Visible = false;
        _cleanRows = Cleanup.Rows(game, _k.Rows(game));
        _cleanTicked.IntersectWith(_cleanRows.Select(r => r.Bank.Item.Id));
        _cleanSummary.Text = _cleanRows.Count == 0
            ? "Nothing to clean up: no spare or outgrown gear, and nothing unused."
            : $"{_cleanRows.Count} items you could sell for {Num(_cleanRows.Sum(r => r.Worth))} GP. Click a group to fold it, hover its name for what it means; locked stacks are never listed.";
        TreeItem head = root;
        foreach (CleanRow r in _cleanRows)
        {
            if (head == root || head.GetMetadata(0).AsString() != "group:" + r.Group)
            {
                var members = _cleanRows.Where(x => x.Group == r.Group).ToList();
                head = _clean.CreateItem(root);
                head.SetMetadata(0, "group:" + r.Group);
                head.SetText(0, (r.Group switch { "spare" => "Spare gear", "outgrown" => "Outgrown gear", _ => "Unused items" })
                    + $"  ({members.Count}, {Num(members.Sum(x => x.Worth))} GP)");
                head.SetCustomColor(0, Kit.Parchment);
                head.Collapsed = _cleanOpen.TryGetValue("group:" + r.Group, out bool open) && !open;
                head.SetTooltipText(0, r.Group switch
                {
                    "spare" => "More copies than you can wear at once (one, or two rings). Keeps what you can wear.",
                    "outgrown" => "Another piece you own, in the bank or worn, is as good or better on every stat. Gear with bonuses or in a set is never listed.",
                    _ => "No recipe, shop, upgrade, quest or task uses it, and it does nothing by itself.",
                });
                for (int c = 1; c < 5; c++) head.SetSelectable(c, false);
            }
            TreeItem t = _clean.CreateItem(head);
            t.SetCellMode(0, TreeItem.TreeCellMode.Check);
            t.SetEditable(0, true);
            t.SetChecked(0, _cleanTicked.Contains(r.Bank.Item.Id));
            t.SetText(0, r.Bank.Name);
            t.SetMetadata(0, r.Bank.Item.Id);
            t.SetIcon(0, Kit.Icon(r.Bank.Item.Icon, 18));
            string rule = RuleText(r.Bank.Item.Id);
            t.SetText(1, r.Why + (rule.Length > 0 ? $" (rule: {rule})" : ""));
            t.SetCustomColor(1, Kit.Dim);
            t.SetText(2, r.Bank.Qty.ToString("N0"));
            t.SetText(3, r.Keep.ToString("N0"));
            t.SetText(4, Num(r.Worth));
            t.SetCustomColor(4, Kit.Gold);
        }
        UpdateCleanButtons();
    }

    void UpdateCleanButtons()
    {
        var picked = _cleanRows.Where(r => _cleanTicked.Contains(r.Bank.Item.Id)).ToList();
        _cleanSell.Disabled = _cleanRule.Disabled = picked.Count == 0;
        _cleanSell.Text = picked.Count == 0 ? "Sell ticked" : $"Sell {picked.Count} for {Num(picked.Sum(r => r.Worth))} GP";
    }

    void SellTicked()
    {
        if (KitGame.Current is not Game game) return;
        int n = 0;
        long gp = 0;
        var picked = _cleanRows.Where(r => _cleanTicked.Contains(r.Bank.Item.Id)).ToList();
        if (picked.Count > 0) Messages.Publish("anchor.backup", $"before Hold sold {picked.Count} Cleanup item{(picked.Count == 1 ? "" : "s")}");
        foreach (CleanRow r in picked)
        {
            long got = _k.Sell(game, r.Bank.Item, r.Sell);
            if (got >= 0) { n++; gp += got; }
        }
        _cleanTicked.Clear();
        _cleanMsg.Visible = true;
        _cleanMsg.Text = n == 0 ? "Nothing was sold." : $"Sold {n} item{(n == 1 ? "" : "s")} for {Num(gp)} GP. They're in History.";
        FillCleanup();
    }

    void RuleTicked()
    {
        var picked = _cleanRows.Where(r => _cleanTicked.Contains(r.Bank.Item.Id)).ToList();
        foreach (CleanRow r in picked) _k.SetRule(r.Bank.Item.Id, r.Keep);
        _cleanMsg.Visible = true;
        _cleanMsg.Text = $"{picked.Count} rule{(picked.Count == 1 ? "" : "s")} saved. Sell by my rules (Bank tab) sells them; tick its box to have it done every 10 seconds.";
        FillCleanup();
    }

    void Report((int Bought, string Text) r) =>
        Say(_buyMsg, r.Bought == 0 ? "Nothing was bought." : "Bought " + r.Text + ".");
}
