using System.Globalization;
using Robocode.TankRoyale.BotApi;
using Robocode.TankRoyale.BotApi.Events;
using Robocode.TankRoyale.BotApi.Graphics;

namespace SparBots;

enum SparStyle { Brawler, Strafer, Sniper, Vanguard }

sealed class TrackedBot
{
    public int Id;
    public bool Alive = true;
    public double X, Y, Dir, Speed, Energy = 100.0;
    public double TurnRate;
    public int LastTurn = -999;
    public int VoteId = -1;
    public int VoteTurn = -999;
}

public sealed class SparBot : Bot
{
    const double D2R = Math.PI / 180.0;
    const double R2D = 180.0 / Math.PI;
    const double Half = 18.0;

    readonly SparStyle _style;
    readonly int _slot;
    readonly Random _rng;
    readonly Dictionary<int, TrackedBot> _enemies = new(8);
    readonly Dictionary<int, TrackedBot> _allies = new(4);

    double _orbitDir = 1.0;
    int _nextFlip = 18;
    double _radarDir = 1.0;
    int _focusId = -1;
    int _lastMsgTurn = -1;
    int _dodgeBurstTurn = -999;

    public SparBot(int slot, string style, BotInfo info) : base(info)
    {
        _slot = slot;
        _style = style.ToLowerInvariant() switch
        {
            "brawler" => SparStyle.Brawler,
            "strafer" => SparStyle.Strafer,
            "sniper"  => SparStyle.Sniper,
            _         => SparStyle.Vanguard
        };
        _rng = new Random(7001 + slot * 97 + (int)_style * 31);
        _orbitDir = (slot % 2 == 0) ? 1.0 : -1.0;
    }

    public static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string name = args.Length > 0 ? args[0] : "Spar-A";
        string style = args.Length > 1 ? args[1] : "brawler";
        int slot = name.EndsWith("B", StringComparison.OrdinalIgnoreCase) ? 1
                 : name.EndsWith("C", StringComparison.OrdinalIgnoreCase) ? 2 : 0;

        var b = BotInfo.Builder()
            .SetName(name).SetVersion("1.0").AddAuthor("HeliumLab")
            .SetDescription("Internal sparring opponent")
            .SetPlatform(".NET 8").SetProgrammingLang("C#").AddGameType("classic");

        var pos = ParsePos(Environment.GetEnvironmentVariable("HELIUM_START_POS"));
        if (pos != null) b.SetInitialPosition(pos);

