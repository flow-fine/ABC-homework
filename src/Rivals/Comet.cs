using Robocode.TankRoyale.BotApi;
using Robocode.TankRoyale.BotApi.Events;
using static System.Math;

namespace Challengers;

public sealed record CometContact(int Id, double X, double Y, double Direction, double Speed, double Energy, int Turn);
public sealed record CometAlly(int Id, double X, double Y, int TargetId, int Turn);

// Gemini's practice team: agree on a weak target, then close in on different orbits.
public sealed class Comet : Bot
{
    private const double WallPad = 20;
    private sealed class Track
    {
        public int Id, Turn;
        public double X, Y, Direction, Speed, Energy, AvgTurnRate;
        public bool Local;
    }

    private readonly int seat;
    private readonly Dictionary<int, Track> tracks = new();
    private readonly Dictionary<int, CometAlly> allies = new();
    private readonly HashSet<int> deadIds = new();
    private bool radioSeen;
    private int moveSign, lastFlip, targetId, lastHitTurn, dodgeFlipTurn, lastAllyPing;

    public Comet(BotInfo info, int seat) : base(info) => this.seat = seat;

    public override void Run()
    {
        tracks.Clear(); allies.Clear(); deadIds.Clear();
        moveSign = seat % 2 == 0 ? 1 : -1;
        targetId = -1;
        lastFlip = lastHitTurn = dodgeFlipTurn = lastAllyPing = -100;
        radioSeen = false;
        AdjustRadarForGunTurn = AdjustRadarForBodyTurn = AdjustGunForBodyTurn = true;
        SetFireAssist(false);
        while (IsRunning)
        {
            if (TurnNumber - lastAllyPing >= 2)
            {
                lastAllyPing = TurnNumber;
                BroadcastTeamMessage(new CometAlly(MyId, X, Y, targetId, TurnNumber));
            }
            UpdateRadar();
            SelectTarget();
            AimAndFire();
            Move();
            Go();
        }
    }

    private void UpdateRadar()
    {
        if (EnemyCount == 1 && tracks.TryGetValue(targetId, out var sole) && TurnNumber - sole.Turn <= 2)
        {
            double bearing = RadarBearingTo(sole.X, sole.Y);
            double sweep = Abs(bearing) < 1 ? 22 : bearing + Sign(bearing) * 18;
            RadarTurnRate = Clamp(sweep, -45, 45);
        }
        else RadarTurnRate = 45;
    }

    private void SelectTarget()
    {
        Track? best = null;
        double bestScore = double.PositiveInfinity;
        foreach (var t in tracks.Values)
        {
            int age = TurnNumber - t.Turn;
            if (IsTeammate(t.Id) || age > 18) continue;
            double score = DistanceTo(t.X, t.Y) * .85 + t.Energy * 6.5 + age * 28;
            if (t.Energy < 35) score -= (35 - t.Energy) * 5.2;
            if (t.Energy < 16) score -= 110;
            foreach (var a in allies.Values)
                if (TurnNumber - a.Turn <= 10 && a.TargetId == t.Id) score -= 135;
            if (t.Id == targetId) score -= 85;
            if (t.Local) score -= 35;
            if (score < bestScore) { bestScore = score; best = t; }
        }
        targetId = best?.Id ?? -1;
    }

    private void AimAndFire()
    {
        GunTurnRate = 20;
        if (!tracks.TryGetValue(targetId, out var t)) return;
        int age = TurnNumber - t.Turn;
        if (age > 12) return;
        double range = DistanceTo(t.X, t.Y);
        double lateral = Abs(t.Speed * Sin(ToRad(t.Direction - DirectionTo(t.X, t.Y))));
        double power = range < 160 ? 3 : range < 280 ? 2.5 : range < 420 ? 2 : 1.45;
        if (t.Energy < 14) power = Min(power, Max(.6, t.Energy / 4 + .15));
        if (Energy < 22) power = Min(power, 1.4);
        if (Energy < 10) power = .55;
        if (lateral > 6.8 && range > 380) power = Min(power, 1.15);

        double speed = CalcBulletSpeed(power), ex = t.X, ey = t.Y;
        bool circular = Abs(t.AvgTurnRate) > .45 && Abs(t.Speed) > 1.5 && age <= 4;
        for (int i = 0; i < 4; i++)
        {
            double dt = age + DistanceTo(ex, ey) / speed;
            double turnRad = circular ? ToRad(Clamp(t.AvgTurnRate, -10, 10)) : 0;
            int steps = circular ? (int)Clamp(Ceiling(dt), 1, 60) : 1;
            double stepDt = dt / steps, dir = ToRad(t.Direction);
            ex = t.X; ey = t.Y;
            for (int s = 0; s < steps; s++)
            {
                dir += turnRad * stepDt;
                ex += Cos(dir) * t.Speed * stepDt;
                ey += Sin(dir) * t.Speed * stepDt;
                if (ex < WallPad || ex > ArenaWidth - WallPad || ey < WallPad || ey > ArenaHeight - WallPad)
                {
                    ex = Clamp(ex, WallPad, ArenaWidth - WallPad);
                    ey = Clamp(ey, WallPad, ArenaHeight - WallPad);
                    break;
                }
            }
        }
        double bearing = GunBearingTo(ex, ey);
        GunTurnRate = Clamp(bearing, -20, 20);
        if (Abs(bearing) < 1.6 && age <= 4 && GunHeat <= .0001 && SafeShot(ex, ey)) SetFire(power);
    }

