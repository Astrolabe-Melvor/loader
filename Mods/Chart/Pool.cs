using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;

namespace Astrolabe.Chart;

/// <summary>One fight to run: a setup against a target, for a time, on given dice.</summary>
sealed class Job
{
    public Setup Setup { get; init; } = new();
    public Target Target { get; init; } = null!;
    public FightOptions Options { get; init; } = new();
    public ulong Seed { get; init; }
    /// <summary>Whatever the asker wants back with the result (a side of a comparison, a search step).</summary>
    public object? Tag { get; init; }
    /// <summary>Set: no fight; the game's numbers for each of these setups against the target (result's Stats).</summary>
    public IReadOnlyList<Setup>? Probe { get; init; }
    /// <summary>Called on the worker thread when the fight is done; null puts the result in <see cref="Pool.Finished"/>.</summary>
    public Action<Job, FightResult>? Done { get; init; }
}

/// <summary>
/// Runs fights on background threads, a few side by side, each on a hidden copy of the character. A session keeps
/// its workers and their copies from <see cref="Begin"/> to <see cref="End"/>, so a search that fights in many rounds
/// loads its copies once. One session at a time.
/// </summary>
sealed class Pool
{
    readonly Action<string> _log;
    CancellationTokenSource? _cancel;
    BlockingCollection<Job>? _queue;
    int _done, _total, _alive, _checker;
    volatile int _reuseCheckedFor;

    public readonly ConcurrentQueue<(Job Job, FightResult Result)> Finished = new();
    public volatile bool Running;
    public volatile string Problem = "";
    public int Done => Volatile.Read(ref _done);
    public int Total => Volatile.Read(ref _total);
    public bool Cancelled => _cancel?.IsCancellationRequested == true;
    public CancellationToken Token => _cancel?.Token ?? CancellationToken.None;

    /// <summary>
    /// Null until checked for a snapshot; then whether a copy put back after a fight fights exactly like a fresh one.
    /// When it does, a worker keeps one copy for every fight (fast); when not, it loads a fresh copy for each.
    /// </summary>
    public bool? ReuseWorks { get; private set; }
    public string ReuseNote { get; private set; } = "";
    public double LastLoadSeconds { get; private set; }
    public double SecondsPerGameHour { get; private set; }

    public DateTime Started { get; private set; } = DateTime.UtcNow;

    /// <summary>Seconds left at the pace so far, or NaN before there is a pace.</summary>
    public double SecondsLeft
    {
        get
        {
            int done = Done, total = Total;
            if (done <= 0 || total <= done) return double.NaN;
            double spent = (DateTime.UtcNow - Started).TotalSeconds;
            return spent / done * (total - done);
        }
    }

    public Pool(Action<string> log) => _log = log;

    /// <summary>Fights side by side: half the processor is left to the game being played, at most 4.</summary>
    public static int DefaultWorkers => Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    /// <summary>Starts a session on <paramref name="snap"/>. False when one is going.</summary>
    public bool Begin(Snapshot snap, int workers)
    {
        if (Running) return false;
        while (Finished.TryDequeue(out _)) { }
        Volatile.Write(ref _done, 0);
        Volatile.Write(ref _total, 0);
        Problem = "";
        Running = true;
        Started = DateTime.UtcNow;
        var cancel = _cancel = new CancellationTokenSource();
        var queue = _queue = new BlockingCollection<Job>(new ConcurrentQueue<Job>());
        var checkedOnce = new ManualResetEventSlim(_reuseCheckedFor == snap.Id);
        workers = Math.Clamp(workers, 1, 8);
        _alive = workers;
        _checker = checkedOnce.IsSet ? 1 : 0;
        for (int w = 0; w < workers; w++)
        {
            int index = w;
            var thread = new Thread(() =>
            {
                try { Work(snap, queue, cancel.Token, index, checkedOnce); }
                catch (Exception e) { Problem = e.Message; _log("A worker stopped: " + e); }
                finally
                {
                    checkedOnce.Set();
                    if (Interlocked.Decrement(ref _alive) == 0) Running = false;
                }
            })
            { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = $"Chart sim {index + 1}" };
            thread.Start();
        }
        return true;
    }

