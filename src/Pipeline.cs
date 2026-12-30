using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace GiBossDps;

/// <summary>What the game shows right now, for looks that behave like a part of its HUD.</summary>
/// <param name="Summary">The boss HUD is gone, and there will be no results screen.</param>
enum GameView { None, Fight, Paused, Results, Summary }

/// <summary>Frame in, fight state out. Used unchanged by both the live overlay and video replay.</summary>
sealed class Pipeline
{
    public readonly FightTracker Tracker = new();
    BossDb? _db;
    public BossDb? Db
    {
        get => _db;
        // Also re-reads the current boss, so a changed max HP counts at once.
        set
        {
            _db = value; _votes.Clear();
            foreach (var o in Others.Values) MakeOther(o.Name, o.Level, _timedKeys.Contains(o.Key));
            if (Boss is { } b) Boss = b.Other ? Others.GetValueOrDefault(b.Key) : value?.Find(b.Name, b.Level);
        }
    }
    public Boss? Boss { get; private set; }
    /// <summary>Bosses outside Stygian Onslaught met since the start, by key.</summary>
    public readonly ConcurrentDictionary<string, Boss> Others = new();
    public Func<IReadOnlyDictionary<string, double>> Overrides = () => new Dictionary<string, double>();
    /// <summary>Date of a recording.</summary>
    public DateTime? Recorded;
    public string RawName = "";
    public int? RawLevel;
    string? _name;   // known even when the level is unreadable, e.g. because something covers it
    public BarReading Bar;
    public int? Timer;
    /// <summary>Last reading of the party slot on the field, 0 if not known.</summary>
    public int Slot;

    public GameView View { get; private set; }
    /// <summary>Keep looking at the results screen after a fight, to know when it closes.</summary>
    public Func<bool> WatchResults = () => false;
    double _nextWatch; int _resultsMissed;
    int _record, _recordSeen;
    /// <summary>How long to show a summary after a fight without a results screen, in seconds.</summary>
    public Func<double> SummarySeconds = () => 10;
    double _summaryAt = double.NaN, _nextHud; bool _menu;
    double _partySince, _partySeen = double.NegativeInfinity;

    readonly HudOcr _ocr = new();
    public GameLanguage Language => _ocr.Language;
    /// <summary>Changes the language that names and results are read in.</summary>
    /// <returns>False if Windows cannot read it.</returns>
    public bool Use(GameLanguage language) => _ocr.Use(language);
    readonly List<Boss> _votes = new();
    double _nextTimer, _nextName, _nextResult, _nextParty;

    // Bosses without a countdown
    double _barSince = double.NaN, _barLast; int _untimedReads;

    // Max HP from hits
    readonly HitReader _hits = new();
    readonly Dictionary<string, HpEstimator> _estimators = new();
    readonly HashSet<string> _timedKeys = new();
    readonly Dictionary<string, double> _measured = new();   // which of the possible values it was, by boss
    readonly string? _measuredFile;
    readonly List<double> _lastBars = new();
    /// <summary>Which kind of bar the current boss has; null if not known yet.</summary>
    bool? _wide;
    double _barSeen = double.NegativeInfinity;
    double _stable = double.NaN;
    Task<(string Key, (double Hp, bool Exact)? Result)>? _reading;
    /// <summary>Wait for each hit to be read, for replays that run faster than real time.</summary>
    readonly bool _wait;

