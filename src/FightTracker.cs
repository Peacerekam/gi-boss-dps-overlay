using System;
using System.Collections.Generic;
using System.Linq;

namespace StygianDps;

enum FightState { Idle, Fighting, Cleared, TimedOut, Failed, Aborted }

/// <summary>Title of the screen shown after a fight.</summary>
enum ResultTitle { None, Complete, Failed }

/// <summary>
/// Turns noisy per-frame readings into one fight. Time comes from the in-game countdown rather than wall time,
/// so results line up with the clear time the game reports. All damage is derived from HP lost, which means the
/// total stays correct even if the overlay is started mid-fight or the bar is hidden for a while.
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

    readonly Queue<double> _recent = new();
    readonly List<(double T, double Frac)> _history = new();
    double _lo, _hi;            // interval that must contain the video/wall time at which the countdown reaches 0
    bool _hasClock;
    double _lastUpdate = double.NaN, _lastHud = double.NegativeInfinity, _riseSince = double.NaN;
    int _clockMismatch, _zeroFrames, _dimFrames, _prevTimer = -1;
    double _mismatchDeadline, _mismatchSince;
    bool _sawZero, _menu;
    double _settleUntil;

    public IReadOnlyList<(double T, double Frac)> History => _history;
    public double DealtFraction => 1 - Fraction;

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
    public void Update(double t, BarReading bar, int? timer, bool dimmed, ResultTitle title, int? officialTime)
    {
        double dt = double.IsNaN(_lastUpdate) ? 0 : t - _lastUpdate;
        _lastUpdate = t;
        if (AwaitingTime && (officialTime != null || t > _settleUntil || bar.Visible)) Settle(officialTime);
        // The HUD is back after the menu and a loading screen: this is the next attempt.
        if (_menu && State == FightState.Fighting && t - _lastHud > 1 && (bar.Visible || timer != null)) Finish(FightState.Aborted);
        if (timer is int r) UpdateClock(t, r);
        if (bar.Visible || timer != null) { _lastHud = t; _menu = false; }

        if (State != FightState.Fighting)
        {
            // Needs both a bar and a countdown, so other bosses' bars or stray red pixels never start a fight.
            if (!(bar.Visible && timer != null && _hasClock)) return;
            Begin();
        }

        // Alt-tabbing leaves a hole in what we saw; that says nothing about the HUD having disappeared.
        if (dt > 1) _lastHud = Math.Max(_lastHud, t);

        _dimFrames = dimmed ? _dimFrames + 1 : 0;
        if (_dimFrames >= 3)
        {
            // The game is paused while the menu is open, so push the end of the countdown back by the same amount.
            _menu = true; _lastHud = t; _lo += dt; _hi += dt;
        }
        else if (_hasClock && t - _lastHud < 0.05) Elapsed = Math.Clamp(TimeLimit - (Deadline - t), 0, TimeLimit);

        if (bar.Visible) UpdateHp(t, bar.Fraction);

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

    double Deadline => (_lo + _hi) / 2;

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

        if (_hasClock && r > LastTimer + 3 && State == FightState.Fighting) Finish(FightState.Aborted);   // counting from the top again
        _lo = lo; _hi = hi; _hasClock = true; _clockMismatch = 0;
        TimeLimit = r > ShortLimit ? LongLimit : ShortLimit;
        LastTimer = _prevTimer = r;
    }

    void Begin()
    {
        State = FightState.Fighting;
        Fraction = 1; _sawZero = _menu = false; _zeroFrames = _dimFrames = 0; _riseSince = double.NaN;
        _recent.Clear(); _history.Clear();
        Started?.Invoke();
    }

    void UpdateHp(double t, double raw)
    {
        _zeroFrames = raw == 0 ? _zeroFrames + 1 : 0;
        if (_zeroFrames >= 2 && Fraction < 0.25) { _sawZero = true; Fraction = 0; }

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
                else if (t - _riseSince > 0.5) { Fraction = med; _riseSince = double.NaN; }
            }
            else _riseSince = double.NaN;
        }
        if (_recent.Count == 3 && (_history.Count == 0 || Elapsed - _history[^1].T >= 0.1)) _history.Add((Elapsed, Fraction));
    }

    void Finish(FightState result, bool wait = false)
    {
        State = result;
        AwaitingResult = false;
        Elapsed = TimeLimit - LastTimer;   // the game's own definition of clear time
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

    /// <summary>End of input: report a result that is still waiting for its official time or for the menu to be left.</summary>
    public void Flush()
    {
        if (AwaitingTime) Settle(null);
        else if (_menu && State == FightState.Fighting) Finish(FightState.Aborted);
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
