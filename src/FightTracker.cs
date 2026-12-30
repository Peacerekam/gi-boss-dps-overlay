using System;
using System.Collections.Generic;
using System.Linq;

namespace GiBossDps;

/// <summary>Ended: a boss outside Stygian Onslaught went away, but it is not known to be dead.</summary>
enum FightState { Idle, Fighting, Cleared, TimedOut, Failed, Aborted, Ended }

/// <summary>Title of the screen shown after a fight.</summary>
enum ResultTitle { None, Complete, Failed }

/// <summary>
/// Turns noisy per-frame readings into one fight. Time comes from the in-game countdown rather than wall time,
/// so results line up with the clear time the game reports. All damage is derived from HP lost, which means the
/// total stays correct even if the overlay is started mid-fight or the bar is hidden for a while.
/// Fights outside Stygian Onslaught ("other") have no results screen, and often no countdown. They last from the first
/// damage until the bar goes away.
/// </summary>
sealed class FightTracker
{
    /// <summary>Known countdown lengths: Dire runs use 2 minutes, Hard uses 10.</summary>
    const int ShortLimit = 120;
    public const int LongLimit = 600;
    const double WindowSeconds = 10;

    public FightState State { get; private set; }
    public double Fraction { get; private set; } = 1;
    public double Elapsed { get; private set; }
    public int TimeLimit { get; private set; } = ShortLimit;
    public int LastTimer { get; private set; } = ShortLimit;
    /// <summary>The bright HUD vanished mid-fight; the results screen will tell whether that was a kill or a loss.</summary>
    public bool AwaitingResult { get; private set; }
    /// <summary>Killed, but the official time has not been read off the results screen yet.</summary>
    public bool AwaitingTime { get; private set; }
    /// <summary>Finished fires once per fight, when nothing about its result will change any more.</summary>
    public event Action? Started, Finished;
    /// <summary>A fight that started without a countdown turns out to have one.</summary>
    public event Action? CountdownFound;

    /// <summary>Not a Stygian Onslaught fight.</summary>
    public bool Other { get; private set; }
    /// <summary>There is a countdown. Without one, time is wall time.</summary>
    public bool Timed { get; private set; }

    double _raw, _offset, _fullAt;            // elapsed since the countdown or the bar started, and where the fight starts in that
    double _startFrac = 1, _healed;           // needed for other fights that are joined late or have several phases
    double _lastBar, _lastBarRaw, _zeroRaw;

    readonly Queue<double> _recent = new();
    readonly List<(double T, double Frac)> _history = new();
    readonly List<(double T, int Slot)> _swaps = new();   // who came onto the field when
    int _slotRead; double _slotSince;
    double _lo, _hi;            // interval that must contain the video/wall time at which the countdown reaches 0
    bool _hasClock;
    double _lastUpdate = double.NaN, _lastHud = double.NegativeInfinity, _riseSince = double.NaN;
    int _clockMismatch, _zeroFrames, _dimFrames, _prevTimer = -1;
    double _mismatchDeadline, _mismatchSince;
    bool _sawZero, _menu;
    int _left;                  // frames with a full-screen menu since the bar went away
    double _settleUntil;

    public IReadOnlyList<(double T, double Frac)> History => _history;
    /// <summary>The history together with the party slot on the field, 0 while it is not known.</summary>
    public IEnumerable<(double T, double Frac, int Slot)> Points()
    {
        int i = -1;
        foreach (var (t, frac) in _history)
        {
            while (i + 1 < _swaps.Count && _swaps[i + 1].T <= t) i++;
            yield return (t, frac, i < 0 ? 0 : _swaps[i].Slot);
        }
    }

    /// <summary>To be called during a fight with every reading of the party list.</summary>
    /// <param name="slot">The character on the field, 1 to 4, or 0 if it could not be read.</param>
    public void OnField(int slot)
    {
        if (slot == 0) return;
        if (slot != _slotRead) { _slotRead = slot; _slotSince = Elapsed; return; }   // counts once it is read twice
        if (_swaps.Count == 0 || _swaps[^1].Slot != slot) _swaps.Add((_slotSince, slot));
    }

    /// <summary>Can exceed 1 if the boss healed.</summary>
    public double DealtFraction => Other ? _startFrac + _healed - Fraction : 1 - Fraction;

    /// <summary>Fraction of max HP per second since the fight started.</summary>
    public double AverageRate => Elapsed > 0.5 ? DealtFraction / Elapsed : 0;

