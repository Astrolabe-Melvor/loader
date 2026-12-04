#!/usr/bin/env python3
"""Run Course's actual editing methods without a game installation or Godot runtime.
Usage: python3 tests/course-groups.py [path/to/dotnet]
The small host replaces only persistence/notifications and the unrelated step settings.
"""
import pathlib
import subprocess
import sys
import tempfile

source = (pathlib.Path(__file__).resolve().parents[1] / 'Mods/Course/Queue.cs').read_text()
methods = source[source.index('    public void Add(Step s)'):source.index('    public void SetOption(')]
host = '''using System;
using System.Collections.Generic;
using System.Linq;
sealed class Step {
 public string Group = "", GroupName = "", Name = "";
 public bool Done, PassedOver;
 public string GoalText() => "goal";
 public Step Copy() => new() { Group = Group, GroupName = GroupName, Name = Name };
}
sealed class State { public List<Step> Steps = new(); public bool Running; }
sealed class Queue {
 public State State = new();
 public static string Label(Step s) => s.Name;
 void Change(string what, Action action) => action();
'''
tests = '''}
static class Program {
 static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
 static void Order(Queue q, string names) => Check(string.Concat(q.State.Steps.Select(s => s.Name)) == names, "order: " + names);
 static void Main() {
 var q = new Queue();
 foreach (char c in "ABCDE") q.Add(new Step { Name = c.ToString() });
 q.GroupTogether(new[] { 1, 2 });
 string g = q.State.Steps[1].Group;
 q.RenameGroup(g, " Supplies ");
 Check(q.State.Steps.Where(s => s.Group == g).All(s => s.GroupName == "Supplies"), "rename");
 q.DragSteps(new[] { 4 }, 3, g, false);
 Order(q, "ABCED");
 Check(q.GroupRows(g).SequenceEqual(new[] {1,2,3}), "join group");
 q.DragSteps(new[] { 2 }, 1, g, false);
 Order(q, "ACBED");
 q.DragSteps(new[] { 2 }, 4, "", false);
 Order(q, "ACEDB");
 Check(q.State.Steps[4].Group == "", "leave group");
 q.DragSteps(q.GroupRows(g), 3, "", true);
 Order(q, "ADBCE");
 Check(q.GroupRows(g).SequenceEqual(new[] {3,4}), "heading preserves members");
 q.TakeOut(3);
 Check(q.GroupRows(g).Count == 1, "singleton retains name");
 q.DragSteps(new[] { 0 }, 4, g, false);
 Order(q, "DBCEA");
 Check(q.GroupRows(g).Count == 2, "join singleton");
 var saved = q.State.Steps.Select(s => s.Copy()).ToList();
 q.AddRange(saved);
 Check(q.State.Steps[9].Group != g, "append remaps group IDs");
 Check(q.State.Steps[9].GroupName == "Supplies", "append retains group name");
 var one = new Queue(); one.Add(new Step { Name = "X" }); one.GroupTogether(new[] {0});
 Check(one.State.Steps[0].Group.Length > 0, "create singleton");
 one.Ungroup(new[] {0}); Check(one.State.Steps[0].Group == "", "ungroup");
 var block = new Queue();
 foreach (char c in "ABCDE") block.Add(new Step { Name = c.ToString() });
 block.GroupTogether(new[] {1,2}); string bg = block.State.Steps[1].Group;
 block.DragSteps(new[] {0}, 2, "", true);
 Order(block, "BC ADE".Replace(" ", ""));
 Check(block.GroupRows(bg).SequenceEqual(new[] {0,1}), "heading cannot split target group");
 var duplicate = block.Duplicate(block.GroupRows(bg));
 Check(block.State.Steps[duplicate[0]].Group != bg, "duplicate remaps groups");
 Check(block.State.Steps[duplicate[0]].Group == block.State.Steps[duplicate[1]].Group, "duplicate preserves membership");
 Console.WriteLine("Course group editing regression checks passed.");
 }
}
'''
with tempfile.TemporaryDirectory(prefix='course-group-tests-') as directory:
    path = pathlib.Path(directory)
    (path / 'Tests.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>')
    (path / 'Program.cs').write_text(host + methods + tests)
    subprocess.run([sys.argv[1] if len(sys.argv) > 1 else 'dotnet', 'run', '--project', str(path / 'Tests.csproj')], check=True)
