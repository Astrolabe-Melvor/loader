Run with the .NET 10 SDK from the repository root:

```sh
dotnet run --project Tests/Course.Belts
```

This dependency-free console harness compiles the actual `Mods/Course/Belts.cs` against minimal game stubs. It checks configured totals, partial/empty stock, already equipped and depleted stacks, repeated Apply calls, unconfigured whole-stack behavior, equipment, failed transactions, replaced-item preservation, and integer bounds. `OutOf`/`Apply` exercise the entry points used by automatic refill; the queue planner itself is not simulated.

The stubs model the inspected native `ToolbeltEquippingComponent`: `EquipItem` adds a quantity to an existing stack; swapping removes the requested quantity and returns the previous item in one inventory transaction. The failure switch models a rejected transaction (such as a full bank). These tests do not run the actual inventory transactions, Godot, or potion consumption events. A full Course build also needs compatible game and loader DLLs; see the root build instructions.
