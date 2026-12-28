using System.Globalization;
using Robocode.TankRoyale.BotApi;
using Robocode.TankRoyale.BotApi.Events;
using Robocode.TankRoyale.BotApi.Graphics;

namespace NeonTeam;

public enum StrategyLevel
{
    Baseline = 0,
    Focus    = 1,
    VGuns    = 2,
    Radar    = 3,
    Mrm      = 4,
    Full     = 5
}

sealed class EnemyTrack
{
    public const int DistSegs = 3;
    public const int SpeedSegs = 3;
    public const int WallSegs = 2;
    public const int GfBins = 21;
    public const int GunCount = 5;

    public int Id;
    public bool Alive = true;

    public double X, Y, Direction, Speed, Energy = 100.0;
    public int LastTurn = -999;
    public double TurnRate;
    public double LatDir = 1.0;

    public double PendingHitDamage;
    public int PendingHitTurn = -999;

    public readonly double[] GunHits = new double[GunCount];
    public readonly double[] GunTries = new double[GunCount];
    public readonly double[,,,] GfSeg = new double[DistSegs, SpeedSegs, WallSegs, GfBins];
    public readonly double[] GfGlobal = new double[GfBins];

    public void ResetRoundState()
    {
        Alive = true;
        LastTurn = -999;
        TurnRate = 0.0;
        LatDir = 1.0;
        Energy = 100.0;
        PendingHitDamage = 0.0;
        PendingHitTurn = -999;
    }

    public int GetBestGun()
    {
        int best = 1;
        double bestRate = -1.0;
        for (int i = 0; i < GunCount; i++)
        {
            double priorHit = i switch { 4 => 0.28, 3 => 0.26, 2 => 0.25, 1 => 0.24, _ => 0.14 };
            double rate = (GunHits[i] + priorHit * 2.0) / (GunTries[i] + 2.0);
            if (rate > bestRate)
            {
                bestRate = rate;
                best = i;
            }
        }
        return best;
    }

    public double GetGunHitRate(int gun, out double tries)
    {
        tries = GunTries[gun];
        return tries < 0.5 ? 0.25 : GunHits[gun] / tries;
    }

    public double PredictGfAngleOffset(int dSeg, int sSeg, int wSeg, double mea, double latDir)
    {
        int bestBin = GfBins / 2;
        double bestScore = -1.0;
        for (int b = 0; b < GfBins; b++)
        {
            double s = GfSeg[dSeg, sSeg, wSeg, b] * 1.0 + GfGlobal[b] * 0.55;
            if (s > bestScore)
            {
                bestScore = s;
                bestBin = b;
            }
        }
        double gf = (bestBin / (double)(GfBins - 1)) * 2.0 - 1.0;
        return latDir * gf * mea;
    }

    public void UpdateGf(int dSeg, int sSeg, int wSeg, double gf)
    {
        double clamped = Math.Clamp(gf, -1.0, 1.0);
        double center = (clamped + 1.0) * 0.5 * (GfBins - 1);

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
    public double X, Y, Direction, Speed, Energy = 100.0;
    public int LastTurn = -999;
    public int VoteTargetId = -1;
    public int VoteTurn = -999;

    public void ResetRoundState()
    {
        Alive = true;
        LastTurn = -999;
        VoteTargetId = -1;
        VoteTurn = -999;
        Energy = 100.0;
    }
}

struct OurVirtualWave
{
    public int EnemyId;
    public double Ox, Oy;
    public int StartTurn;
    public double Speed;
    public double BaseBearing;
    public double Mea;
    public double LatDir;
    public int DistSeg, SpeedSeg, WallSeg;
    public double G0, G1, G2, G3, G4;
}

struct EnemyWave
{
    public int ShooterId;
    public double Ox, Oy;
    public int StartTurn;
    public double Speed;
    public double Power;
    public double RefX, RefY, RefDirRad, RefSpeed;
}

public sealed class NeonBot : Bot
{
    private const double Deg2Rad = Math.PI / 180.0;
    private const double Rad2Deg = 180.0 / Math.PI;
    private const double WallHalf = 18.0;
    private const int MaxOurWaves = 28;
    private const int MaxEnemyWaves = 20;

    private readonly int _roleIndex;
    private readonly StrategyLevel _level;
    private readonly Random _rng;

    private readonly Dictionary<int, EnemyTrack> _enemies = new(8);
    private readonly Dictionary<int, AllyTrack> _allies = new(4);
    private readonly List<OurVirtualWave> _ourWaves = new(MaxOurWaves + 4);
    private readonly List<EnemyWave> _enemyWaves = new(MaxEnemyWaves + 4);
    private readonly List<EnemyTrack> _candidateEnemies = new(6);

    private int _initializedRound = -1;
    private int _lastProcessedTurn = -1;
    private int _lastBroadcastTurn = -1;
    private int _focusTargetId = -1;

    private double _moveSign = 1.0;
    private int _nextFlipTurn = 20;
    private double _radarSweepDir = 1.0;
    private int _hitWallCooldown;
    private int _hitBotCooldown;

    private bool _hasGoal;
    private double _goalX, _goalY;
    private int _goalSetTurn = -999;
    private bool _newWaveArrived;

    private double _prevSelfX, _prevSelfY, _prevSelfDirRad, _prevSelfSpeed;
    private int _lastSelfTurn = -1;
    private int _lastVirtualWaveTurn = -999;

    public NeonBot(int roleIndex, StrategyLevel level, BotInfo info) : base(info)
    {
        _roleIndex = roleIndex;
        _level = level;
        _rng = new Random(2026 + roleIndex * 131 + (int)level * 17);
    }

    public static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string botName = args.Length > 0 ? args[0] : "Neon-A";
        string profile = args.Length > 1 ? args[1] : "full";

