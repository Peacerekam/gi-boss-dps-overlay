using System;
using System.Collections.Generic;
using System.Linq;

namespace StygianDps;

/// <summary>Frame in, fight state out. Used unchanged by both the live overlay and video replay.</summary>
sealed class Pipeline
{
    public readonly FightTracker Tracker = new();
    BossDb? _db;
    public BossDb? Db
    {
        get => _db;
        // Also re-reads the current boss, so a changed max HP counts at once.
        set { _db = value; _votes.Clear(); if (Boss is { } b) Boss = value?.Find(b.Name, b.Level); }
    }
    public Boss? Boss { get; private set; }
    public string RawName = "";
    public int? RawLevel;
    string? _name;   // known even when the level is unreadable, e.g. because something covers it
    public BarReading Bar;
    public int? Timer;

    readonly HudOcr _ocr = new();
    readonly List<Boss> _votes = new();
    double _nextTimer, _nextName, _nextResult;

    public Pipeline() => Tracker.Started += () => { _votes.Clear(); Boss = null; _name = null; };

    /// <param name="results">Fetches the results-screen region; only called after a fight has ended.</param>
    public void Process(Frame f, double t, Func<Frame?> results)
    {
        Bar = BarReader.Read(f);
        Timer = null;
        bool active = Tracker.State == FightState.Fighting || Bar.Visible;
        if (active && t >= _nextTimer) { Timer = _ocr.ReadTimer(f); _nextTimer = Timer == null ? t : t + 0.095; }  // retry at once if unreadable
        bool fighting = Tracker.State == FightState.Fighting;
        bool dimmed = fighting && !Bar.Visible && Timer == null && BarReader.IsDimmed(f, Tracker.Fraction);
        (ResultTitle Title, int? Seconds) result = default;
        if ((Tracker.AwaitingResult || Tracker.AwaitingTime) && t >= _nextResult && results() is Frame rf)
        {
            result = _ocr.ReadResults(rf, Boss?.Name ?? _name, Tracker.TimeLimit - Tracker.LastTimer);
            _nextResult = t + 0.25;
        }
        Tracker.Update(t, Bar, Timer, dimmed, result.Title, result.Seconds);

        if (Tracker.State == FightState.Fighting && Bar.Visible && _votes.Count < 5 && t >= _nextName && Db != null)
        {
            _nextName = t + 0.4;
            RawName = _ocr.ReadName(f);
            int? level = RawLevel = _ocr.ReadLevel(f);
            _name = Db.MatchName(RawName) ?? _name;
            if (_name is string n && level is int l && Db.Find(n, l) is Boss b)
            {
                _votes.Add(b);
                Boss = _votes.GroupBy(v => v).OrderByDescending(g => g.Count()).First().Key;
            }
        }
    }
}