    private bool SafeShot(double tx, double ty)
    {
        double vx = tx - X, vy = ty - Y, len2 = vx * vx + vy * vy;
        if (len2 < 1) return false;
        bool Blocks(double fx, double fy)
        {
            double u = ((fx - X) * vx + (fy - Y) * vy) / len2;
            return u > 0 && u < 1.05 && Hypot(fx - (X + u * vx), fy - (Y + u * vy)) < 44;
        }
        foreach (var a in allies.Values)
            if (TurnNumber - a.Turn <= 6 && Blocks(a.X, a.Y)) return false;
        foreach (var f in tracks.Values)
            if (IsTeammate(f.Id) && TurnNumber - f.Turn <= 6 && Blocks(f.X, f.Y)) return false;
        return true;
    }

    private void Move()
    {
        double desired;
        if (!tracks.TryGetValue(targetId, out var t) || TurnNumber - t.Turn > 18)
            desired = DirectionTo(ArenaWidth * .5, ArenaHeight * .5) + 75 + seat * 120;
        else
        {
            double d = DistanceTo(t.X, t.Y), radial = DirectionTo(t.X, t.Y);
            double approach = Clamp((d - (175 + seat * 26)) * .24, -46, 52);
            desired = NormalizeAbsoluteAngle(radial + moveSign * (90 - approach) + (seat - 1) * 4.5);
            bool flip = (d < 105 && TurnNumber - lastFlip > 10)
                     || ((TurnNumber + seat * 17) % 41 == 0 && TurnNumber - lastFlip > 16)
                     || ((TurnNumber - lastHitTurn <= 1 || TurnNumber - dodgeFlipTurn <= 1) && TurnNumber - lastFlip > 10);
            if (flip) { moveSign = -moveSign; lastFlip = TurnNumber; }
        }
        double repX = 0, repY = 0;
        foreach (var a in allies.Values)
        {
            if (TurnNumber - a.Turn > 6) continue;
            double dx = X - a.X, dy = Y - a.Y, dist = Hypot(dx, dy);
            if (dist > 1 && dist < 110)
            {
                double w = (110 - dist) / 110;
                repX += dx / dist * w; repY += dy / dist * w;
            }
        }
        if (Abs(repX) > .01 || Abs(repY) > .01)
            desired = Atan2(Sin(ToRad(desired)) + repY * .9, Cos(ToRad(desired)) + repX * .9) * 180 / PI;
        const double margin = 62, look = 120;
        for (int i = 0; i < 20; i++)
        {
            double nx = X + Cos(ToRad(desired)) * look, ny = Y + Sin(ToRad(desired)) * look;
            if (nx > margin && nx < ArenaWidth - margin && ny > margin && ny < ArenaHeight - margin) break;
            desired += moveSign * 9;
        }
        double turn = NormalizeRelativeAngle(desired - Direction);
        TargetSpeed = Abs(turn) > 95 ? -8 : 8;
        if (Abs(turn) > 95) turn = NormalizeRelativeAngle(turn + 180);
        TurnRate = Clamp(turn, -10, 10);
    }

    public override void OnScannedBot(ScannedBotEvent e)
    {
        if (deadIds.Contains(e.ScannedBotId)) return;
        var contact = new CometContact(e.ScannedBotId, e.X, e.Y, e.Direction, e.Speed, e.Energy, e.TurnNumber);
        UpdateTrack(contact, true);
        if (!IsTeammate(contact.Id)) BroadcastTeamMessage(contact);
    }

    public override void OnTeamMessage(TeamMessageEvent e)
    {
        if (!radioSeen) { radioSeen = true; Console.Error.WriteLine("RIVAL_RADIO"); }
        if (e.Message is CometContact m && !IsTeammate(m.Id) && !deadIds.Contains(m.Id)) UpdateTrack(m, false);
        else if (e.Message is CometAlly a && a.Id != MyId && !deadIds.Contains(a.Id) &&
                 (!allies.TryGetValue(a.Id, out var old) || a.Turn > old.Turn)) allies[a.Id] = a;
    }

    private void UpdateTrack(CometContact m, bool local)
    {
        if (!tracks.TryGetValue(m.Id, out var t)) tracks[m.Id] = t = new Track { Id = m.Id };
        else
        {
            if (m.Turn < t.Turn) return;
            if (m.Turn > t.Turn)
            {
                if (m.Id == targetId && t.Energy - m.Energy is >= .09 and <= 3.05) dodgeFlipTurn = TurnNumber;
                int dt = m.Turn - t.Turn;
                t.AvgTurnRate *= .5;
                if (dt <= 4) t.AvgTurnRate += NormalizeRelativeAngle(m.Direction - t.Direction) / dt * .5;
            }
        }
        t.X = m.X; t.Y = m.Y; t.Direction = m.Direction; t.Speed = m.Speed;
        t.Energy = m.Energy; t.Turn = m.Turn; t.Local = local;
    }

    public override void OnHitByBullet(HitByBulletEvent e) => lastHitTurn = TurnNumber;
    public override void OnSkippedTurn(SkippedTurnEvent e) => Console.Error.WriteLine("RIVAL_SKIP");

    public override void OnBotDeath(BotDeathEvent e)
    {
        deadIds.Add(e.VictimId);
        tracks.Remove(e.VictimId);
        allies.Remove(e.VictimId);
        if (targetId == e.VictimId) targetId = -1;
    }

    private static double Hypot(double x, double y) => Sqrt(x * x + y * y);
    private static double ToRad(double deg) => deg * PI / 180;
}
