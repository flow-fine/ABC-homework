using System.Globalization;
using Robocode.TankRoyale.BotApi;
using Robocode.TankRoyale.BotApi.Events;
using Robocode.TankRoyale.BotApi.Graphics;

namespace Helium;

sealed class EnemyTrack
{
    public const int DistSegs = 3;
    public const int SpeedSegs = 3;
    public const int WallSegs = 2;
    public const int GfBins = 21;
    public const int GunCount = 5;

    public int Id;
    public bool Alive = true;
    public double X, Y, Dir, Speed, Energy = 100.0;
    public int LastTurn = -999;
    public double TurnRate;
    public double LatDir = 1.0;

    public double PendingHitDmg;
    public int PendingHitTurn = -999;

    public readonly double[] GunHits = new double[GunCount];
    public readonly double[] GunTries = new double[GunCount];
    public readonly double[,,,] GfSeg = new double[DistSegs, SpeedSegs, WallSegs, GfBins];
    public readonly double[] GfGlobal = new double[GfBins];

    public void ResetRound()
    {
        Alive = true;
        LastTurn = -999;
        TurnRate = 0.0;
        LatDir = 1.0;
        Energy = 100.0;
        PendingHitDmg = 0.0;
        PendingHitTurn = -999;
    }

    public int PickBestGun()
    {
        int best = 1;
        double bestRate = -1.0;
        for (int i = 0; i < GunCount; i++)
        {
            double prior = i switch { 4 => 0.29, 3 => 0.27, 2 => 0.25, 1 => 0.25, _ => 0.14 };
            double rate = (GunHits[i] + prior * 2.2) / (GunTries[i] + 2.2);
            if (rate > bestRate) { bestRate = rate; best = i; }
        }
        return best;
    }

    public double GetHitRate(int gun, out double tries)
    {
        tries = GunTries[gun];
        return tries < 0.5 ? 0.25 : GunHits[gun] / tries;
    }

    public double PredictGfOffset(int dSeg, int sSeg, int wSeg, double mea, double latDir)
    {
        int bestBin = GfBins / 2;
        double bestScore = -1.0;
        for (int b = 0; b < GfBins; b++)
        {
            double s = GfSeg[dSeg, sSeg, wSeg, b] + GfGlobal[b] * 0.55;
            if (s > bestScore) { bestScore = s; bestBin = b; }
        }
        double gf = (bestBin / (double)(GfBins - 1)) * 2.0 - 1.0;
        return latDir * gf * mea;
    }

    public void UpdateGf(int dSeg, int sSeg, int wSeg, double gf)
    {
        double center = (Math.Clamp(gf, -1.0, 1.0) + 1.0) * 0.5 * (GfBins - 1);
        for (int b = 0; b < GfBins; b++)
        {
            double d = b - center;
            double bump = Math.Exp(-0.5 * (d * d) / 2.25);
            GfSeg[dSeg, sSeg, wSeg, b] = GfSeg[dSeg, sSeg, wSeg, b] * 0.965 + bump;
            GfGlobal[b] = GfGlobal[b] * 0.975 + bump * 0.8;
        }
    }
}

sealed class AllyTrack
{
    public int Id;
    public bool Alive = true;
    public double X, Y, Dir, Speed, Energy = 100.0;
    public int LastTurn = -999;
    public int VoteId = -1;
    public int VoteTurn = -999;

    public void ResetRound()
    {
        Alive = true;
        LastTurn = -999;
        VoteId = -1;
        VoteTurn = -999;
        Energy = 100.0;
    }
}

struct VirtualWave
{
    public int EnemyId;
    public double Ox, Oy;
    public int StartTurn;
    public double Speed;
    public double BaseBearing;
    public double Mea;
    public double LatDir;
    public int DSeg, SSeg, WSeg;
    public double G0, G1, G2, G3, G4;
}

struct IncomingWave
{
    public int ShooterId;
    public double Ox, Oy;
    public int StartTurn;
    public double Speed;
    public double Power;
    public double RefX, RefY, RefDirRad, RefSpeed;
}

public sealed class HeliumBot : Bot
{
    const double D2R = Math.PI / 180.0;
    const double R2D = 180.0 / Math.PI;
    const double Half = 18.0;
    const int MaxVirtualWaves = 28;
    const int MaxIncomingWaves = 22;

    readonly int _slot;
    readonly Random _rng;
    readonly Dictionary<int, EnemyTrack> _enemies = new(8);
    readonly Dictionary<int, AllyTrack> _allies = new(4);
    readonly List<VirtualWave> _vWaves = new(MaxVirtualWaves + 4);
    readonly List<IncomingWave> _inWaves = new(MaxIncomingWaves + 4);
    readonly List<EnemyTrack> _candidates = new(6);