    /// <summary>Fight time from which all damage is known: 0, unless the overlay was attached mid-fight.</summary>
    public static double SeenFrom(IReadOnlyList<(double T, double Frac)> h) => h.Count == 0 || h[0].Frac > 0.999 ? 0 : h[0].T;

    /// <summary>Fraction of max HP per second over the last few seconds.</summary>
    public double WindowRate
    {
        get
        {
            if (_history.Count < 2) return 0;
            double from = Math.Max(SeenFrom(_history), Elapsed - WindowSeconds);
            double then = _history[0].Frac;
            for (int i = _history.Count - 1; i >= 0; i--) if (_history[i].T <= from) { then = _history[i].Frac; break; }
            return Math.Max(0, then - Fraction) / Math.Max(1, Elapsed - from);
        }
    }

    /// <param name="dimmed">The bar is still in place but darkened: the Continue / Retry / Abandon menu is open.</param>
    /// <param name="untimedBoss">A boss with a readable name and level is there, and no countdown.</param>
    public void Update(double t, BarReading bar, int? timer, bool dimmed, ResultTitle title, int? officialTime, bool untimedBoss)
    {
        double dt = double.IsNaN(_lastUpdate) ? 0 : t - _lastUpdate;
        _lastUpdate = t;
        // The bar of a dead boss does not come back this late. It is something yellow in the background, such as a torch.
        if (Other && State == FightState.Fighting && bar is { Visible: true, Fraction: 0 } && t - _lastBar > 4) bar = BarReading.Hidden;
        if (AwaitingTime && (officialTime != null || t > _settleUntil || bar.Visible)) Settle(officialTime);
        // The HUD is back after the menu and a loading screen: this is the next attempt.
        if (_menu && State == FightState.Fighting && t - _lastHud > 1 && (bar.Visible || timer != null)) Finish(FightState.Aborted);
        if (timer is int r) UpdateClock(t, r);
        if (bar.Visible || timer != null) { _lastHud = t; _menu = false; }

        if (State != FightState.Fighting)
        {
            // Needs more than a bar, so stray red pixels never start a fight.
            if (bar.Visible && timer != null && _hasClock) Begin(t, timed: true);
            else if (bar.Visible && untimedBoss) Begin(t, timed: false);
            else return;
        }
        else if (!Timed && _hasClock)
        {
            // There is a countdown after all, it just could not be read at first. Carry on with it.
            double shift = Math.Clamp(TimeLimit - (Deadline - t), 0, TimeLimit) - _raw;
            _raw += shift; _offset += shift; _fullAt += shift; _lastBarRaw += shift; _zeroRaw += shift;
            Timed = true;
            CountdownFound?.Invoke();
        }

        // Alt-tabbing leaves a hole in what we saw; that says nothing about the HUD having disappeared.
        if (dt > 1) _lastHud = Math.Max(_lastHud, t);

        _dimFrames = dimmed ? _dimFrames + 1 : 0;
        if (_dimFrames >= 3)
        {
            // The game is paused while the menu is open, so push the end of the countdown back by the same amount.
            _menu = true; _lastHud = t; _lo += dt; _hi += dt;
        }
        else if (Timed && _hasClock && t - _lastHud < 0.05) _raw = Math.Clamp(TimeLimit - (Deadline - t), 0, TimeLimit);
        // A longer gap than a burst cutscene is a menu, which pauses the game.
        else if (!Timed && bar.Visible && t - _lastBar < 4) _raw += t - _lastBar;
        if (Other && OtherEnded(t, bar)) return;
        if (bar.Visible) { _lastBar = t; _lastBarRaw = _raw; _left = 0; }
        Elapsed = Math.Max(0, _raw - _offset);

        if (bar.Visible) UpdateHp(t, bar.Fraction);
        if (Other) return;

        double gone = t - _lastHud;
        AwaitingResult = gone > 0.4;
        if (title == ResultTitle.Complete)
        {
            Finish(FightState.Cleared, wait: true);
            _settleUntil = t + 5;
        }
        else if (title == ResultTitle.Failed) Finish(LastTimer <= 1 ? FightState.TimedOut : FightState.Failed);
        else if (_menu && gone > 4) Finish(FightState.Aborted);                         // Retry / Abandon was pressed
        else if (gone > 8) Finish(_sawZero ? FightState.Cleared : FightState.Aborted);  // never saw a result screen
    }

