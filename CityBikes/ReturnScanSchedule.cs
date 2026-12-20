using System.Collections.Generic;

namespace Bikeshareprototype;

// A token is enqueued once at registration and once after each visit. Rekeying
// a returned bike creates a new token. Stale tokens expire at the registry lookup.
internal sealed class ReturnScanSchedule
{
    private const int StableInterval = 8;
    private const int WaitingDockInterval = 256;
    private readonly List<string>[] _slots = new List<string>[WaitingDockInterval];
    private List<string> _due = new List<string>();
    private int _current;

    // Confirmed absences in a save have no live arrival to miss. Recheck their
    // identities through the same return path, in bounded FIFO batches.
    internal const int RestoreBudget = 16;
    private readonly Queue<string> _restoredLosses = new Queue<string>();
    private readonly HashSet<string> _restoring = new HashSet<string>();
    internal int RestoringCount => _restoredLosses.Count;
    internal bool Restoring(string token) => _restoring.Contains(token);
    internal void ScheduleRestoredLoss(string token)
    {
        if (_restoring.Add(token)) _restoredLosses.Enqueue(token);
    }

    public ReturnScanSchedule()
    {
        for (int i = 0; i < _slots.Length; i++)
            _slots[i] = new List<string>();
    }

    public void Schedule(string token, int serviceState, bool waitingForDock = false)
    {
        bool stable = serviceState == 1 || serviceState == 4 || serviceState == 5;
        int interval = waitingForDock ? WaitingDockInterval : stable ? StableInterval : 1;
        // Assign each lease a phase in its interval. Even a large set restored
        // from a save can retry without concentrating its work on one tick.
        int mask = interval - 1;
        int phase = token.GetHashCode() & mask;
        int delay = (phase - _current - 1 & mask) + 1;
        _slots[(_current + delay) % _slots.Length].Add(token);
    }

    public List<string> Advance()
    {
        _current = (_current + 1) % _slots.Length;
        _due.Clear();
        var batch = _slots[_current];
        _slots[_current] = _due;
        _due = batch;
        for (int i = 0; i < RestoreBudget && _restoredLosses.Count > 0; i++)
        {
            var token = _restoredLosses.Dequeue();
            _restoring.Remove(token);
            batch.Add(token);
        }
        return batch;
    }

    public void Clear()
    {
        _due.Clear();
        foreach (var slot in _slots) slot.Clear();
        _restoredLosses.Clear();
        _restoring.Clear();
        _current = 0;
    }
}