    int _round = -1;
    int _lastTurn = -1;
    int _lastBroadcast = -1;
    int _focusId = -1;
    double _radarDir = 1.0;

    bool _hasGoal;
    double _goalX, _goalY;
    int _goalTurn = -999;
    bool _waveAlert;
    int _wallCd, _botCd;

    double _prevX, _prevY, _prevDirRad, _prevSpd;
    int _lastSelfTurn = -1;
    int _lastVWaveTurn = -999;

    public HeliumBot(int slot, BotInfo info) : base(info)
    {
        _slot = slot;
        _rng = new Random(4099 + slot * 137);
        _radarDir = (slot == 1) ? -1.0 : 1.0;
    }

    public static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string name = args.Length > 0 ? args[0] : "Helium-A";
        int slot = name.EndsWith("B", StringComparison.OrdinalIgnoreCase) ? 1
                 : name.EndsWith("C", StringComparison.OrdinalIgnoreCase) ? 2 : 0;

        var b = BotInfo.Builder()
            .SetName(name).SetVersion("3.0").AddAuthor("Helium")
            .SetDescription("Helium 3V3 autonomous team")
            .SetPlatform(".NET 8").SetProgrammingLang("C#").AddGameType("classic");

        var pos = ParsePos(Environment.GetEnvironmentVariable("HELIUM_START_POS"));
        if (pos != null) b.SetInitialPosition(pos);