    /// <summary>
    /// The bar went away just as the map or another menu was opened, so the boss was not killed. Only right then:
    /// opening the map a while after a kill says nothing.
    /// </summary>
    public bool WantsMenu => Other && State == FightState.Fighting && _lastUpdate - _lastBar is > 0 and < 1.5;
    public void MenuSeen() => _left++;

    /// <summary>Seconds since the boss HP bar or the countdown was last seen.</summary>
    public double HudGone => _lastUpdate - _lastHud;
    /// <summary>The Continue / Retry / Abandon menu is open, so the HUD is dimmed.</summary>
    public bool Paused => _menu;
    /// <summary>The map or another full-screen menu was opened.</summary>
    public bool InMenu => Other && _left > 0;

    double Deadline => (_lo + _hi) / 2;

    /// <summary>To be called during a fight, once the boss turns out not to be a Stygian one.</summary>
    public void SetOther()
    {
        if (Other) return;
        Other = true; _offset = _fullAt; AwaitingResult = false;
        Elapsed = Math.Max(0, _raw - _offset);
        var kept = _history.Where(h => h.T >= _offset).Select(h => (h.T - _offset, h.Frac)).ToList();
        _history.Clear(); _history.AddRange(kept);
        for (int i = 0; i < _swaps.Count; i++) _swaps[i] = (_swaps[i].T - _offset, _swaps[i].Slot);
    }

    bool OtherEnded(double t, BarReading bar)
    {
        double gone = t - _lastBar;
        if (bar.Visible)
        {
            // A full bar after a nearly empty one: the next boss, or the next phase as a fight of its own.
            if (!(_sawZero && bar.Fraction > 0.5 || gone > 0.5 && Fraction < 0.5 && bar.Fraction > 0.97)) return false;
            Finish(FightState.Cleared);
            return true;
        }
        if (gone < (_sawZero ? 1 : 6)) return false;
        // In the Abyss the countdown goes on after a kill. Anywhere else the boss may also just have been left alone.
        Finish(_sawZero || Fraction < 0.15 && _left < 2 || Timed && t - _lastHud < 1 ? FightState.Cleared : FightState.Ended);
        return true;
    }

    void UpdateClock(double t, int r)
    {
        // Showing r means the true remaining time is in (r-1, r].
        double lo = t + r - 1, hi = t + r;
        if (_hasClock && Math.Max(lo, _lo) <= Math.Min(hi, _hi) + 0.12)
        {
            _lo = Math.Min(Math.Max(lo, _lo), hi); _hi = Math.Max(Math.Min(hi, _hi), _lo);
            _clockMismatch = 0;
            // The next digit can flash up while the HUD is already breaking apart after a kill, and the game does
            // not count that second. So a digit only counts once it has been read twice.
            if (r == _prevTimer) LastTimer = r;
            _prevTimer = r;
            return;
        }
        // Disagrees with the running clock: an OCR misread, or a restart. A misread digit can repeat for up to a
        // second, but only a real countdown keeps ticking, so a running clock is replaced only after 1.3 s of agreement.
        if (_clockMismatch == 0 || Math.Abs(_mismatchDeadline - hi) >= 1.2) { _clockMismatch = 0; _mismatchDeadline = hi; _mismatchSince = t; }
        _clockMismatch++;
        if (_clockMismatch < 3 || _hasClock && t - _mismatchSince < 1.3) return;

        if (_hasClock && r > LastTimer + 3 && State == FightState.Fighting)   // counting from the top again
        {
            if (Other && DealtFraction <= 0) State = FightState.Idle; else Finish(FightState.Aborted);
        }
        _lo = lo; _hi = hi; _hasClock = true; _clockMismatch = 0;
        if (State != FightState.Fighting || !Timed || r > TimeLimit) TimeLimit = r > ShortLimit ? LongLimit : ShortLimit;
        LastTimer = _prevTimer = r;
    }

    /// <summary>Starts over as a Stygian fight.</summary>
    public void RestartAsStygian() => Begin(_lastUpdate, timed: true);

    void Begin(double t, bool timed)
    {
        State = FightState.Fighting;
        Timed = timed; Other = !timed;
        _raw = timed ? Math.Clamp(TimeLimit - (Deadline - t), 0, TimeLimit) : 0;
        _offset = Other ? _raw : 0; _fullAt = _lastBarRaw = _zeroRaw = _raw; _lastBar = t; _startFrac = 1; _healed = 0;
        Fraction = 1; _left = 0; _sawZero = _menu = false; _zeroFrames = _dimFrames = 0; _riseSince = double.NaN;
        _recent.Clear(); _history.Clear(); _swaps.Clear(); _slotRead = 0;
        Started?.Invoke();
    }

