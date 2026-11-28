using System;
using System.Collections.Generic;
using Astrolabe.Spyglass;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
Check(SourceSummary.Format(null).Contains("No acquisition sources recorded"), "Missing entries must describe missing data");
var sources = new List<Ref>();
var entry = new Entry("test", sources, new(), new());
Check(SourceSummary.Format(entry).Contains("No acquisition sources recorded"), "Empty sources must describe missing data");
sources.Add(new Ref("Enemy", "rat", "Rat", "", Chance: 2));
sources.Add(new Ref("ShopPurchase", "shop", "Village shop", ""));
string summary = SourceSummary.Format(entry);
Check(summary.Contains("Rat — Monster drop") && summary.Contains("Village shop — Shop"), "Concrete sources must include names and methods");
Check(!summary.Contains("%") && !summary.Contains("always"), "Index weights must not be presented as drop probabilities");
for (int i = 0; i < 5; i++) sources.Add(new Ref("Quest", "q" + i, "Quest " + i, ""));
summary = SourceSummary.Format(entry);
Check(summary.Contains("+1 more sources") && !summary.Contains("Quest 4 —"), "Tooltip must bound long lists");
Check(summary.Split('\n').Length == 7, "Six sources and a continuation hint expected");
Console.WriteLine("Spyglass source summary checks passed.");