    /// <summary>Adds fights to the session. Any thread.</summary>
    public void Submit(IEnumerable<Job> jobs)
    {
        BlockingCollection<Job>? queue = _queue;
        if (queue == null) return;
        foreach (Job j in jobs)
        {
            try { queue.Add(j); }
            catch (InvalidOperationException) { return; }   // the session ended
            Interlocked.Increment(ref _total);
        }
    }

    /// <summary>No more fights: the workers finish what is queued and stop, letting their copies go.</summary>
    public void End()
    {
        try { _queue?.CompleteAdding(); } catch (ObjectDisposedException) { }
    }

    public void Cancel()
    {
        _cancel?.Cancel();
        End();
    }

    /// <summary>
    /// Runs <paramref name="jobs"/> in the session and waits for all of them (a search's round). Call from a
    /// background thread, never the game's. Returns the results in the jobs' order; null when cancelled.
    /// </summary>
    public List<FightResult>? RunAndWait(IReadOnlyList<Job> jobs)
    {
        if (jobs.Count == 0) return new List<FightResult>();
        var results = new FightResult[jobs.Count];
        // Not disposed: a fight that finishes after a cancel still signals it.
        var left = new CountdownEvent(jobs.Count);
        var wrapped = jobs.Select((j, i) => new Job
        {
            Setup = j.Setup, Target = j.Target, Options = j.Options, Seed = j.Seed, Tag = j.Tag, Probe = j.Probe,
            Done = (_, r) => { results[i] = r; try { left.Signal(); } catch (InvalidOperationException) { } },
        }).ToList();
        Submit(wrapped);
        try
        {
            // A worker that stopped (all of them gone) would leave the count waiting: look now and then.
            while (!left.Wait(500, Token))
                if (!Running) return null;
        }
        catch (OperationCanceledException) { return null; }
        return results.ToList();
    }

    void Work(Snapshot snap, BlockingCollection<Job> queue, CancellationToken cancel, int index, ManualResetEventSlim checkedOnce)
    {
        SimCopy? copy = null;
        try
        {
            foreach (Job job in queue.GetConsumingEnumerable(cancel))
            {
                if (!checkedOnce.IsSet)
                {
                    // Whichever worker gets the first fight of a snapshot checks whether reusing a copy is exact; the
                    // others wait for it. (Not a fixed worker: with one fight queued, a fixed checker could wait forever
                    // for a fight another worker took.)
                    if (Interlocked.CompareExchange(ref _checker, 1, 0) == 0)
                    {
                        copy = LoadCopy(snap);
                        ReuseWorks = CheckReuse(copy, job, cancel);
                        _reuseCheckedFor = snap.Id;
                        checkedOnce.Set();
                    }
                    else checkedOnce.Wait(cancel);
                }
                if (copy == null || ReuseWorks != true)
                {
                    copy?.Dispose();
                    copy = LoadCopy(snap);
                }
                FightResult r;
                if (job.Probe != null)
                {
                    r = new FightResult { Target = job.Target, SetupKey = job.Setup.Key, SetupName = job.Setup.Name };
                    r.Stats.AddRange(copy.Probe(job.Probe, job.Target, cancel));
                }
                else r = copy.Fight(job.Setup, job.Target, job.Options, job.Seed, cancel);
                Record(job, r);
                if (copy.Drifted)
                {
                    LogOnce("drift:" + copy.DriftedBy, $"A fight changed what a copy can't put back ({copy.DriftedBy}); the next fight loads a fresh copy. Shown once per kind.");
                    copy.Dispose();
                    copy = null;
                }
                if (cancel.IsCancellationRequested) break;
            }
        }
        catch (OperationCanceledException) { }
        finally { copy?.Dispose(); }
    }