        new SparBot(slot, style, b.Build()).Start();
    }

    static InitialPosition? ParsePos(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var p = raw.Split(',');
        if (p.Length != 3) return null;
        if (double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
         && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y)
         && double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
            return InitialPosition.FromString($"{x},{y},{d}");
        return null;
    }

    public override void Run()
    {
        AdjustGunForBodyTurn = true;
        AdjustRadarForBodyTurn = true;
        AdjustRadarForGunTurn = true;
        BodyColor = _style switch
        {
            SparStyle.Brawler => Color.FromRgb(180, 45, 45),
            SparStyle.Strafer => Color.FromRgb(210, 140, 20),
            SparStyle.Sniper  => Color.FromRgb(120, 60, 180),
            _                 => Color.FromRgb(40, 145, 90)
        };

        while (IsRunning)
        {
            int turn = TurnNumber;
            var target = PickTarget(turn);
            if (_style is SparStyle.Sniper or SparStyle.Vanguard) ShareIntel(turn);
            RunRadar(turn, target);
            RunMove(turn, target);
            RunGun(turn, target);
            Go();
        }
    }

    public override void OnScannedBot(ScannedBotEvent e)
    {
        if (e.ScannedBotId == MyId) return;
        int turn = TurnNumber;
        if (IsTeammate(e.ScannedBotId))
        {
            Upsert(_allies, e.ScannedBotId, e.X, e.Y, e.Direction, e.Speed, e.Energy, turn, false);
            return;
        }
        Upsert(_enemies, e.ScannedBotId, e.X, e.Y, e.Direction, e.Speed, e.Energy, turn, true);
    }

    public override void OnBotDeath(BotDeathEvent e)
    {
        if (_enemies.TryGetValue(e.VictimId, out var en)) en.Alive = false;
        if (_allies.TryGetValue(e.VictimId, out var al)) al.Alive = false;
        if (_focusId == e.VictimId) _focusId = -1;
    }

    public override void OnHitWall(HitWallEvent e) => _orbitDir = -_orbitDir;
    public override void OnHitBot(HitBotEvent e) => _orbitDir = -_orbitDir;
    public override void OnHitByBullet(HitByBulletEvent e)
    {
        _orbitDir = -_orbitDir;
        _nextFlip = TurnNumber + (_style == SparStyle.Strafer ? 7 : 12);
    }
    public override void OnSkippedTurn(SkippedTurnEvent e) => Console.WriteLine($"SPAR_SKIP t={e.TurnNumber}");

    public override void OnTeamMessage(TeamMessageEvent e)
    {
        if (e.Message is not string s || s.Length < 4 || s[1] != '|') return;
        var p = s.Split('|');
        if (p[0] == "A" && p.Length >= 8)
        {
            int id = int.Parse(p[1], CultureInfo.InvariantCulture);
            if (id == MyId) return;
            var al = Upsert(_allies, id,
                double.Parse(p[2], CultureInfo.InvariantCulture),
                double.Parse(p[3], CultureInfo.InvariantCulture),
                double.Parse(p[4], CultureInfo.InvariantCulture),
                double.Parse(p[5], CultureInfo.InvariantCulture),
                double.Parse(p[6], CultureInfo.InvariantCulture),
                int.Parse(p[7], CultureInfo.InvariantCulture), false);
            if (p.Length >= 9) { al.VoteId = int.Parse(p[8], CultureInfo.InvariantCulture); al.VoteTurn = al.LastTurn; }
        }
        else if (p[0] == "E" && p.Length >= 8)
        {
            int id = int.Parse(p[1], CultureInfo.InvariantCulture);
            if (id == MyId || IsTeammate(id)) return;
            Upsert(_enemies, id,
                double.Parse(p[2], CultureInfo.InvariantCulture),
                double.Parse(p[3], CultureInfo.InvariantCulture),
                double.Parse(p[4], CultureInfo.InvariantCulture),
                double.Parse(p[5], CultureInfo.InvariantCulture),
                double.Parse(p[6], CultureInfo.InvariantCulture),
                int.Parse(p[7], CultureInfo.InvariantCulture), false);
        }
    }

    TrackedBot Upsert(Dictionary<int, TrackedBot> map, int id, double x, double y, double dir, double spd, double hp, int turn, bool detectWave)
    {
        if (!map.TryGetValue(id, out var b)) { b = new TrackedBot { Id = id }; map[id] = b; }
        if (turn > b.LastTurn)
        {
            int dt = turn - b.LastTurn;
            if (b.LastTurn >= 0 && dt > 0 && dt <= 5)
            {
                b.TurnRate = 0.5 * b.TurnRate + 0.5 * Math.Clamp(CalcDeltaAngle(dir, b.Dir) / dt, -10.0, 10.0);
                double drop = b.Energy - hp;
                if (detectWave && _style == SparStyle.Vanguard && drop >= 0.1 && drop <= 3.01 && DistanceTo(x, y) < 520)
                {
                    _dodgeBurstTurn = turn + 4;
                    if (_rng.NextDouble() < 0.65) _orbitDir = -_orbitDir;
                }
            }
            b.X = x; b.Y = y; b.Dir = dir; b.Speed = spd; b.Energy = hp;
            b.LastTurn = turn; b.Alive = true;
        }
        return b;
    }

    void ShareIntel(int turn)
    {
        if (turn == _lastMsgTurn || TeammateIds.Count == 0) return;
        _lastMsgTurn = turn;
        BroadcastTeamMessage(string.Create(CultureInfo.InvariantCulture, $"A|{MyId}|{X:F1}|{Y:F1}|{Direction:F1}|{Speed:F1}|{Energy:F1}|{turn}|{_focusId}"));
        TrackedBot? best = null;
        foreach (var e in _enemies.Values)
            if (e.Alive && turn - e.LastTurn <= 2 && (best == null || e.LastTurn > best.LastTurn)) best = e;
        if (best != null)
            BroadcastTeamMessage(string.Create(CultureInfo.InvariantCulture, $"E|{best.Id}|{best.X:F1}|{best.Y:F1}|{best.Dir:F1}|{best.Speed:F1}|{best.Energy:F1}|{best.LastTurn}"));
    }

    TrackedBot? PickTarget(int turn)
    {
        TrackedBot? best = null;
        double bestScore = double.NegativeInfinity;
        foreach (var e in _enemies.Values)
        {
            if (!e.Alive || turn - e.LastTurn > 35) continue;
            double d = DistanceTo(e.X, e.Y);
            double s = _style switch
            {
                SparStyle.Brawler => -d,
                SparStyle.Strafer => -d * 0.8 + (100.0 - e.Energy) * 0.9,
                SparStyle.Sniper  => (100.0 - e.Energy) * 2.5 - d * 0.35 + (e.Id == _focusId ? 40 : 0),
                _ => (100.0 - e.Energy) * 1.7 - d * 0.55 + (e.Energy < 22 ? 95 : 0) + (e.Id == _focusId ? 35 : 0)
            };
            if (_style is SparStyle.Sniper or SparStyle.Vanguard)
                foreach (var al in _allies.Values)
                    if (al.Alive && al.VoteId == e.Id && turn - al.VoteTurn <= 8) s += 55.0;
            if (s > bestScore) { bestScore = s; best = e; }
        }
        _focusId = best?.Id ?? -1;
        return best;
    }

    void RunRadar(int turn, TrackedBot? target)
    {
        int known = 0;
        TrackedBot? oldest = null;
        foreach (var e in _enemies.Values)
        {
            if (!e.Alive) continue;
            known++;
            if (oldest == null || e.LastTurn < oldest.LastTurn) oldest = e;
        }
        if (target == null || known < EnemyCount)
        {
            SetTurnRadarLeft(Constants.MaxRadarTurnRate * _radarDir);
            return;
        }
        var aim = (oldest != null && turn - oldest.LastTurn > 8) ? oldest : target;
        double d = CalcDeltaAngle(DirectionTo(aim.X, aim.Y), RadarDirection);
        _radarDir = d >= 0 ? 1.0 : -1.0;
        SetTurnRadarLeft(Math.Clamp(d + _radarDir * 16.0, -45.0, 45.0));
    }

    void RunMove(int turn, TrackedBot? target)
    {
        if (turn >= _nextFlip)
        {
            _orbitDir = -_orbitDir;
            _nextFlip = turn + _style switch
            {
                SparStyle.Brawler => 26 + _rng.Next(15),
                SparStyle.Strafer => 8 + _rng.Next(8),
                SparStyle.Sniper  => 18 + _rng.Next(14),
                _                 => 12 + _rng.Next(12)
            };
        }

        double scale = Math.Min(ArenaWidth, ArenaHeight) / 600.0;
        double idealDist = _style switch
        {
            SparStyle.Brawler => 115.0 * scale,
            SparStyle.Strafer => 380.0 * scale,
            SparStyle.Sniper  => 320.0 * scale,
            _                 => (250.0 + _slot * 35.0) * scale
        };

        double fx = (ArenaWidth * 0.5 - X) * 0.0025;
        double fy = (ArenaHeight * 0.5 - Y) * 0.0025;
        double wallPad = 95.0 * Math.Clamp(scale, 1.0, 1.35);
        if (X < wallPad) fx += (wallPad - X) * 0.14;
        if (X > ArenaWidth - wallPad) fx -= (X - (ArenaWidth - wallPad)) * 0.14;
        if (Y < wallPad) fy += (wallPad - Y) * 0.14;
        if (Y > ArenaHeight - wallPad) fy -= (Y - (ArenaHeight - wallPad)) * 0.14;

        if (target != null)
        {
            double dx = X - target.X, dy = Y - target.Y;
            double d = Math.Sqrt(dx * dx + dy * dy) + 1e-4;
            double ux = dx / d, uy = dy / d;
            double radial = (idealDist - d) * (_style == SparStyle.Brawler ? 0.025 : 0.014);
            double tang = _style == SparStyle.Brawler ? 1.4 : (_style == SparStyle.Strafer ? 3.2 : 2.5);
            fx += ux * radial + (-uy * _orbitDir) * tang;
            fy += uy * radial + (ux * _orbitDir) * tang;
        }

        foreach (var al in _allies.Values)
        {
            if (!al.Alive || turn - al.LastTurn > 15) continue;
            double dx = X - al.X, dy = Y - al.Y;
            double d2 = dx * dx + dy * dy;
            double sep = 190.0 * scale;
            if (d2 > 1 && d2 < sep * sep)
            {
                double d = Math.Sqrt(d2);
                double w = 1400.0 / (d2 + 100.0);
                fx += (dx / d) * w;
                fy += (dy / d) * w;
            }
        }

        double des = Math.Atan2(fy, fx) * R2D;
        double turnAng = CalcDeltaAngle(des, Direction);
        double spd = (turn <= _dodgeBurstTurn || _style != SparStyle.Strafer) ? 8.0 : (6.5 + _rng.NextDouble() * 1.5);
        if (Math.Abs(turnAng) > 90.0)
        {
            turnAng = NormalizeRelativeAngle(turnAng + 180.0);
            spd = -spd;
        }
        SetTurnLeft(turnAng);
        TargetSpeed = spd;
    }

    void RunGun(int turn, TrackedBot? target)
    {
        if (target == null) { SetTurnGunLeft(20.0); return; }
        double dist = DistanceTo(target.X, target.Y);
        double pwr = _style switch
        {
            SparStyle.Brawler => dist < 240 ? 3.0 : 2.1,
            SparStyle.Strafer => dist < 200 ? 2.4 : (dist < 420 ? 1.6 : 1.1),
            SparStyle.Sniper  => dist < 220 ? 2.8 : (dist < 450 ? 2.1 : 1.5),
            _                 => dist < 170 ? 2.9 : (dist < 330 ? 2.2 : (dist < 520 ? 1.6 : 1.15))
        };
        if (target.Energy < 12.0) pwr = Math.Min(pwr, Math.Clamp((target.Energy + 2.0) / 6.0 + 0.1, 0.2, 3.0));
        if (Energy < 12.0) pwr = Math.Min(pwr, Math.Max(0.2, Energy * 0.2));
        pwr = Math.Clamp(pwr, 0.1, 3.0);

        double bSpd = CalcBulletSpeed(pwr);
        double tr = (_style is SparStyle.Sniper or SparStyle.Vanguard) ? target.TurnRate * 0.7 : 0.0;
        double px = target.X, py = target.Y;
        for (int it = 0; it < 8; it++)
        {
            int steps = Math.Min((int)Math.Ceiling(Math.Sqrt((px - X) * (px - X) + (py - Y) * (py - Y)) / bSpd), 55);
            double sx = target.X, sy = target.Y, sd = target.Dir;
            for (int k = 0; k < steps; k++)
            {
                sd += tr;
                sx = Math.Clamp(sx + Math.Cos(sd * D2R) * target.Speed, Half, ArenaWidth - Half);
                sy = Math.Clamp(sy + Math.Sin(sd * D2R) * target.Speed, Half, ArenaHeight - Half);
            }
            px = sx; py = sy;
        }
        if (_style == SparStyle.Vanguard && dist > 340)
        {
            double baseB = Math.Atan2(target.Y - Y, target.X - X);
            double linB = Math.Atan2(py - Y, px - X);
            double diff = linB - baseB;
            while (diff > Math.PI) diff -= 2 * Math.PI;
            while (diff < -Math.PI) diff += 2 * Math.PI;
            double blend = baseB + diff * 0.72;
            px = X + Math.Cos(blend) * dist;
            py = Y + Math.Sin(blend) * dist;
        }

        double aimDeg = Math.Atan2(py - Y, px - X) * R2D;
        double delta = CalcDeltaAngle(aimDeg, GunDirection);
        SetTurnGunLeft(delta);
        if (GunHeat <= 0.0 && Energy > 0.5 && Math.Abs(delta) <= Math.Clamp(Math.Atan2(Half, Math.Max(dist, 30)) * R2D, 2.5, 10.0))
        {
            if (!AllyInLine(px, py, turn)) SetFire(pwr);
        }
    }

    bool AllyInLine(double tx, double ty, int turn)
    {
        double ax = tx - X, ay = ty - Y, len2 = ax * ax + ay * ay;
        if (len2 < 1) return false;
        foreach (var al in _allies.Values)
        {
            if (!al.Alive || turn - al.LastTurn > 8) continue;
            double proj = ((al.X - X) * ax + (al.Y - Y) * ay) / len2;
            if (proj <= 0.04 || proj >= 0.96) continue;
            double cx = X + proj * ax, cy = Y + proj * ay;
            if ((al.X - cx) * (al.X - cx) + (al.Y - cy) * (al.Y - cy) < 28.0 * 28.0) return true;
        }
        return false;
    }
}