    void UpdateHp(double t, double raw)
    {
        // Yellow effects over the bar look like the trail of a dead boss, and there is no results screen to tell.
        if (Other && raw == 0 && Fraction >= 0.25) return;
        _zeroFrames = raw == 0 ? _zeroFrames + 1 : 0;
        if (_zeroFrames >= 2 && Fraction < 0.25)
        {
            if (!_sawZero) _zeroRaw = _raw;
            _sawZero = true; Fraction = 0;
        }
        bool first = _history.Count == 0 && _recent.Count == 2 && Fraction == 1;

        _recent.Enqueue(raw);
        if (_recent.Count > 3) _recent.Dequeue();
        if (_recent.Count == 3 && !_sawZero)
        {
            double med = _recent.OrderBy(v => v).ElementAt(1);
            if (med < Fraction) { Fraction = med; _riseSince = double.NaN; }
            else if (med > Fraction + 0.006 && _clockMismatch == 0)   // a full bar with a new clock is the next attempt
            {
                // HP going up is either a glitch that made us read too low, or real healing. Require it to last.
                if (double.IsNaN(_riseSince)) _riseSince = t;
                else if (t - _riseSince > 0.5) { if (Other) Healed(med); Fraction = med; _riseSince = double.NaN; }
            }
            else _riseSince = double.NaN;
        }
        if (first && Fraction < 0.97) { _startFrac = Fraction; _fullAt = _raw; }   // joined late
        if (Fraction > 0.999)
        {
            _fullAt = _raw;
            // No damage yet, or misread while the bar was fading in. Later on, a full bar means the boss has healed.
            if (Other && (DealtFraction <= 0 || Elapsed < 3)) { _offset = _raw; Elapsed = 0; _history.Clear(); _swaps.Clear(); _slotRead = 0; _startFrac = 1; _healed = 0; }
        }
        if (_recent.Count == 3 && (_history.Count == 0 || Elapsed - _history[^1].T >= 0.1)) _history.Add((Elapsed, Fraction));
    }

    /// <summary>Damage numbers can cover the bar for a second or two, so a rise back to where it just was is no healing.</summary>
    void Healed(double now)
    {
        int i = _history.FindIndex(h => h.T > Elapsed - 4);
        double before = i < 0 ? Fraction : _history.Skip(i).Max(h => h.Frac);
        _healed += Math.Max(0, now - Math.Max(before, Fraction));
        for (; i >= 0 && i < _history.Count; i++) _history[i] = (_history[i].T, Math.Max(_history[i].Frac, Math.Min(now, before)));
    }

    void Finish(FightState result, bool wait = false)
    {
        State = result;
        AwaitingResult = false;
        // The countdown's whole seconds are the game's own definition of clear time.
        Elapsed = Other ? Math.Max(0, (_sawZero ? _zeroRaw : _lastBarRaw) - _offset) : TimeLimit - LastTimer;
        if (result == FightState.Cleared) Fraction = 0;
        EndHistory();
        _hasClock = false; _prevTimer = -1;
        AwaitingTime = wait;
        if (!wait) Finished?.Invoke();
    }

    /// <summary>The final time is in whole seconds, so it can lie before the last readings. Time must not run backwards.</summary>
    void EndHistory()
    {
        _history.RemoveAll(h => h.T >= Elapsed);
        _history.Add((Elapsed, Fraction));
    }

    /// <summary>The results screen shows a faster time from an earlier fight, so it will not say how long this one took.</summary>
    public void KeepOwnTime() { if (AwaitingTime) Settle(null); }

    /// <summary>End of input: report a result that is still waiting for its official time or for the menu to be left.</summary>
    public void Flush()
    {
        if (AwaitingTime) Settle(null);
        else if (_menu && State == FightState.Fighting) Finish(FightState.Aborted);
        else if (Other && State == FightState.Fighting) Finish(Fraction < 0.15 && _left < 2 ? FightState.Cleared : FightState.Ended);
    }

    /// <summary>
    /// The last countdown digit often changes at the very moment of the kill, so our own time can be 1 s off.
    /// The results screen lists the time the game recorded.
    /// </summary>
    void Settle(int? officialTime)
    {
        AwaitingTime = false;
        if (officialTime is int s) { Elapsed = s; _history.RemoveAt(_history.Count - 1); EndHistory(); }
        Finished?.Invoke();
    }
}
