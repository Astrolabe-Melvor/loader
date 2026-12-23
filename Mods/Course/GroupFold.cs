using System.Collections.Generic;
using System.Linq;

namespace Astrolabe.Course;

/// <summary>
/// Which step groups are open (groups start folded) and what clicking a group's heading does:
/// left-click folds an open group or moves a folded group up; right-click opens a folded group or moves an open group down.
/// </summary>
sealed class GroupFold
{
    readonly HashSet<string> _open = new();

    /// <summary>Groups start folded; a group is folded until opened.</summary>
    public bool IsFolded(string group) => group.Length > 0 && !_open.Contains(group);

    /// <summary>Whether the group's steps are currently shown.</summary>
    public bool IsOpen(string group) => group.Length > 0 && _open.Contains(group);

    public void Open(string group) { if (group.Length > 0) _open.Add(group); }

    public void Fold(string group) => _open.Remove(group);

    public void Clear() => _open.Clear();

    /// <summary>Switches a group between folded and open; returns true when it is now open.</summary>
    public bool Toggle(string group)
    {
        if (group.Length == 0) return false;
        if (!_open.Remove(group)) { _open.Add(group); return true; }
        return false;
    }

    /// <summary>Drops ids that are no longer in the queue so reloading a saved queue starts folded again.</summary>
    public void Prune(IEnumerable<Step> steps)
    {
        if (_open.Count == 0) return;
        var live = new HashSet<string>();
        foreach (Step s in steps)
            if (s.Group.Length > 0) live.Add(s.Group);
        _open.IntersectWith(live);
    }

    /// <summary>
    /// Left-click on a group's heading: folds it when open, or moves the whole group up one place when already folded.
    /// Returns the moved rows when the group moved (empty when folded or already at the top).
    /// </summary>
    public List<int> LeftClick(Queue queue, string group)
    {
        var rows = queue.GroupRows(group);
        if (rows.Count == 0) return rows;
        if (_open.Remove(group)) return new List<int>();
        return MoveGroup(queue, rows, -1);
    }

    /// <summary>
    /// Right-click on a group's heading: opens it when folded, or moves the whole group down one place when already open.
    /// Returns the moved rows when the group moved (empty when opened or already at the bottom).
    /// </summary>
    public List<int> RightClick(Queue queue, string group)
    {
        var rows = queue.GroupRows(group);
        if (rows.Count == 0) return rows;
        if (_open.Add(group)) return new List<int>();
        return MoveGroup(queue, rows, 1);
    }

    static List<int> MoveGroup(Queue queue, List<int> rows, int by)
    {
        var moved = queue.MoveMany(rows, by);
        return moved.SequenceEqual(rows) ? new List<int>() : moved;
    }
}