    SimCopy LoadCopy(Snapshot snap)
    {
        SimCopy c = SimCopy.Load(snap);
        LastLoadSeconds = c.LoadSeconds;
        if (c.MusicNote.Length > 0) LogOnce("music", $"A copy could not be cut off from the game's music ({c.MusicNote}). Fights are still right; the music may change while Chart runs.");
        return c;
    }

    void Record(Job job, FightResult r)
    {
        if (r.Hours > 0 && !r.Failed) SecondsPerGameHour = r.RealSeconds / r.Hours;
        try
        {
            if (job.Done != null) job.Done(job, r);
            else Finished.Enqueue((job, r));
        }
        finally { Interlocked.Increment(ref _done); }
    }

    /// <summary>
    /// Fights <paramref name="first"/> three times, for a quarter of an hour each, on the same dice. The first fight
    /// starts from the copy as loaded (mid-fight timers and all, if you were fighting); the second and third each start
    /// from the copy put back after a fight. When those two match, putting a copy back is exact for this character and
    /// every fight after can reuse it. When they differ, something a fight changes is not put back (an effect that
    /// stays, say): then each fight gets a fresh copy, slower but just as exact.
    /// </summary>
    bool CheckReuse(SimCopy copy, Job first, CancellationToken cancel)
    {
        var probe = new FightOptions { Hours = 0.25 };
        FightResult a = copy.Fight(first.Setup, first.Target, probe, 12345, cancel);
        if (copy.Drifted) { ReuseNote = $"not checked: the first fight changed {copy.DriftedBy}"; return false; }
        FightResult b = copy.Fight(first.Setup, first.Target, probe, 12345, cancel);
        FightResult c = copy.Fight(first.Setup, first.Target, probe, 12345, cancel);
        if (copy.Drifted) { ReuseNote = $"not checked: a fight changed {copy.DriftedBy}"; return false; }
        if (a.Failed || b.Failed || c.Failed) { ReuseNote = "not checked: " + new[] { a, b, c }.First(x => x.Failed).Note; return false; }
        string sa = Fingerprint(a), sb = Fingerprint(b), sc = Fingerprint(c);
        bool same = sb == sc;
        ReuseNote = same ? $"reused copies are exact ({b.Total.Kills:0} kills, {b.Total.Xp:0} XP each time)" : $"reused copies differ ({sb} then {sc}): a fresh copy per fight";
        _log($"Reuse check on {first.Target.Name}: {ReuseNote}. From the copy as loaded: {(sa == sb ? "the same" : sa)}. Loading a copy took {LastLoadSeconds:0.00} s; a quarter hour of fighting {b.RealSeconds:0.00} s.");
        return same;
    }

    static string Fingerprint(FightResult r)
    {
        var sb = new StringBuilder();
        Slice t = r.Total;
        sb.Append($"k{t.Kills:0} d{t.Deaths:0} x{t.Xp:0.###} g{t.Gp:0} l{t.LootValue:0} e{t.Eaten:0} h{t.DamageTaken:0}");
        foreach (var (id, q) in r.ItemsGained.OrderBy(x => x.Key, StringComparer.Ordinal)) sb.Append($" {id}:{q:0}");
        return sb.ToString();
    }

    readonly HashSet<string> _loggedOnce = new();
    void LogOnce(string key, string text)
    {
        lock (_loggedOnce) if (!_loggedOnce.Add(key)) return;
        _log(text);
    }

    /// <summary>Dice for a fight: the same target (and salt) always gets the same seed, so runs repeat exactly.</summary>
    public static ulong SeedFor(string key, string salt = "")
    {
        ulong h = 14695981039346656037UL;
        foreach (char ch in key + "|" + salt) { h ^= ch; h *= 1099511628211UL; }
        return h == 0 ? 1 : h;
    }
}