        int roleIndex = botName.EndsWith("B", StringComparison.OrdinalIgnoreCase) ? 1
            : botName.EndsWith("C", StringComparison.OrdinalIgnoreCase) ? 2 : 0;
        StrategyLevel level = ParseLevel(profile);

        var builder = BotInfo.Builder()
            .SetName(botName)
            .SetVersion("1.0")
            .AddAuthor("Neon")
            .SetDescription("3V3 autonomous tank team")
            .SetPlatform(".NET 8")
            .SetProgrammingLang("C#")
            .AddGameType("classic");

        var initPos = ParseInitialPosition(Environment.GetEnvironmentVariable("ABC_PRACTICE_POSITION"));
        if (initPos != null) builder.SetInitialPosition(initPos);

        new NeonBot(roleIndex, level, builder.Build()).Start();
    }

    private static StrategyLevel ParseLevel(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "v0" or "baseline" => StrategyLevel.Baseline,
        "v1" or "focus"    => StrategyLevel.Focus,
        "v2" or "vguns"    => StrategyLevel.VGuns,
        "v3" or "radar"    => StrategyLevel.Radar,
        "v4" or "mrm"      => StrategyLevel.Mrm,
        _                  => StrategyLevel.Full
    };

    private static InitialPosition? ParseInitialPosition(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var span = raw.AsSpan().Trim();
        int c1 = span.IndexOf(',');
        if (c1 <= 0) return null;
        var rest1 = span[(c1 + 1)..];
        int c2 = rest1.IndexOf(',');
        if (c2 <= 0) return null;
        if (double.TryParse(span[..c1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
            && double.TryParse(rest1[..c2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double y)
            && double.TryParse(rest1[(c2 + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
        {
            return InitialPosition.FromString($"{x},{y},{d}");
        }
        return null;
    }

    public override void Run()
    {
        AdjustGunForBodyTurn = true;
        AdjustRadarForBodyTurn = true;
        AdjustRadarForGunTurn = true;

        BodyColor = _roleIndex switch
        {
            0 => Color.FromRgb(18, 46, 98),
            1 => Color.FromRgb(22, 86, 112),
            _ => Color.FromRgb(24, 110, 92)
        };
        TurretColor = Color.FromRgb(0, 210, 255);
        RadarColor = Color.FromRgb(200, 248, 255);
        BulletColor = Color.FromRgb(255, 198, 40);
        ScanColor = Color.FromRgb(40, 230, 255);

        ResetRoundState(RoundNumber);

        while (IsRunning)
        {
            int turn = TurnNumber;
            if (_initializedRound != RoundNumber || turn < _lastProcessedTurn)
            {
                ResetRoundState(RoundNumber);
            }
            _lastProcessedTurn = turn;

            if (_lastSelfTurn != turn)
            {
                _prevSelfX = _lastSelfTurn < 0 ? X : _prevSelfX;
                _prevSelfY = _lastSelfTurn < 0 ? Y : _prevSelfY;
                _prevSelfDirRad = _lastSelfTurn < 0 ? Direction * Deg2Rad : _prevSelfDirRad;
                _prevSelfSpeed = _lastSelfTurn < 0 ? Speed : _prevSelfSpeed;
            }

            if (_level >= StrategyLevel.VGuns) UpdateOurVirtualWaves(turn);
            if (_level >= StrategyLevel.Mrm) PruneEnemyWaves(turn);

            EnemyTrack? target = SelectPrimaryTarget(turn);

            if (_level >= StrategyLevel.Focus) BroadcastIntel(turn);

            DoRadar(turn, target);
            DoMovement(turn, target);
            DoGunAndFire(turn, target);

            _prevSelfX = X;
            _prevSelfY = Y;
            _prevSelfDirRad = Direction * Deg2Rad;
            _prevSelfSpeed = Speed;
            _lastSelfTurn = turn;

            if (_hitWallCooldown > 0) _hitWallCooldown--;
            if (_hitBotCooldown > 0) _hitBotCooldown--;

            Go();
        }
    }

    public override void OnRoundStarted(RoundStartedEvent e)
    {
        ResetRoundState(e.RoundNumber);
    }

    private void ResetRoundState(int round)
    {
        _initializedRound = round;
        _lastProcessedTurn = -1;
        _lastBroadcastTurn = -1;
        _focusTargetId = -1;
        _moveSign = (_roleIndex % 2 == 0) ? 1.0 : -1.0;
        _nextFlipTurn = 16 + _roleIndex * 7;
        _radarSweepDir = (_roleIndex == 1) ? -1.0 : 1.0;
        _hitWallCooldown = 0;
        _hitBotCooldown = 0;
        _hasGoal = false;
        _goalSetTurn = -999;
        _newWaveArrived = false;
        _lastSelfTurn = -1;
        _lastVirtualWaveTurn = -999;

        _ourWaves.Clear();
        _enemyWaves.Clear();
        foreach (var en in _enemies.Values) en.ResetRoundState();
        foreach (var al in _allies.Values) al.ResetRoundState();
    }

    public override void OnScannedBot(ScannedBotEvent e)
    {
        int turn = TurnNumber;
        if (e.ScannedBotId == MyId) return;
        if (IsTeammate(e.ScannedBotId))
        {
            UpdateAlly(e.ScannedBotId, e.X, e.Y, e.Direction, e.Speed, e.Energy, turn);
            return;
        }
        UpdateEnemy(e.ScannedBotId, e.X, e.Y, e.Direction, e.Speed, e.Energy, turn, fromDirectScan: true);
    }

    public override void OnBulletHit(BulletHitBotEvent e)
    {
        if (IsTeammate(e.VictimId)) return;
        var en = GetOrCreateEnemy(e.VictimId);
        en.PendingHitDamage += e.Damage;
        en.PendingHitTurn = TurnNumber;

        if (_level >= StrategyLevel.Mrm && TeammateIds.Count > 0)
        {
            string msg = string.Create(CultureInfo.InvariantCulture, $"H|{e.VictimId}|{e.Damage:F2}|{TurnNumber}");
            BroadcastTeamMessage(msg);
        }
    }

    public override void OnHitByBullet(HitByBulletEvent e)
    {
        _moveSign = -_moveSign;
        _nextFlipTurn = TurnNumber + 9 + _rng.Next(9);
        _newWaveArrived = true;
    }

    public override void OnHitWall(HitWallEvent e)
    {
        if (_hitWallCooldown <= 0)
        {
            _moveSign = -_moveSign;
            _hitWallCooldown = 8;
            _hasGoal = false;
        }
    }

    public override void OnHitBot(HitBotEvent e)
    {
        if (!IsTeammate(e.VictimId))
        {
            var en = GetOrCreateEnemy(e.VictimId);
            en.PendingHitDamage += Constants.RamDamage;
            en.PendingHitTurn = TurnNumber;
        }
        if (_hitBotCooldown <= 0)
        {
            _moveSign = -_moveSign;
            _hitBotCooldown = 7;
            _hasGoal = false;
        }
    }

    public override void OnBotDeath(BotDeathEvent e)
    {
        if (_enemies.TryGetValue(e.VictimId, out var en)) en.Alive = false;
        if (_allies.TryGetValue(e.VictimId, out var al)) al.Alive = false;
        if (_focusTargetId == e.VictimId) _focusTargetId = -1;
    }

    public override void OnSkippedTurn(SkippedTurnEvent e)
    {
        Console.WriteLine($"NEON_SKIP turn={e.TurnNumber}");
    }

    public override void OnTeamMessage(TeamMessageEvent e)
    {
        if (_level < StrategyLevel.Focus || e.Message is not string s || s.Length < 4) return;
        var span = s.AsSpan();
        char kind = span[0];
        if (span[1] != '|') return;
        var body = span[2..];

        if (kind == 'A')
        {
            if (TryNextInt(ref body, out int id) && id != MyId
                && TryNextDouble(ref body, out double x)
                && TryNextDouble(ref body, out double y)
                && TryNextDouble(ref body, out double dir)
                && TryNextDouble(ref body, out double spd)
                && TryNextDouble(ref body, out double hp)
                && TryNextInt(ref body, out int t)
                && TryNextInt(ref body, out int voteId))
            {
                var ally = UpdateAlly(id, x, y, dir, spd, hp, t);
                if (t >= ally.VoteTurn)
                {
                    ally.VoteTargetId = voteId;
                    ally.VoteTurn = t;
                }
            }
        }
        else if (kind == 'E')
        {
            if (TryNextInt(ref body, out int id) && id != MyId && !IsTeammate(id)
                && TryNextDouble(ref body, out double x)
                && TryNextDouble(ref body, out double y)
                && TryNextDouble(ref body, out double dir)
                && TryNextDouble(ref body, out double spd)
                && TryNextDouble(ref body, out double hp)
                && TryNextInt(ref body, out int t))
            {
                UpdateEnemy(id, x, y, dir, spd, hp, t, fromDirectScan: false);
            }
        }
        else if (kind == 'H')
        {
            if (TryNextInt(ref body, out int id) && !IsTeammate(id)
                && TryNextDouble(ref body, out double dmg)
                && TryNextInt(ref body, out int t))
            {
                var en = GetOrCreateEnemy(id);
                en.PendingHitDamage += dmg;
                en.PendingHitTurn = t;
            }
        }
    }

    private static bool TryNextInt(ref ReadOnlySpan<char> span, out int value)
    {
        int idx = span.IndexOf('|');
        ReadOnlySpan<char> token;
        if (idx >= 0) { token = span[..idx]; span = span[(idx + 1)..]; }
        else { token = span; span = ReadOnlySpan<char>.Empty; }
        return int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryNextDouble(ref ReadOnlySpan<char> span, out double value)
    {
        int idx = span.IndexOf('|');
        ReadOnlySpan<char> token;
        if (idx >= 0) { token = span[..idx]; span = span[(idx + 1)..]; }
        else { token = span; span = ReadOnlySpan<char>.Empty; }
        return double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private void BroadcastIntel(int turn)
    {
        if (turn == _lastBroadcastTurn || TeammateIds.Count == 0) return;
        _lastBroadcastTurn = turn;

        string selfMsg = string.Create(
            CultureInfo.InvariantCulture,
            $"A|{MyId}|{X:F1}|{Y:F1}|{Direction:F1}|{Speed:F1}|{Energy:F1}|{turn}|{_focusTargetId}");
        BroadcastTeamMessage(selfMsg);

        EnemyTrack? freshest = null;
        foreach (var e in _enemies.Values)
        {
            if (!e.Alive) continue;
            if (turn - e.LastTurn <= 2 && (freshest == null || e.LastTurn > freshest.LastTurn))
                freshest = e;
        }
        if (freshest != null)
        {
            string enemyMsg = string.Create(
                CultureInfo.InvariantCulture,
                $"E|{freshest.Id}|{freshest.X:F1}|{freshest.Y:F1}|{freshest.Direction:F1}|{freshest.Speed:F1}|{freshest.Energy:F1}|{freshest.LastTurn}");
            BroadcastTeamMessage(enemyMsg);
        }
    }

    private EnemyTrack GetOrCreateEnemy(int id)
    {
        if (!_enemies.TryGetValue(id, out var en))
        {
            en = new EnemyTrack { Id = id };
            _enemies[id] = en;
        }
        return en;
    }

    private AllyTrack UpdateAlly(int id, double x, double y, double dir, double spd, double hp, int turn)
    {
        if (!_allies.TryGetValue(id, out var al))
        {
            al = new AllyTrack { Id = id };
            _allies[id] = al;
        }
        if (turn >= al.LastTurn)
        {
            al.X = x; al.Y = y; al.Direction = dir; al.Speed = spd; al.Energy = hp;
            al.LastTurn = turn;
            al.Alive = true;
        }
        return al;
    }

    private void UpdateEnemy(int id, double x, double y, double dir, double spd, double hp, int turn, bool fromDirectScan)
    {
        var en = GetOrCreateEnemy(id);
        if (turn <= en.LastTurn) return;

        int dt = turn - en.LastTurn;
        bool hadPrev = en.LastTurn >= 0 && dt > 0 && dt <= 6;

        if (hadPrev)
        {
            double dAngle = CalcDeltaAngle(dir, en.Direction);
            en.TurnRate = 0.6 * en.TurnRate + 0.4 * Math.Clamp(dAngle / dt, -Constants.MaxTurnRate, Constants.MaxTurnRate);

            double consumedHit = 0.0;
            if (turn - en.PendingHitTurn <= 4)
            {
                consumedHit = en.PendingHitDamage;
                en.PendingHitDamage = 0.0;
            }

            double adjustedDrop = (en.Energy - hp) - consumedHit;
            if (_level >= StrategyLevel.Mrm && adjustedDrop >= 0.09 && adjustedDrop <= 3.01 && !IsNearAnotherBot(en.X, en.Y, id))
            {
                SpawnEnemyWave(id, en.X, en.Y, en.LastTurn, adjustedDrop);
                if (fromDirectScan && DistanceTo(en.X, en.Y) < 420)
                {
                    _newWaveArrived = true;
                }
            }
        }
        else
        {
            en.TurnRate = 0.0;
        }

        double absBearing = Math.Atan2(y - Y, x - X);
        double latVel = spd * Math.Sin(dir * Deg2Rad - absBearing);
        if (Math.Abs(latVel) > 0.35) en.LatDir = latVel >= 0 ? 1.0 : -1.0;

        en.X = x; en.Y = y; en.Direction = dir; en.Speed = spd; en.Energy = hp;
        en.LastTurn = turn;
        en.Alive = true;
    }

    private bool IsNearAnotherBot(double ex, double ey, int excludeEnemyId)
    {
        if (DistanceTo(ex, ey) < 42.0) return true;
        foreach (var al in _allies.Values)
        {
            if (al.Alive && Dist(ex, ey, al.X, al.Y) < 42.0) return true;
        }
        foreach (var o in _enemies.Values)
        {
            if (o.Alive && o.Id != excludeEnemyId && Dist(ex, ey, o.X, o.Y) < 42.0) return true;
        }
        return false;
    }

    private void SpawnEnemyWave(int shooterId, double ox, double oy, int startTurn, double power)
    {
        if (_enemyWaves.Count >= MaxEnemyWaves) _enemyWaves.RemoveAt(0);
        _enemyWaves.Add(new EnemyWave
        {
            ShooterId = shooterId,
            Ox = ox,
            Oy = oy,
            StartTurn = startTurn,
            Power = power,
            Speed = CalcBulletSpeed(power),
            RefX = _prevSelfX,
            RefY = _prevSelfY,
            RefDirRad = _prevSelfDirRad,
            RefSpeed = _prevSelfSpeed
        });
    }

    private void PruneEnemyWaves(int turn)
    {
        for (int i = _enemyWaves.Count - 1; i >= 0; i--)
        {
            var w = _enemyWaves[i];
            double radius = (turn - w.StartTurn) * w.Speed;
            double myDist = DistanceTo(w.Ox, w.Oy);
            if (radius > myDist + 55.0 || turn - w.StartTurn > 110)
            {
                _enemyWaves.RemoveAt(i);
            }
        }
    }

    private void UpdateOurVirtualWaves(int turn)
    {
        for (int i = _ourWaves.Count - 1; i >= 0; i--)
        {
            var w = _ourWaves[i];
            if (!_enemies.TryGetValue(w.EnemyId, out var en) || !en.Alive || turn - w.StartTurn > 110)
            {
                _ourWaves.RemoveAt(i);
                continue;
            }
            if (turn - en.LastTurn > 5) continue;

            double distNow = Dist(w.Ox, w.Oy, en.X, en.Y);
            double waveDist = (turn - w.StartTurn) * w.Speed;
            if (waveDist + 10.0 < distNow) continue;

            double actual = Math.Atan2(en.Y - w.Oy, en.X - w.Ox);
            double halfHit = Math.Atan2(WallHalf, Math.Max(distNow, 18.0));

            UpdateOneGun(en, 0, w.G0, actual, halfHit);
            UpdateOneGun(en, 1, w.G1, actual, halfHit);
            UpdateOneGun(en, 2, w.G2, actual, halfHit);
            UpdateOneGun(en, 3, w.G3, actual, halfHit);
            UpdateOneGun(en, 4, w.G4, actual, halfHit);

            double offset = NormalizeRad(actual - w.BaseBearing);
            double gf = (offset * w.LatDir) / Math.Max(w.Mea, 0.15);
            en.UpdateGf(w.DistSeg, w.SpeedSeg, w.WallSeg, gf);

            _ourWaves.RemoveAt(i);
        }
    }

    private static void UpdateOneGun(EnemyTrack en, int idx, double predRad, double actualRad, double halfHit)
    {
        double hit = Math.Abs(NormalizeRad(actualRad - predRad)) <= halfHit ? 1.0 : 0.0;
        en.GunHits[idx] = en.GunHits[idx] * 0.94 + hit;
        en.GunTries[idx] = en.GunTries[idx] * 0.94 + 1.0;
    }

    private double ComputeTargetPriority(EnemyTrack e, int turn)
    {
        double dist = DistanceTo(e.X, e.Y);
        int age = turn - e.LastTurn;

        if (_level == StrategyLevel.Baseline)
        {
            return -dist - age * 8.0;
        }

        double score = (100.0 - e.Energy) * 2.1 - dist * 0.48 - age * 4.5;
        if (e.Energy <= 25.0) score += 140.0;
        if (e.Energy <= 12.0) score += 90.0;
        if (e.Id == _focusTargetId) score += 42.0;

        foreach (var al in _allies.Values)
        {
            if (al.Alive && al.VoteTargetId == e.Id && turn - al.VoteTurn <= 8)
            {
                score += 68.0;
            }
        }
        return score;
    }

    private EnemyTrack? SelectPrimaryTarget(int turn)
    {
        _candidateEnemies.Clear();
        foreach (var e in _enemies.Values)
        {
            if (!e.Alive) continue;
            if (turn - e.LastTurn > 40) continue;
            _candidateEnemies.Add(e);
        }
        if (_candidateEnemies.Count == 0)
        {
            _focusTargetId = -1;
            return null;
        }

        EnemyTrack best = _candidateEnemies[0];
        double bestScore = ComputeTargetPriority(best, turn);
        for (int i = 1; i < _candidateEnemies.Count; i++)
        {
            var e = _candidateEnemies[i];
            double s = ComputeTargetPriority(e, turn);
            if (s > bestScore + 0.01 || (Math.Abs(s - bestScore) <= 0.01 && e.Id < best.Id))
            {
                bestScore = s;
                best = e;
            }
        }

        _focusTargetId = best.Id;
        return best;
    }

    private void DoRadar(int turn, EnemyTrack? target)
    {
        if (_level < StrategyLevel.Radar)
        {
            int knownAlive = 0, stale = 0;
            foreach (var e in _enemies.Values)
            {
                if (!e.Alive) continue;
                knownAlive++;
                if (turn - e.LastTurn > 10) stale++;
            }
            if (target == null || knownAlive < EnemyCount || stale > 0)
            {
                SetTurnRadarLeft(Constants.MaxRadarTurnRate * _radarSweepDir);
                return;
            }
            double d = CalcDeltaAngle(DirectionTo(target.X, target.Y), RadarDirection);
            SetTurnRadarLeft(Math.Clamp(d + (d >= 0 ? 18 : -18), -Constants.MaxRadarTurnRate, Constants.MaxRadarTurnRate));
            return;
        }

        int aliveCount = 0;
        EnemyTrack? stalest = null;
        foreach (var e in _enemies.Values)
        {
            if (!e.Alive) continue;
            aliveCount++;
            if (stalest == null || e.LastTurn < stalest.LastTurn) stalest = e;
        }

        if (stalest == null || aliveCount < EnemyCount)
        {
            SetTurnRadarLeft(Constants.MaxRadarTurnRate * _radarSweepDir);
            return;
        }

        int age = turn - stalest.LastTurn;
        if (EnemyCount == 1)
        {
            double delta = CalcDeltaAngle(DirectionTo(stalest.X, stalest.Y), RadarDirection);
            _radarSweepDir = delta >= 0 ? 1.0 : -1.0;
            double over = delta >= 0 ? 16.0 : -16.0;
            SetTurnRadarLeft(Math.Clamp(delta + over, -Constants.MaxRadarTurnRate, Constants.MaxRadarTurnRate));
        }
        else if (age >= 2)
        {
            double delta = CalcDeltaAngle(DirectionTo(stalest.X, stalest.Y), RadarDirection);
            _radarSweepDir = delta >= 0 ? 1.0 : -1.0;
            SetTurnRadarLeft(Math.Clamp(delta * 1.35 + _radarSweepDir * 12.0, -Constants.MaxRadarTurnRate, Constants.MaxRadarTurnRate));
        }
        else
        {
            SetTurnRadarLeft(Constants.MaxRadarTurnRate * _radarSweepDir);
        }
    }

    private void DoMovement(int turn, EnemyTrack? target)
    {
        if (_level < StrategyLevel.Mrm)
        {
            DoLegacyMovement(turn, target);
            return;
        }

        bool needNewGoal = !_hasGoal
            || _newWaveArrived
            || turn - _goalSetTurn >= 8
            || Dist(X, Y, _goalX, _goalY) < 22.0;

        if (needNewGoal)
        {
            _newWaveArrived = false;
            PickBestMrmGoal(turn, target);
        }

        double desiredDir = DirectionTo(_goalX, _goalY);
        MoveTowardAngle(desiredDir);
    }

    private void PickBestMrmGoal(int turn, EnemyTrack? target)
    {
        double bestRisk = double.PositiveInfinity;
        double bestX = ArenaWidth * 0.5, bestY = ArenaHeight * 0.5;

        double stepDist = 104.0;
        double minX = 44.0, maxX = ArenaWidth - 44.0;
        double minY = 44.0, maxY = ArenaHeight - 44.0;

        int aliveEnemies = 0;
        foreach (var e in _enemies.Values) if (e.Alive) aliveEnemies++;
        int aliveAllies = 1;
        foreach (var al in _allies.Values) if (al.Alive) aliveAllies++;

        bool endgameAdvantage = _level >= StrategyLevel.Full && aliveAllies > aliveEnemies;
        double idealDist = endgameAdvantage ? 195.0 : (255.0 + _roleIndex * 22.0);

        for (int i = 0; i < 16; i++)
        {
            double ang = (i * (2.0 * Math.PI / 16.0)) + ((turn % 7) * 0.03);
            double px = Math.Clamp(X + Math.Cos(ang) * stepDist, minX, maxX);
            double py = Math.Clamp(Y + Math.Sin(ang) * stepDist, minY, maxY);

            double actualStep = Dist(X, Y, px, py);
            if (actualStep < 26.0) continue;

            double risk = 0.0;

            double wallDist = Math.Min(Math.Min(px, ArenaWidth - px), Math.Min(py, ArenaHeight - py));
            if (wallDist < 85.0)
            {
                double t = (85.0 - wallDist) / 85.0;
                risk += t * t * 9.5;
            }
            double cxDist = Math.Min(px, ArenaWidth - px);
            double cyDist = Math.Min(py, ArenaHeight - py);
            if (cxDist < 135.0 && cyDist < 135.0)
            {
                risk += 2.6;
            }

            foreach (var e in _enemies.Values)
            {
                if (!e.Alive || turn - e.LastTurn > 25) continue;
                double d = Math.Max(Dist(px, py, e.X, e.Y), 30.0);
                double eWeight = 0.55 + Math.Clamp(e.Energy / 100.0, 0.1, 1.0);
                risk += (eWeight * 65000.0) / (d * d);

                if (target != null && e.Id == target.Id)
                {
                    double diff = d - idealDist;
                    risk += (diff * diff) / 38000.0;

                    double toTargetAng = Math.Atan2(e.Y - Y, e.X - X);
                    double moveAng = Math.Atan2(py - Y, px - X);
                    double perpFactor = Math.Abs(Math.Cos(moveAng - toTargetAng));
                    risk += perpFactor * 1.15;
                }
            }

            foreach (var al in _allies.Values)
            {
                if (!al.Alive || turn - al.LastTurn > 18) continue;
                double d = Math.Max(Dist(px, py, al.X, al.Y), 25.0);
                if (d < 165.0)
                {
                    double t = (165.0 - d) / 165.0;
                    risk += t * t * 7.5 + 18000.0 / (d * d);
                }
            }

            for (int wi = 0; wi < _enemyWaves.Count; wi++)
            {
                var w = _enemyWaves[wi];
                double dCand = Dist(px, py, w.Ox, w.Oy);
                double waveNow = (turn - w.StartTurn) * w.Speed;
                if (dCand < waveNow - 18.0) continue;

                double ticksToHit = Math.Max(1.0, (dCand - waveNow) / w.Speed);
                double urgency = (1.6 + w.Power * 0.9) / (1.0 + ticksToHit * 0.09);

                double dHo = PointToRayDist(px, py, w.Ox, w.Oy, w.RefX, w.RefY);
                double refDist = Math.Max(Dist(w.Ox, w.Oy, w.RefX, w.RefY), 18.0);
                double tRef = refDist / w.Speed;
                double lx = Math.Clamp(w.RefX + Math.Cos(w.RefDirRad) * w.RefSpeed * tRef, WallHalf, ArenaWidth - WallHalf);
                double ly = Math.Clamp(w.RefY + Math.Sin(w.RefDirRad) * w.RefSpeed * tRef, WallHalf, ArenaHeight - WallHalf);
                double dLin = PointToRayDist(px, py, w.Ox, w.Oy, lx, ly);

                double threatHo = Math.Exp(-(dHo * dHo) / (34.0 * 34.0));
                double threatLin = Math.Exp(-(dLin * dLin) / (34.0 * 34.0));
                risk += urgency * (threatHo * 4.2 + threatLin * 3.8);
            }

            double moveDirDeg = Math.Atan2(py - Y, px - X) * Rad2Deg;
            double delta = Math.Abs(CalcDeltaAngle(moveDirDeg, Direction));
            if (delta > 90.0) delta = 180.0 - delta;
            risk += (delta / 90.0) * 0.75;

            if (risk < bestRisk)
            {
                bestRisk = risk;
                bestX = px;
                bestY = py;
            }
        }

        _goalX = bestX;
        _goalY = bestY;
        _goalSetTurn = turn;
        _hasGoal = true;
    }

    private void DoLegacyMovement(int turn, EnemyTrack? target)
    {
        if (turn >= _nextFlipTurn)
        {
            _moveSign = -_moveSign;
            _nextFlipTurn = turn + 20 + _rng.Next(18);
        }

        double fx = (ArenaWidth * 0.5 - X) * 0.002;
        double fy = (ArenaHeight * 0.5 - Y) * 0.002;

        double margin = 90.0;
        if (X < margin) fx += (margin - X) * 0.12;
        if (X > ArenaWidth - margin) fx -= (X - (ArenaWidth - margin)) * 0.12;
        if (Y < margin) fy += (margin - Y) * 0.12;
        if (Y > ArenaHeight - margin) fy -= (Y - (ArenaHeight - margin)) * 0.12;

        if (target != null)
        {
            double dx = X - target.X, dy = Y - target.Y;
            double d = Math.Sqrt(dx * dx + dy * dy) + 0.001;
            double ux = dx / d, uy = dy / d;
            double radial = (240.0 + _roleIndex * 25.0 - d) * 0.015;
            fx += ux * radial + (-uy * _moveSign) * 2.4;
            fy += uy * radial + (ux * _moveSign) * 2.4;
        }

        if (_level >= StrategyLevel.Focus)
        {
            foreach (var al in _allies.Values)
            {
                if (!al.Alive || turn - al.LastTurn > 15) continue;
                double dx = X - al.X, dy = Y - al.Y;
                double d2 = dx * dx + dy * dy;
                if (d2 > 1 && d2 < 220 * 220)
                {
                    double d = Math.Sqrt(d2);
                    double s = 900.0 / (d2 + 120.0);
                    fx += (dx / d) * s;
                    fy += (dy / d) * s;
                }
            }
        }

        double desired = Math.Atan2(fy, fx) * Rad2Deg;
        MoveTowardAngle(desired);
    }

    private void MoveTowardAngle(double desiredDirDeg)
    {
        double turnAngle = CalcDeltaAngle(desiredDirDeg, Direction);
        double speed = Constants.MaxSpeed;
        if (Math.Abs(turnAngle) > 90.0)
        {
            turnAngle = NormalizeRelativeAngle(turnAngle + 180.0);
            speed = -Constants.MaxSpeed;
        }
        SetTurnLeft(turnAngle);
        TargetSpeed = speed;
    }

    private void DoGunAndFire(int turn, EnemyTrack? primary)
    {
        if (primary == null)
        {
            SetTurnGunLeft(Constants.MaxGunTurnRate);
            return;
        }

        EnemyTrack activeTarget = primary;
        double dist = DistanceTo(activeTarget.X, activeTarget.Y);
        double power = ChooseFirepower(activeTarget, dist);
        double aimRad = ComputeAimAngle(activeTarget, turn, power, out int chosenGun, out double predX, out double predY, emitWave: true);

        if (_level >= StrategyLevel.Full && IsAllyBlockingShot(predX, predY, power, turn))
        {
            double bestAltScore = double.NegativeInfinity;
            for (int i = 0; i < _candidateEnemies.Count; i++)
            {
                var alt = _candidateEnemies[i];
                if (alt.Id == primary.Id) continue;
                double adist = DistanceTo(alt.X, alt.Y);
                double apwr = ChooseFirepower(alt, adist);
                double aRad = ComputeAimAngle(alt, turn, apwr, out int ag, out double ax, out double ay, emitWave: false);
                if (!IsAllyBlockingShot(ax, ay, apwr, turn))
                {
                    double score = ComputeTargetPriority(alt, turn);
                    if (score > bestAltScore)
                    {
                        bestAltScore = score;
                        activeTarget = alt;
                        dist = adist;
                        power = apwr;
                        aimRad = aRad;
                        chosenGun = ag;
                        predX = ax;
                        predY = ay;
                    }
                }
            }
        }

        double aimDeg = aimRad * Rad2Deg;
        double gunDelta = CalcDeltaAngle(aimDeg, GunDirection);
        SetTurnGunLeft(gunDelta);

        if (GunHeat > 0.0 || Energy <= 0.6) return;

        double aimTol = Math.Clamp(Math.Atan2(WallHalf, Math.Max(dist, 36.0)) * Rad2Deg, 2.2, 11.0);
        if (Math.Abs(gunDelta) <= aimTol && turn - activeTarget.LastTurn <= 10)
        {
            if (!IsAllyBlockingShot(predX, predY, power, turn))
            {
                SetFire(power);
            }
        }
    }

    private double ComputeAimAngle(EnemyTrack e, int turn, double power, out int chosenGun, out double predX, out double predY, bool emitWave)
    {
        double bulletSpeed = CalcBulletSpeed(power);
        int age = Math.Clamp(turn - e.LastTurn, 0, 8);

        double estX = e.X, estY = e.Y, estDirDeg = e.Direction;
        for (int s = 0; s < age; s++)
        {
            double r = estDirDeg * Deg2Rad;
            estX = Math.Clamp(estX + Math.Cos(r) * e.Speed, WallHalf, ArenaWidth - WallHalf);
            estY = Math.Clamp(estY + Math.Sin(r) * e.Speed, WallHalf, ArenaHeight - WallHalf);
        }

        double baseBearing = Math.Atan2(estY - Y, estX - X);

        double g0 = baseBearing;
        double g1 = PredictIterative(estX, estY, estDirDeg, e.Speed, 0.0, bulletSpeed, out double lx, out double ly);
        if (_level < StrategyLevel.VGuns)
        {
            chosenGun = 1;
            predX = lx;
            predY = ly;
            return g1;
        }

        double useTurnRate = Math.Abs(e.TurnRate) <= 10.2 ? e.TurnRate * 0.85 : 0.0;
        double g2 = PredictIterative(estX, estY, estDirDeg, e.Speed, useTurnRate, bulletSpeed, out double cx, out double cy);
        double linOffset = NormalizeRad(g1 - baseBearing);
        double g3 = baseBearing + linOffset * 0.55;

        double dist = Dist(X, Y, estX, estY);
        double latVel = e.Speed * Math.Sin(estDirDeg * Deg2Rad - baseBearing);
        double absLat = Math.Abs(latVel);
        int dSeg = dist < 180.0 ? 0 : dist < 360.0 ? 1 : 2;
        int sSeg = absLat < 2.2 ? 0 : absLat < 6.2 ? 1 : 2;
        int wSeg = IsWallCloseInDirection(estX, estY, baseBearing + e.LatDir * 0.65, 110.0) ? 1 : 0;
        double mea = Math.Asin(Math.Clamp(Constants.MaxSpeed / bulletSpeed, -1.0, 1.0));
        double g4 = baseBearing + e.PredictGfAngleOffset(dSeg, sSeg, wSeg, mea, e.LatDir);

        if (emitWave && turn - e.LastTurn <= 4 && turn - _lastVirtualWaveTurn >= 2 && dist < 760.0)
        {
            _lastVirtualWaveTurn = turn;
            if (_ourWaves.Count >= MaxOurWaves) _ourWaves.RemoveAt(0);
            _ourWaves.Add(new OurVirtualWave
            {
                EnemyId = e.Id,
                Ox = X,
                Oy = Y,
                StartTurn = turn,
                Speed = bulletSpeed,
                BaseBearing = baseBearing,
                Mea = mea,
                LatDir = e.LatDir,
                DistSeg = dSeg,
                SpeedSeg = sSeg,
                WallSeg = wSeg,
                G0 = g0,
                G1 = g1,
                G2 = g2,
                G3 = g3,
                G4 = g4
            });
        }

        chosenGun = e.GetBestGun();
        double chosenAngle = chosenGun switch
        {
            0 => g0,
            1 => g1,
            2 => g2,
            3 => g3,
            _ => g4
        };

        if (chosenGun == 1) { predX = lx; predY = ly; }
        else if (chosenGun == 2) { predX = cx; predY = cy; }
        else
        {
            predX = Math.Clamp(X + Math.Cos(chosenAngle) * dist, WallHalf, ArenaWidth - WallHalf);
            predY = Math.Clamp(Y + Math.Sin(chosenAngle) * dist, WallHalf, ArenaHeight - WallHalf);
        }
        return chosenAngle;
    }

    private double PredictIterative(double startX, double startY, double startDirDeg, double spd, double turnRateDeg, double bulletSpeed, out double px, out double py)
    {
        px = startX;
        py = startY;
        for (int iter = 0; iter < 12; iter++)
        {
            double d = Dist(X, Y, px, py);
            int steps = Math.Min((int)Math.Ceiling(d / bulletSpeed), 52);
            double sx = startX, sy = startY, sd = startDirDeg;
            for (int k = 0; k < steps; k++)
            {
                sd += turnRateDeg;
                double r = sd * Deg2Rad;
                sx += Math.Cos(r) * spd;
                sy += Math.Sin(r) * spd;
                if (sx < WallHalf || sx > ArenaWidth - WallHalf || sy < WallHalf || sy > ArenaHeight - WallHalf)
                {
                    sx = Math.Clamp(sx, WallHalf, ArenaWidth - WallHalf);
                    sy = Math.Clamp(sy, WallHalf, ArenaHeight - WallHalf);
                    break;
                }
            }
            px = sx;
            py = sy;
        }
        return Math.Atan2(py - Y, px - X);
    }

    private double ChooseFirepower(EnemyTrack e, double dist)
    {
        double power;
        if (dist < 135.0) power = 3.0;
        else if (dist < 250.0) power = 2.5;
        else if (dist < 380.0) power = 2.0;
        else if (dist < 520.0) power = 1.45;
        else power = 1.05;

        if (_level >= StrategyLevel.VGuns)
        {
            double hr = e.GetGunHitRate(e.GetBestGun(), out double tries);
            if (tries >= 5.0)
            {
                if (hr >= 0.36) power += 0.4;
                else if (hr < 0.14 && dist > 260.0) power -= 0.45;
            }
        }

        if (e.Energy <= 16.0)
        {
            double lethal = e.Energy <= 4.0
                ? (e.Energy / 4.0) + 0.08
                : ((e.Energy + 2.0) / 6.0) + 0.08;
            power = Math.Min(power, Math.Clamp(lethal, 0.15, 3.0));
        }

        if (Energy < 10.0)
        {
            bool finishShot = e.Energy <= 4.0 && dist < 280.0;
            if (!finishShot) power = Math.Min(power, Math.Max(0.15, Energy * 0.18));
        }
        else if (Energy < 22.0)
        {
            power = Math.Min(power, 1.6);
        }

        return Math.Clamp(power, Constants.MinFirepower, Constants.MaxFirepower);
    }

    private bool IsAllyBlockingShot(double targetX, double targetY, double power, int turn)
    {
        double ax = targetX - X;
        double ay = targetY - Y;
        double segLen2 = ax * ax + ay * ay;
        if (segLen2 < 1.0) return false;

        double bulletSpeed = CalcBulletSpeed(power);
        bool predictive = _level >= StrategyLevel.Full;

        foreach (var al in _allies.Values)
        {
            if (!al.Alive || turn - al.LastTurn > 8) continue;

            double checkX = al.X, checkY = al.Y;
            if (predictive)
            {
                double tApprox = Dist(X, Y, al.X, al.Y) / bulletSpeed;
                double r = al.Direction * Deg2Rad;
                checkX = Math.Clamp(al.X + Math.Cos(r) * al.Speed * tApprox, WallHalf, ArenaWidth - WallHalf);
                checkY = Math.Clamp(al.Y + Math.Sin(r) * al.Speed * tApprox, WallHalf, ArenaHeight - WallHalf);
            }

            double bx = checkX - X, by = checkY - Y;
            double proj = (bx * ax + by * ay) / segLen2;
            if (proj <= 0.03 || proj >= 0.97) continue;

            double cx = X + proj * ax, cy = Y + proj * ay;
            double d2 = (checkX - cx) * (checkX - cx) + (checkY - cy) * (checkY - cy);
            double threshold = predictive ? 25.5 : 34.0;
            if (d2 < threshold * threshold) return true;
        }
        return false;
    }

    private bool IsWallCloseInDirection(double x, double y, double angleRad, double lookahead)
    {
        double nx = x + Math.Cos(angleRad) * lookahead;
        double ny = y + Math.Sin(angleRad) * lookahead;
        return nx < WallHalf + 18 || nx > ArenaWidth - WallHalf - 18
            || ny < WallHalf + 18 || ny > ArenaHeight - WallHalf - 18;
    }

    private static double Dist(double x1, double y1, double x2, double y2)
        => Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));

    private static double PointToRayDist(double px, double py, double ox, double oy, double tx, double ty)
    {
        double dx = tx - ox, dy = ty - oy;
        double len2 = dx * dx + dy * dy;
        if (len2 < 1e-6) return Dist(px, py, ox, oy);
        double t = ((px - ox) * dx + (py - oy) * dy) / len2;
        if (t < 0.0) return Dist(px, py, ox, oy);
        double cx = ox + t * dx, cy = oy + t * dy;
        return Dist(px, py, cx, cy);
    }

    private static double NormalizeRad(double angle)
    {
        while (angle > Math.PI) angle -= 2.0 * Math.PI;
        while (angle < -Math.PI) angle += 2.0 * Math.PI;
        return angle;
    }
}