        new HeliumBot(slot, b.Build()).Start();
    }

    static InitialPosition? ParsePos(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var span = raw.AsSpan().Trim();
        int c1 = span.IndexOf(',');
        if (c1 <= 0) return null;
        var rest = span[(c1 + 1)..];
        int c2 = rest.IndexOf(',');
        if (c2 <= 0) return null;
        if (double.TryParse(span[..c1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
         && double.TryParse(rest[..c2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double y)
         && double.TryParse(rest[(c2 + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
            return InitialPosition.FromString($"{x},{y},{d}");
        return null;
    }

    double MapScale() => Math.Clamp(Math.Sqrt((ArenaWidth * ArenaHeight) / (800.0 * 600.0)), 0.85, 1.75);

    public override void Run()
    {
        AdjustGunForBodyTurn = true;
        AdjustRadarForBodyTurn = true;
        AdjustRadarForGunTurn = true;

        BodyColor = _slot switch
        {
            0 => Color.FromRgb(16, 52, 118),
            1 => Color.FromRgb(18, 92, 128),
            _ => Color.FromRgb(22, 118, 102)
        };
        TurretColor = Color.FromRgb(90, 225, 255);
        RadarColor = Color.FromRgb(220, 252, 255);
        BulletColor = Color.FromRgb(255, 206, 48);
        ScanColor = Color.FromRgb(64, 232, 255);

        ResetRound(RoundNumber);

        while (IsRunning)
        {
            int turn = TurnNumber;
            if (_round != RoundNumber || turn < _lastTurn) ResetRound(RoundNumber);
            _lastTurn = turn;

            if (_lastSelfTurn < 0)
            {
                _prevX = X; _prevY = Y; _prevDirRad = Direction * D2R; _prevSpd = Speed;
            }

            UpdateVirtualWaves(turn);
            PruneIncomingWaves(turn);

            EnemyTrack? target = SelectTarget(turn);
            BroadcastIntel(turn);
            DoRadar(turn, target);
            DoMovement(turn, target);
            DoGunAndFire(turn, target);

            _prevX = X; _prevY = Y; _prevDirRad = Direction * D2R; _prevSpd = Speed;
            _lastSelfTurn = turn;

            if (_wallCd > 0) _wallCd--;
            if (_botCd > 0) _botCd--;

            Go();
        }
    }

    public override void OnRoundStarted(RoundStartedEvent e) => ResetRound(e.RoundNumber);

    void ResetRound(int round)
    {
        _round = round;
        _lastTurn = -1;
        _lastBroadcast = -1;
        _focusId = -1;
        _radarDir = (_slot == 1) ? -1.0 : 1.0;
        _hasGoal = false;
        _goalTurn = -999;
        _waveAlert = false;
        _wallCd = 0;
        _botCd = 0;
        _lastSelfTurn = -1;
        _lastVWaveTurn = -999;
        _vWaves.Clear();
        _inWaves.Clear();
        foreach (var e in _enemies.Values) e.ResetRound();
        foreach (var a in _allies.Values) a.ResetRound();
    }

    public override void OnScannedBot(ScannedBotEvent e)
    {
        if (e.ScannedBotId == MyId) return;
        int turn = TurnNumber;
        if (IsTeammate(e.ScannedBotId))
        {
            UpdateAlly(e.ScannedBotId, e.X, e.Y, e.Direction, e.Speed, e.Energy, turn);
            return;
        }
        UpdateEnemy(e.ScannedBotId, e.X, e.Y, e.Direction, e.Speed, e.Energy, turn, direct: true);
    }

    public override void OnBulletHit(BulletHitBotEvent e)
    {
        if (IsTeammate(e.VictimId)) return;
        var en = GetEnemy(e.VictimId);
        en.PendingHitDmg += e.Damage;
        en.PendingHitTurn = TurnNumber;
        if (TeammateIds.Count > 0)
        {
            BroadcastTeamMessage(string.Create(CultureInfo.InvariantCulture, $"H|{e.VictimId}|{e.Damage:F2}|{TurnNumber}"));
        }
    }

    public override void OnHitByBullet(HitByBulletEvent e)
    {
        _waveAlert = true;
        _hasGoal = false;
    }

    public override void OnHitWall(HitWallEvent e)
    {
        if (_wallCd <= 0) { _wallCd = 7; _hasGoal = false; }
    }

    public override void OnHitBot(HitBotEvent e)
    {
        if (!IsTeammate(e.VictimId))
        {
            var en = GetEnemy(e.VictimId);
            en.PendingHitDmg += Constants.RamDamage;
            en.PendingHitTurn = TurnNumber;
        }
        if (_botCd <= 0) { _botCd = 6; _hasGoal = false; }
    }

    public override void OnBotDeath(BotDeathEvent e)
    {
        if (_enemies.TryGetValue(e.VictimId, out var en)) en.Alive = false;
        if (_allies.TryGetValue(e.VictimId, out var al)) al.Alive = false;
        if (_focusId == e.VictimId) _focusId = -1;
    }

    public override void OnSkippedTurn(SkippedTurnEvent e)
    {
        Console.WriteLine($"HELIUM_SKIP t={e.TurnNumber}");
    }

    public override void OnTeamMessage(TeamMessageEvent e)
    {
        if (e.Message is not string s || s.Length < 4 || s[1] != '|') return;
        var body = s.AsSpan(2);
        char kind = s[0];
        if (kind == 'A')
        {
            if (TryInt(ref body, out int id) && id != MyId
             && TryDbl(ref body, out double x) && TryDbl(ref body, out double y)
             && TryDbl(ref body, out double d) && TryDbl(ref body, out double spd)
             && TryDbl(ref body, out double hp) && TryInt(ref body, out int t)
             && TryInt(ref body, out int vote))
            {
                var al = UpdateAlly(id, x, y, d, spd, hp, t);
                if (t >= al.VoteTurn) { al.VoteId = vote; al.VoteTurn = t; }
            }
        }
        else if (kind == 'E')
        {
            if (TryInt(ref body, out int id) && id != MyId && !IsTeammate(id)
             && TryDbl(ref body, out double x) && TryDbl(ref body, out double y)
             && TryDbl(ref body, out double d) && TryDbl(ref body, out double spd)
             && TryDbl(ref body, out double hp) && TryInt(ref body, out int t))
            {
                UpdateEnemy(id, x, y, d, spd, hp, t, direct: false);
            }
        }
        else if (kind == 'H')
        {
            if (TryInt(ref body, out int id) && !IsTeammate(id)
             && TryDbl(ref body, out double dmg) && TryInt(ref body, out int t))
            {
                var en = GetEnemy(id);
                en.PendingHitDmg += dmg;
                en.PendingHitTurn = t;
            }
        }
    }

    static bool TryInt(ref ReadOnlySpan<char> s, out int v)
    {
        int i = s.IndexOf('|');
        ReadOnlySpan<char> tok = i >= 0 ? s[..i] : s;
        s = i >= 0 ? s[(i + 1)..] : ReadOnlySpan<char>.Empty;
        return int.TryParse(tok, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
    }

    static bool TryDbl(ref ReadOnlySpan<char> s, out double v)
    {
        int i = s.IndexOf('|');
        ReadOnlySpan<char> tok = i >= 0 ? s[..i] : s;
        s = i >= 0 ? s[(i + 1)..] : ReadOnlySpan<char>.Empty;
        return double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    }

    EnemyTrack GetEnemy(int id)
    {
        if (!_enemies.TryGetValue(id, out var e)) { e = new EnemyTrack { Id = id }; _enemies[id] = e; }
        return e;
    }

    AllyTrack UpdateAlly(int id, double x, double y, double dir, double spd, double hp, int turn)
    {
        if (!_allies.TryGetValue(id, out var al)) { al = new AllyTrack { Id = id }; _allies[id] = al; }
        if (turn >= al.LastTurn)
        {
            al.X = x; al.Y = y; al.Dir = dir; al.Speed = spd; al.Energy = hp;
            al.LastTurn = turn; al.Alive = true;
        }
        return al;
    }

    void UpdateEnemy(int id, double x, double y, double dir, double spd, double hp, int turn, bool direct)
    {
        var en = GetEnemy(id);
        if (turn <= en.LastTurn) return;

        int dt = turn - en.LastTurn;
        if (en.LastTurn >= 0 && dt > 0 && dt <= 6)
        {
            double da = CalcDeltaAngle(dir, en.Dir);
            en.TurnRate = 0.6 * en.TurnRate + 0.4 * Math.Clamp(da / dt, -Constants.MaxTurnRate, Constants.MaxTurnRate);

            double hit = 0.0;
            if (turn - en.PendingHitTurn <= 4) { hit = en.PendingHitDmg; en.PendingHitDmg = 0.0; }
            double drop = (en.Energy - hp) - hit;
            if (drop >= 0.09 && drop <= 3.01 && !NearBot(en.X, en.Y, id))
            {
                if (_inWaves.Count >= MaxIncomingWaves) _inWaves.RemoveAt(0);
                _inWaves.Add(new IncomingWave
                {
                    ShooterId = id, Ox = en.X, Oy = en.Y, StartTurn = en.LastTurn,
                    Power = drop, Speed = CalcBulletSpeed(drop),
                    RefX = _prevX, RefY = _prevY, RefDirRad = _prevDirRad, RefSpeed = _prevSpd
                });
                if (direct && DistanceTo(en.X, en.Y) < 480.0 * MapScale()) _waveAlert = true;
            }
        }
        else en.TurnRate = 0.0;

        double bearing = Math.Atan2(y - Y, x - X);
        double lat = spd * Math.Sin(dir * D2R - bearing);
        if (Math.Abs(lat) > 0.35) en.LatDir = lat >= 0 ? 1.0 : -1.0;

        en.X = x; en.Y = y; en.Dir = dir; en.Speed = spd; en.Energy = hp;
        en.LastTurn = turn; en.Alive = true;
    }

    bool NearBot(double ex, double ey, int excludeId)
    {
        if (DistanceTo(ex, ey) < 42.0) return true;
        foreach (var al in _allies.Values) if (al.Alive && Dist(ex, ey, al.X, al.Y) < 42.0) return true;
        foreach (var o in _enemies.Values) if (o.Alive && o.Id != excludeId && Dist(ex, ey, o.X, o.Y) < 42.0) return true;
        return false;
    }

    void BroadcastIntel(int turn)
    {
        if (turn == _lastBroadcast || TeammateIds.Count == 0) return;
        _lastBroadcast = turn;

        BroadcastTeamMessage(string.Create(CultureInfo.InvariantCulture,
            $"A|{MyId}|{X:F1}|{Y:F1}|{Direction:F1}|{Speed:F1}|{Energy:F1}|{turn}|{_focusId}"));

        EnemyTrack? freshest = null;
        foreach (var e in _enemies.Values)
            if (e.Alive && turn - e.LastTurn <= 2 && (freshest == null || e.LastTurn > freshest.LastTurn))
                freshest = e;

        if (freshest != null)
        {
            BroadcastTeamMessage(string.Create(CultureInfo.InvariantCulture,
                $"E|{freshest.Id}|{freshest.X:F1}|{freshest.Y:F1}|{freshest.Dir:F1}|{freshest.Speed:F1}|{freshest.Energy:F1}|{freshest.LastTurn}"));
        }
    }

    void PruneIncomingWaves(int turn)
    {
        for (int i = _inWaves.Count - 1; i >= 0; i--)
        {
            var w = _inWaves[i];
            if ((turn - w.StartTurn) * w.Speed > DistanceTo(w.Ox, w.Oy) + 60.0 || turn - w.StartTurn > 130)
                _inWaves.RemoveAt(i);
        }
    }

    void UpdateVirtualWaves(int turn)
    {
        for (int i = _vWaves.Count - 1; i >= 0; i--)
        {
            var w = _vWaves[i];
            if (!_enemies.TryGetValue(w.EnemyId, out var en) || !en.Alive || turn - w.StartTurn > 130)
            {
                _vWaves.RemoveAt(i);
                continue;
            }
            if (turn - en.LastTurn > 5) continue;

            double distNow = Dist(w.Ox, w.Oy, en.X, en.Y);
            if ((turn - w.StartTurn) * w.Speed + 10.0 < distNow) continue;

            double actual = Math.Atan2(en.Y - w.Oy, en.X - w.Ox);
            double halfHit = Math.Atan2(Half, Math.Max(distNow, 18.0));

            ScoreGun(en, 0, w.G0, actual, halfHit);
            ScoreGun(en, 1, w.G1, actual, halfHit);
            ScoreGun(en, 2, w.G2, actual, halfHit);
            ScoreGun(en, 3, w.G3, actual, halfHit);
            ScoreGun(en, 4, w.G4, actual, halfHit);

            double gf = (NormRad(actual - w.BaseBearing) * w.LatDir) / Math.Max(w.Mea, 0.15);
            en.UpdateGf(w.DSeg, w.SSeg, w.WSeg, gf);
            _vWaves.RemoveAt(i);
        }
    }

    static void ScoreGun(EnemyTrack en, int idx, double pred, double actual, double tol)
    {
        double hit = Math.Abs(NormRad(actual - pred)) <= tol ? 1.0 : 0.0;
        en.GunHits[idx] = en.GunHits[idx] * 0.94 + hit;
        en.GunTries[idx] = en.GunTries[idx] * 0.94 + 1.0;
    }

    double TargetPriority(EnemyTrack e, int turn)
    {
        double rawDist = DistanceTo(e.X, e.Y);
        double scale = MapScale();
        double normDist = rawDist / scale;
        int age = turn - e.LastTurn;

        double score = (100.0 - e.Energy) * 1.95 - normDist * 0.55 - age * 4.5;
        if (rawDist < 210.0) score += (210.0 - rawDist) * 1.35;
        if (e.Energy <= 25.0) score += 130.0;
        if (e.Energy <= 12.0) score += 85.0;
        if (e.Id == _focusId) score += 38.0;

        foreach (var al in _allies.Values)
            if (al.Alive && al.VoteId == e.Id && turn - al.VoteTurn <= 8)
                score += 62.0;

        return score;
    }

    EnemyTrack? SelectTarget(int turn)
    {
        _candidates.Clear();
        foreach (var e in _enemies.Values)
            if (e.Alive && turn - e.LastTurn <= 45) _candidates.Add(e);

        if (_candidates.Count == 0) { _focusId = -1; return null; }

        EnemyTrack best = _candidates[0];
        double bestS = TargetPriority(best, turn);
        for (int i = 1; i < _candidates.Count; i++)
        {
            double s = TargetPriority(_candidates[i], turn);
            if (s > bestS + 0.01 || (Math.Abs(s - bestS) <= 0.01 && _candidates[i].Id < best.Id))
            {
                bestS = s; best = _candidates[i];
            }
        }
        _focusId = best.Id;
        return best;
    }

    void DoRadar(int turn, EnemyTrack? target)
    {
        int alive = 0;
        EnemyTrack? stalest = null;
        foreach (var e in _enemies.Values)
        {
            if (!e.Alive) continue;
            alive++;
            if (stalest == null || e.LastTurn < stalest.LastTurn) stalest = e;
        }
        if (stalest == null || alive < EnemyCount)
        {
            SetTurnRadarLeft(Constants.MaxRadarTurnRate * _radarDir);
            return;
        }

        if (EnemyCount == 1)
        {
            double d = CalcDeltaAngle(DirectionTo(stalest.X, stalest.Y), RadarDirection);
            _radarDir = d >= 0 ? 1.0 : -1.0;
            SetTurnRadarLeft(Math.Clamp(d + _radarDir * 15.0, -45.0, 45.0));
        }
        else if (turn - stalest.LastTurn >= 2)
        {
            double d = CalcDeltaAngle(DirectionTo(stalest.X, stalest.Y), RadarDirection);
            _radarDir = d >= 0 ? 1.0 : -1.0;
            SetTurnRadarLeft(Math.Clamp(d * 1.35 + _radarDir * 12.0, -45.0, 45.0));
        }
        else
        {
            SetTurnRadarLeft(Constants.MaxRadarTurnRate * _radarDir);
        }
    }

    void DoMovement(int turn, EnemyTrack? target)
    {
        bool replan = !_hasGoal || _waveAlert || turn - _goalTurn >= 8 || Dist(X, Y, _goalX, _goalY) < 22.0;
        if (replan)
        {
            _waveAlert = false;
            PickMrmGoal(turn, target);
        }
        MoveToward(DirectionTo(_goalX, _goalY));
    }

    void PickMrmGoal(int turn, EnemyTrack? target)
    {
        double scale = MapScale();
        double minX = 46.0, maxX = ArenaWidth - 46.0;
        double minY = 46.0, maxY = ArenaHeight - 46.0;

        int aliveEn = 0, aliveAl = 1;
        foreach (var e in _enemies.Values) if (e.Alive) aliveEn++;
        foreach (var a in _allies.Values) if (a.Alive) aliveAl++;

        bool adv = aliveAl > aliveEn;
        double idealDist = (adv ? 200.0 : (265.0 + _slot * 24.0)) * Math.Clamp(scale, 1.0, 1.32);
        double wallZone = 90.0 * Math.Clamp(scale, 1.0, 1.25);
        double cornerZone = 145.0 * Math.Clamp(scale, 1.0, 1.25);
        double allySep = 175.0 * Math.Clamp(scale, 1.0, 1.30);

        double bestRisk = double.PositiveInfinity;
        double bestX = ArenaWidth * 0.5, bestY = ArenaHeight * 0.5;

        for (int ring = 0; ring < 2; ring++)
        {
            int count = ring == 0 ? 16 : 4;
            double step = (ring == 0 ? 108.0 : 62.0) * Math.Clamp(scale, 1.0, 1.2);
            for (int i = 0; i < count; i++)
            {
                double ang = (i * (2.0 * Math.PI / count)) + ((turn % 7) * 0.03) + ring * 0.39;
                double px = Math.Clamp(X + Math.Cos(ang) * step, minX, maxX);
                double py = Math.Clamp(Y + Math.Sin(ang) * step, minY, maxY);
                if (Dist(X, Y, px, py) < 24.0) continue;

                double risk = ring * 0.35;

                double wDist = Math.Min(Math.Min(px, ArenaWidth - px), Math.Min(py, ArenaHeight - py));
                if (wDist < wallZone)
                {
                    double t = (wallZone - wDist) / wallZone;
                    risk += t * t * 10.0;
                }
                if (Math.Min(px, ArenaWidth - px) < cornerZone && Math.Min(py, ArenaHeight - py) < cornerZone)
                    risk += 2.8;

                foreach (var e in _enemies.Values)
                {
                    if (!e.Alive || turn - e.LastTurn > 28) continue;
                    double d = Math.Max(Dist(px, py, e.X, e.Y), 30.0);
                    double ew = 0.55 + Math.Clamp(e.Energy / 100.0, 0.1, 1.0);
                    risk += (ew * 74000.0) / (d * d);
                    if (d < 190.0)
                    {
                        double closeT = (190.0 - d) / 190.0;
                        risk += closeT * closeT * 6.5;
                    }

                    if (target != null && e.Id == target.Id)
                    {
                        double diff = (d - idealDist) / Math.Clamp(scale, 1.0, 1.3);
                        risk += (diff * diff) / 36000.0;
                        double toT = Math.Atan2(e.Y - Y, e.X - X);
                        double mv = Math.Atan2(py - Y, px - X);
                        risk += Math.Abs(Math.Cos(mv - toT)) * 1.15;
                    }
                }

                foreach (var al in _allies.Values)
                {
                    if (!al.Alive || turn - al.LastTurn > 18) continue;
                    double d = Math.Max(Dist(px, py, al.X, al.Y), 25.0);
                    if (d < allySep)
                    {
                        double t = (allySep - d) / allySep;
                        risk += t * t * 7.5 + 19000.0 / (d * d);
                    }
                }

                for (int wi = 0; wi < _inWaves.Count; wi++)
                {
                    var w = _inWaves[wi];
                    double dCand = Dist(px, py, w.Ox, w.Oy);
                    double waveNow = (turn - w.StartTurn) * w.Speed;
                    if (dCand < waveNow - 18.0) continue;

                    double ticks = Math.Max(1.0, (dCand - waveNow) / w.Speed);
                    double urg = (1.6 + w.Power * 0.92) / (1.0 + ticks * 0.085);

                    double dHo = PointRayDist(px, py, w.Ox, w.Oy, w.RefX, w.RefY);
                    double tRef = Math.Max(Dist(w.Ox, w.Oy, w.RefX, w.RefY), 18.0) / w.Speed;
                    double lx = Math.Clamp(w.RefX + Math.Cos(w.RefDirRad) * w.RefSpeed * tRef, Half, ArenaWidth - Half);
                    double ly = Math.Clamp(w.RefY + Math.Sin(w.RefDirRad) * w.RefSpeed * tRef, Half, ArenaHeight - Half);
                    double dLin = PointRayDist(px, py, w.Ox, w.Oy, lx, ly);

                    double hx = 0.5 * (w.RefX + lx), hy = 0.5 * (w.RefY + ly);
                    double dHalf = PointRayDist(px, py, w.Ox, w.Oy, hx, hy);

                    double tHo = Math.Exp(-(dHo * dHo) / (34.0 * 34.0));
                    double tLin = Math.Exp(-(dLin * dLin) / (34.0 * 34.0));
                    double tHalf = Math.Exp(-(dHalf * dHalf) / (32.0 * 32.0));
                    risk += urg * (tHo * 4.0 + tLin * 3.8 + tHalf * 1.9);
                }

                double moveDeg = Math.Atan2(py - Y, px - X) * R2D;
                double turnCost = Math.Abs(CalcDeltaAngle(moveDeg, Direction));
                if (turnCost > 90.0) turnCost = 180.0 - turnCost;
                risk += (turnCost / 90.0) * 0.72;

                if (risk < bestRisk) { bestRisk = risk; bestX = px; bestY = py; }
            }
        }

        _goalX = bestX;
        _goalY = bestY;
        _goalTurn = turn;
        _hasGoal = true;
    }

    void MoveToward(double deg)
    {
        double a = CalcDeltaAngle(deg, Direction);
        double spd = Constants.MaxSpeed;
        if (Math.Abs(a) > 90.0) { a = NormalizeRelativeAngle(a + 180.0); spd = -Constants.MaxSpeed; }
        SetTurnLeft(a);
        TargetSpeed = spd;
    }

    void DoGunAndFire(int turn, EnemyTrack? primary)
    {
        if (primary == null) { SetTurnGunLeft(Constants.MaxGunTurnRate); return; }

        EnemyTrack active = primary;
        double dist = DistanceTo(active.X, active.Y);
        double power = PickPower(active, dist);
        double aimRad = ComputeAim(active, turn, power, out double predX, out double predY, emitWave: true);

        if (AllyBlocking(predX, predY, power, turn))
        {
            double bestAlt = double.NegativeInfinity;
            for (int i = 0; i < _candidates.Count; i++)
            {
                var alt = _candidates[i];
                if (alt.Id == primary.Id) continue;
                double ad = DistanceTo(alt.X, alt.Y);
                double ap = PickPower(alt, ad);
                double ar = ComputeAim(alt, turn, ap, out double ax, out double ay, emitWave: false);
                if (!AllyBlocking(ax, ay, ap, turn))
                {
                    double sc = TargetPriority(alt, turn);
                    if (sc > bestAlt) { bestAlt = sc; active = alt; dist = ad; power = ap; aimRad = ar; predX = ax; predY = ay; }
                }
            }
        }

        double gunDelta = CalcDeltaAngle(aimRad * R2D, GunDirection);
        SetTurnGunLeft(gunDelta);

        if (GunHeat > 0.0 || Energy <= 0.6) return;
        double tol = Math.Clamp(Math.Atan2(Half, Math.Max(dist, 36.0)) * R2D, 2.2, 11.0);
        if (Math.Abs(gunDelta) <= tol && turn - active.LastTurn <= 10 && !AllyBlocking(predX, predY, power, turn))
        {
            SetFire(power);
        }
    }

    double ComputeAim(EnemyTrack e, int turn, double power, out double predX, out double predY, bool emitWave)
    {
        double bSpd = CalcBulletSpeed(power);
        int age = Math.Clamp(turn - e.LastTurn, 0, 8);
        double ex = e.X, ey = e.Y, ed = e.Dir;
        for (int s = 0; s < age; s++)
        {
            ex = Math.Clamp(ex + Math.Cos(ed * D2R) * e.Speed, Half, ArenaWidth - Half);
            ey = Math.Clamp(ey + Math.Sin(ed * D2R) * e.Speed, Half, ArenaHeight - Half);
        }

        double baseB = Math.Atan2(ey - Y, ex - X);
        double g0 = baseB;
        double g1 = PredictIter(ex, ey, ed, e.Speed, 0.0, bSpd, out double lx, out double ly);
        double tr = Math.Abs(e.TurnRate) <= 10.2 ? e.TurnRate * 0.85 : 0.0;
        double g2 = PredictIter(ex, ey, ed, e.Speed, tr, bSpd, out double cx, out double cy);
        double g3 = baseB + NormRad(g1 - baseB) * 0.52;

        double dist = Dist(X, Y, ex, ey);
        double scale = MapScale();
        double absLat = Math.Abs(e.Speed * Math.Sin(ed * D2R - baseB));
        int dSeg = dist < 200.0 * scale ? 0 : dist < 420.0 * scale ? 1 : 2;
        int sSeg = absLat < 2.2 ? 0 : absLat < 6.2 ? 1 : 2;
        int wSeg = WallClose(ex, ey, baseB + e.LatDir * 0.65, 110.0) ? 1 : 0;
        double mea = Math.Asin(Math.Clamp(Constants.MaxSpeed / bSpd, -1.0, 1.0));
        double g4 = baseB + e.PredictGfOffset(dSeg, sSeg, wSeg, mea, e.LatDir);

        if (emitWave && turn - e.LastTurn <= 4 && turn - _lastVWaveTurn >= 2 && dist < 950.0 * scale)
        {
            _lastVWaveTurn = turn;
            if (_vWaves.Count >= MaxVirtualWaves) _vWaves.RemoveAt(0);
            _vWaves.Add(new VirtualWave
            {
                EnemyId = e.Id, Ox = X, Oy = Y, StartTurn = turn, Speed = bSpd,
                BaseBearing = baseB, Mea = mea, LatDir = e.LatDir,
                DSeg = dSeg, SSeg = sSeg, WSeg = wSeg,
                G0 = g0, G1 = g1, G2 = g2, G3 = g3, G4 = g4
            });
        }

        int gun = e.PickBestGun();
        double ang = gun switch { 0 => g0, 1 => g1, 2 => g2, 3 => g3, _ => g4 };
        if (gun == 1) { predX = lx; predY = ly; }
        else if (gun == 2) { predX = cx; predY = cy; }
        else
        {
            predX = Math.Clamp(X + Math.Cos(ang) * dist, Half, ArenaWidth - Half);
            predY = Math.Clamp(Y + Math.Sin(ang) * dist, Half, ArenaHeight - Half);
        }
        return ang;
    }

    double PredictIter(double sx0, double sy0, double sd0, double spd, double tr, double bSpd, out double px, out double py)
    {
        px = sx0; py = sy0;
        for (int it = 0; it < 10; it++)
        {
            int steps = Math.Min((int)Math.Ceiling(Dist(X, Y, px, py) / bSpd), 65);
            double sx = sx0, sy = sy0, sd = sd0;
            for (int k = 0; k < steps; k++)
            {
                sd += tr;
                sx += Math.Cos(sd * D2R) * spd;
                sy += Math.Sin(sd * D2R) * spd;
                if (sx < Half || sx > ArenaWidth - Half || sy < Half || sy > ArenaHeight - Half)
                {
                    sx = Math.Clamp(sx, Half, ArenaWidth - Half);
                    sy = Math.Clamp(sy, Half, ArenaHeight - Half);
                    break;
                }
            }
            px = sx; py = sy;
        }
        return Math.Atan2(py - Y, px - X);
    }

    double PickPower(EnemyTrack e, double dist)
    {
        double p;
        if (dist < 150.0) p = 3.0;
        else if (dist < 270.0) p = 2.5;
        else if (dist < 420.0) p = 2.0;
        else if (dist < 580.0) p = 1.45;
        else p = 1.0;

        double hr = e.GetHitRate(e.PickBestGun(), out double tries);
        if (tries >= 5.0)
        {
            if (hr >= 0.36) p += 0.4;
            else if (hr < 0.16 && dist > 300.0) p -= 0.45;
        }
        if (dist > 520.0 && Energy < 42.0 && e.Energy > 20.0) p = Math.Min(p, 1.15);

        if (e.Energy <= 16.0)
        {
            double lethal = e.Energy <= 4.0 ? (e.Energy / 4.0) + 0.08 : ((e.Energy + 2.0) / 6.0) + 0.08;
            p = Math.Min(p, Math.Clamp(lethal, 0.15, 3.0));
        }

        if (Energy < 10.0)
        {
            if (!(e.Energy <= 4.0 && dist < 300.0)) p = Math.Min(p, Math.Max(0.15, Energy * 0.18));
        }
        else if (Energy < 22.0) p = Math.Min(p, 1.6);

        return Math.Clamp(p, Constants.MinFirepower, Constants.MaxFirepower);
    }

    bool AllyBlocking(double tx, double ty, double power, int turn)
    {
        double ax = tx - X, ay = ty - Y, len2 = ax * ax + ay * ay;
        if (len2 < 1.0) return false;
        double bSpd = CalcBulletSpeed(power);

        foreach (var al in _allies.Values)
        {
            if (!al.Alive || turn - al.LastTurn > 8) continue;
            double t = Dist(X, Y, al.X, al.Y) / bSpd;
            double cx = Math.Clamp(al.X + Math.Cos(al.Dir * D2R) * al.Speed * t, Half, ArenaWidth - Half);
            double cy = Math.Clamp(al.Y + Math.Sin(al.Dir * D2R) * al.Speed * t, Half, ArenaHeight - Half);
            double proj = ((cx - X) * ax + (cy - Y) * ay) / len2;
            if (proj <= 0.03 || proj >= 0.97) continue;
            double px = X + proj * ax, py = Y + proj * ay;
            if ((cx - px) * (cx - px) + (cy - py) * (cy - py) < 25.5 * 25.5) return true;
        }
        return false;
    }

    bool WallClose(double x, double y, double rad, double look)
    {
        double nx = x + Math.Cos(rad) * look, ny = y + Math.Sin(rad) * look;
        return nx < Half + 18 || nx > ArenaWidth - Half - 18 || ny < Half + 18 || ny > ArenaHeight - Half - 18;
    }

    static double Dist(double x1, double y1, double x2, double y2) => Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));

    static double PointRayDist(double px, double py, double ox, double oy, double tx, double ty)
    {
        double dx = tx - ox, dy = ty - oy, len2 = dx * dx + dy * dy;
        if (len2 < 1e-6) return Dist(px, py, ox, oy);
        double t = ((px - ox) * dx + (py - oy) * dy) / len2;
        if (t < 0.0) return Dist(px, py, ox, oy);
        return Dist(px, py, ox + t * dx, oy + t * dy);
    }

    static double NormRad(double a)
    {
        while (a > Math.PI) a -= 2.0 * Math.PI;
        while (a < -Math.PI) a += 2.0 * Math.PI;
        return a;
    }
}