    /// <param name="measuredFile">Where to remember max HP values found from hits, or null.</param>
    public Pipeline(string? measuredFile, bool wait = false)
    {
        _measuredFile = measuredFile; _wait = wait;
        try { if (File.Exists(measuredFile)) _measured = JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(measuredFile))!; }
        catch (Exception e) when (e is IOException or JsonException) { }
        Tracker.Started += () => { _votes.Clear(); Boss = null; _name = null; _stable = double.NaN; _lastBars.Clear(); };
        Tracker.CountdownFound += () =>
        {
            if (Boss is { } b && (_db == null || _db.MatchName(b.Name, GameLanguage.English) is not string n || _db.Find(n, b.Level) == null)) Boss = MakeOther(b.Name, b.Level, timed: true);
            else Tracker.RestartAsStygian();
        };
    }

    /// <param name="results">Fetches the results-screen region; only called after a fight has ended.</param>
    /// <param name="field">Fetches the region with the damage numbers; only called while the max HP is not certain.</param>
    /// <param name="corner">Fetches the region with a menu's close button; only called when the bar has just gone away.</param>
    /// <param name="party">Fetches the key numbers of the party; only called during a fight.</param>
    public void Process(Frame f, double t, Func<Frame?> results, Func<Frame?> field, Func<Frame?> corner, Func<Frame?> party)
    {
        bool fighting = Tracker.State == FightState.Fighting;
        // One boss keeps one kind of bar. The next one may have the other.
        if (!fighting || t - _barSeen > 1) _wide = null;
        Bar = BarReader.Read(f, _wide);
        if (Bar.Visible) { _barSeen = t; if (fighting) _wide = Bar.Wide; }
        Timer = null;
        if ((fighting || Bar.Visible) && t >= _nextTimer)
        {
            Timer = _ocr.ReadTimer(f);
            _nextTimer = Timer != null ? t + 0.095 : fighting && !Tracker.Timed ? t + 0.3 : t;   // retry at once if unreadable
        }
        bool dimmed = fighting && !Tracker.Other && !Bar.Visible && Timer == null && BarReader.IsDimmed(f, Tracker.Fraction);
        (ResultTitle Title, int? Seconds, int? Record) result = default;
        if ((Tracker.AwaitingResult || Tracker.AwaitingTime) && t >= _nextResult && results() is Frame rf)
        {
            result = _ocr.ReadResults(rf, Boss?.Name ?? _name, Tracker.TimeLimit - Tracker.LastTimer);
            _nextResult = t + 0.25;
            // Rows fade in and digits can be misread, so it has to be the same time three times in a row.
            _recordSeen = result.Record is not int best ? 0 : best == _record ? _recordSeen + 1 : 1;
            _record = result.Record ?? 0;
            if (_recordSeen >= 3) Tracker.KeepOwnTime();
        }
        Tracker.Update(t, Bar, Timer, dimmed, result.Title, result.Seconds, !fighting && UntimedBoss(f, t));

        View = Look(t, results, corner, party);
        if (Tracker.State != FightState.Fighting) return;
        if (t >= _nextParty || t < _nextParty - 1)
        {
            _nextParty = t + 0.095;
            Tracker.OnField(Slot = ReadParty(t, party));
        }
        if (Tracker.WantsMenu && corner() is Frame c && BarReader.IsMenu(c)) Tracker.MenuSeen();
        if (Bar.Visible && _votes.Count < 5 && t >= _nextName && Boss is not { Other: true }) Identify(f, t);
        if (Boss is { Unconfirmed: true } b) Measure(b, t, field);
    }

    GameView Look(double t, Func<Frame?> results, Func<Frame?> corner, Func<Frame?> party)
    {
        if (Tracker.State == FightState.Fighting)
        {
            _resultsMissed = 0;
            // Damage numbers can cover the bar for a moment. The countdown is still there then, but not every boss has one.
            if (Tracker.InMenu) return GameView.None;
            if (Tracker.HudGone > (Tracker.Timed ? 0.35 : 1.2)) return Tracker.Other ? Summary(t, corner, party) : GameView.None;
            _summaryAt = double.NaN;
            return Tracker.Paused ? GameView.Paused : GameView.Fight;
        }
        if (Tracker.State == FightState.Idle) return GameView.None;
        if (Tracker.Other) return Summary(t, corner, party);

        // Until the official time is known the numbers can still change.
        if (Tracker.State is not (FightState.Cleared or FightState.TimedOut or FightState.Failed) || Tracker.AwaitingTime || _resultsMissed >= 2 || !WatchResults()) return GameView.None;
        if (t < _nextWatch) return View;
        _nextWatch = t + 0.3;
        // One frame can be misread, so it takes two to say that the screen was closed.
        if (results() is Frame f && _ocr.ReadResults(f, null, 0).Title != ResultTitle.None) { _resultsMissed = 0; return GameView.Results; }
        _nextWatch = t + 0.1;
        return ++_resultsMissed >= 2 ? GameView.None : View;
    }

    int ReadParty(double t, Func<Frame?> party)
    {
        int slot = party() is Frame p ? PartyReader.Read(p) : 0;
        if (slot == 0) return 0;
        if (t - _partySeen > 0.5) _partySince = t;
        _partySeen = t;
        return slot;
    }

    /// <summary>After a kill the bar is gone at once, but it can take some seconds to be sure that it was one.</summary>
    GameView Summary(double t, Func<Frame?> corner, Func<Frame?> party)
    {
        if (double.IsNaN(_summaryAt)) { _nextHud = t; _menu = false; }
        else if (t - _summaryAt >= SummarySeconds()) return GameView.None;
        if (Tracker.DealtFraction <= 0 || SummarySeconds() <= 0) return GameView.None;

        // The boss may still be alive: burst cutscenes hide the bar as well, but also the party list.
        bool dead = Tracker.State == FightState.Cleared;
        if (t >= _nextHud)
        {
            _nextHud = t + 0.1;
            _menu = corner() is Frame c && BarReader.IsMenu(c);
            if (Tracker.State != FightState.Fighting) ReadParty(t, party);
        }
        // When a cutscene ends, the list can be back a moment before the bar.
        bool hud = double.IsNaN(_summaryAt) ? t - _partySeen < 0.3 && _partySeen - _partySince > 0.4 : t - _partySeen < 1;
        if (_menu || !dead && !hud) return GameView.None;
        if (double.IsNaN(_summaryAt)) _summaryAt = t;
        return GameView.Summary;
    }

    /// <summary>True once a boss has been there for a while without any countdown.</summary>
    bool UntimedBoss(Frame f, double t)
    {
        if (Timer != null || t - _barLast > 1) { _barSince = double.NaN; _untimedReads = 0; }
        if (!Bar.Visible) return false;
        _barLast = t;
        if (double.IsNaN(_barSince)) _barSince = t;
        if (t - _barSince < 0.8 || t < _nextName) return false;
        _nextName = t + 0.4;
        string? n = null;
        RawName = _ocr.ReadName(f, x => (n = _db?.MatchName(x, Language)) ?? MonsterTable.MatchName(x, Language)).Raw; RawLevel = _ocr.ReadLevel(f, Bar.Wide);
        if (RawLevel is not int level || RawName.Count(char.IsLetter) < Language.MinLetters) return false;
        // A current Stygian boss normally has a countdown, so something probably covers it.
        bool stygian = n != null && _db!.Find(n, level) != null;
        return ++_untimedReads >= (stygian ? 12 : 2);
    }

    void Identify(Frame f, double t)
    {
        if (Tracker.Timed && _db == null) return;   // could be a Stygian boss
        _nextName = t + 0.4;
        string? stygian = null;
        (RawName, _) = _ocr.ReadName(f, x => (stygian = Tracker.Timed ? _db!.MatchName(x, Language) : null) ?? MonsterTable.MatchName(x, Language));
        RawLevel = _ocr.ReadLevel(f, Bar.Wide);
        _name = stygian ?? _name;
        if (RawLevel is not int level) return;
        if (stygian != null && _db!.Find(stygian, level) is Boss s)
        {
            _votes.Add(s);
            Boss = _votes.Where(v => !v.Other).GroupBy(v => v).OrderByDescending(g => g.Count()).First().Key;
            return;
        }
        string name = MonsterTable.MatchName(RawName, Language) ?? RawName;
        if (name.Count(char.IsLetter) < Language.MinLetters || _votes.Any(v => !v.Other)) return;
        _votes.Add(new(name, level, 0) { Other = true });
        // One misread level must not turn a Stygian fight into something else.
        int need = !Tracker.Timed ? 1 : stygian != null ? 4 : 2;
        if (_votes.Count(v => v == _votes[^1]) < need) { if (_votes.Count == 5) _votes.RemoveAt(0); return; }
        Boss = MakeOther(name, level, Tracker.Timed);
        Tracker.SetOther();
    }

    static string MeasuredKey(string key, bool timed) => timed ? key + " (with countdown)" : key;

    Boss MakeOther(string name, int level, bool timed)
    {
        var b = new Boss(name, level, 0) { Other = true };
        if (timed) _timedKeys.Add(b.Key); else _timedKeys.Remove(b.Key);
        var possible = Possible(name, level, timed);
        if (Overrides().TryGetValue(b.Key, out double hp)) b = b with { MaxHp = hp };
        else if (_measured.TryGetValue(MeasuredKey(b.Key, timed), out hp) && possible.Contains(hp)) b = b with { MaxHp = hp };
        else b = b with { MaxHp = possible.FirstOrDefault(), Approx = !Certain(name, possible, timed), Unconfirmed = true };
        return Others[b.Key] = b;
    }

    double[] Possible(string name, int level, bool timed) => MonsterTable.Candidates(name, level, timed, Recorded ?? DateTime.Now);

    /// <summary>Only one max HP is possible, or the game's lists of open-world and weekly bosses say which. Where there is a countdown, it can be multiplied, so there it never is.</summary>
    static bool Certain(string name, double[] possible, bool timed) => !timed && (possible.Distinct().Count() == 1 || MonsterTable.Known(name));

    /// <summary>Whenever the bar has dropped and rests again, compares the drop with the damage numbers on screen.</summary>
    void Measure(Boss boss, double t, Func<Frame?> field)
    {
        if (_reading is { IsCompleted: true } done)
        {
            _reading = null;
            if (done.IsCompletedSuccessfully && done.Result is (string key, (double hp, bool exact)) && key == boss.Key)
            {
                // Hits can still show that the only value in the game data is wrong here, e.g. in co-op.
                var known = Possible(boss.Name, boss.Level, Tracker.Timed);
                bool certain = exact || known.FirstOrDefault() == hp && Certain(boss.Name, known, Tracker.Timed);
                Boss = Others[key] = boss with { MaxHp = Math.Round(hp), Approx = !certain, Unconfirmed = !exact };
                if (exact) Remember(MeasuredKey(key, Tracker.Timed), hp);
                if (exact) return;
            }
        }
        if (!Bar.Visible || Bar.Fraction == 0) { _lastBars.Clear(); _stable = double.NaN; return; }
        _lastBars.Add(Bar.Fraction);
        if (_lastBars.Count > 3) _lastBars.RemoveAt(0);
        if (_lastBars.Count < 3 || _lastBars.Max() - _lastBars.Min() > 0.0025) return;
        double now = _lastBars[1], drop = _stable - now;
        if (Math.Abs(drop) < HpEstimator.MinDrop) return;
        _stable = now;
        if (!(drop > 0) || _reading != null || field() is not Frame g) return;

        string k = boss.Key; bool timed = Tracker.Timed;
        double length = BarReader.Length(Bar.Wide) * Math.Min(1, g.Scale);
        if (!_estimators.TryGetValue(MeasuredKey(k, timed), out var est)) _estimators[MeasuredKey(k, timed)] = est = new();
        var possible = Possible(boss.Name, boss.Level, timed);
        _reading = Task.Run(() => { est.Add(t, drop, length, _hits.Read(g)); return (k, est.Resolve(possible)); });
        if (_wait) _reading.Wait();
    }

    void Remember(string key, double hp)
    {
        _measured[key] = hp;
        if (_measuredFile == null) return;
        try { Directory.CreateDirectory(Path.GetDirectoryName(_measuredFile)!); File.WriteAllText(_measuredFile, JsonSerializer.Serialize(_measured, new JsonSerializerOptions { WriteIndented = true })); }
        catch (IOException) { }   // only means measuring it again next time
    }
}
