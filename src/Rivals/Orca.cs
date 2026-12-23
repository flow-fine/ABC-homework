using System;
using System.Collections.Generic;
using Robocode.TankRoyale.BotApi;
using Robocode.TankRoyale.BotApi.Events;
using static System.Math;

namespace Challengers;

public sealed record OrcaContact(
    int Seat, int Id, double X, double Y, double Direction,
    double Speed, double Energy, int Turn);

public sealed class Orca : Bot
{
    private sealed class Track
    {
        public int Id;
        public double X, Y, Direction, Speed, Energy;
        public int Turn;
        public bool Local;
    }

    private readonly int seat;
    private readonly Dictionary<int, Track> tracks = new();
    private bool radioSeen;
    private int moveSign = 1;
    private int lastFlip = -100;
    private int targetId = -1;

    public Orca(BotInfo info, int seat) : base(info)
    {
        this.seat = seat;
    }

    public override void Run()
    {
        AdjustRadarForGunTurn = true;
        AdjustRadarForBodyTurn = true;
        AdjustGunForBodyTurn = true;
        SetFireAssist(false);

        while (IsRunning)
        {
            RadarTurnRate = 45;
            SelectTarget();
            AimAndFire();
            Move();
            Go();
        }
    }

    private void SelectTarget()
    {
        Track? best = null;
        double bestScore = double.PositiveInfinity;
        foreach (Track t in tracks.Values)
        {
            int age = TurnNumber - t.Turn;
            if (age > 16 || IsTeammate(t.Id)) continue;
            double d = DistanceTo(t.X, t.Y);
            double score = d + 5.5 * t.Energy + 34 * age;
            if (t.Id == targetId) score -= 90;
            if (t.Local) score -= 45;
            if (score < bestScore)
            {
                bestScore = score;
                best = t;
            }
        }
        targetId = best?.Id ?? -1;
    }

    private void AimAndFire()
    {
        GunTurnRate = 20;
        if (!tracks.TryGetValue(targetId, out Track? t)) return;

        int age = TurnNumber - t.Turn;
        if (age > 12) return;
        double ex = t.X + Cos(ToRadians(t.Direction)) * t.Speed * age;
        double ey = t.Y + Sin(ToRadians(t.Direction)) * t.Speed * age;
        double range = DistanceTo(ex, ey);
        double lateral = Abs(t.Speed * Sin(ToRadians(t.Direction - DirectionTo(ex, ey))));
        double power = range < 150 ? 2.8 : range < 330 ? 2.15 : 1.35;
        if (t.Energy < 12) power = Min(power, Max(.7, t.Energy / 4));
        if (Energy < 20) power = Min(power, 1.35);
        if (Energy < 9) power = .65;
        if (lateral > 6.5 && range > 350) power = Min(power, 1.05);
        power = Clamp(power, .1, 3);

        double bulletSpeed = CalcBulletSpeed(power);
        for (int i = 0; i < 4; i++)
        {
            double flight = DistanceTo(ex, ey) / bulletSpeed;
            double dt = age + flight;
            ex = t.X + Cos(ToRadians(t.Direction)) * t.Speed * dt;
            ey = t.Y + Sin(ToRadians(t.Direction)) * t.Speed * dt;
            ex = Clamp(ex, 20, 780);
            ey = Clamp(ey, 20, 580);
        }

        double bearing = GunBearingTo(ex, ey);
        GunTurnRate = Clamp(bearing, -20, 20);
        if (Abs(bearing) < Max(1.4, 11 / Max(80, range)) && age <= 3 && SafeShot(ex, ey))
            SetFire(power);
    }

    private bool SafeShot(double tx, double ty)
    {
        double vx = tx - X, vy = ty - Y;
        double len2 = vx * vx + vy * vy;
        if (len2 < 1) return false;
        foreach (Track f in tracks.Values)
        {
            if (!IsTeammate(f.Id) || TurnNumber - f.Turn > 5) continue;
            double u = ((f.X - X) * vx + (f.Y - Y) * vy) / len2;
            if (u <= 0 || u >= 1) continue;
            double px = X + u * vx, py = Y + u * vy;
            if (Hypot(f.X - px, f.Y - py) < 42) return false;
        }
        return true;
    }

    private void Move()
    {
        Track? t = tracks.TryGetValue(targetId, out Track? found) ? found : null;
        double desired;
        if (t is null || TurnNumber - t.Turn > 16)
        {
            desired = DirectionTo(400, 300) + 90 + seat * 120;
        }
        else
        {
            double d = DistanceTo(t.X, t.Y);
            double radial = DirectionTo(t.X, t.Y);
            double ideal = 245 + seat * 38;
            double correction = Clamp((d - ideal) * .16, -38, 38);
            desired = radial + moveSign * (90 - correction);

            if (d < 115 && TurnNumber - lastFlip > 12)
            {
                moveSign = -moveSign;
                lastFlip = TurnNumber;
            }
            if ((TurnNumber + seat * 13) % 53 == 0 && TurnNumber - lastFlip > 18)
            {
                moveSign = -moveSign;
                lastFlip = TurnNumber;
            }
        }

        const double margin = 72;
        double look = 115;
        for (int i = 0; i < 18; i++)
        {
            double nx = X + Cos(ToRadians(desired)) * look;
            double ny = Y + Sin(ToRadians(desired)) * look;
            if (nx > margin && nx < 800 - margin && ny > margin && ny < 600 - margin) break;
            desired += moveSign * 8;
        }

        double turn = NormalizeRelativeAngle(desired - Direction);
        if (Abs(turn) > 95)
        {
            turn = NormalizeRelativeAngle(turn + 180);
            TargetSpeed = -8;
        }
        else TargetSpeed = 8;
        TurnRate = Clamp(turn, -10, 10);
    }

    public override void OnScannedBot(ScannedBotEvent e)
    {
        bool mate = IsTeammate(e.ScannedBotId);
        tracks[e.ScannedBotId] = new Track
        {
            Id = e.ScannedBotId, X = e.X, Y = e.Y, Direction = e.Direction,
            Speed = e.Speed, Energy = e.Energy, Turn = e.TurnNumber, Local = true
        };
        if (!mate)
        {
            BroadcastTeamMessage(new OrcaContact(
                seat, e.ScannedBotId, e.X, e.Y, e.Direction,
                e.Speed, e.Energy, e.TurnNumber));
        }
    }

    public override void OnTeamMessage(TeamMessageEvent e)
    {
        if (!radioSeen)
        {
            radioSeen = true;
            Console.Error.WriteLine("RIVAL_RADIO");
        }
        if (e.Message is not OrcaContact m || IsTeammate(m.Id)) return;
        if (!tracks.TryGetValue(m.Id, out Track? old) || m.Turn > old.Turn)
        {
            tracks[m.Id] = new Track
            {
                Id = m.Id, X = m.X, Y = m.Y, Direction = m.Direction,
                Speed = m.Speed, Energy = m.Energy, Turn = m.Turn, Local = false
            };
        }
    }

    public override void OnSkippedTurn(SkippedTurnEvent e)
    {
        Console.Error.WriteLine("RIVAL_SKIP");
    }

    private static double Clamp(double v, double lo, double hi) => Max(lo, Min(hi, v));
    private static double Hypot(double x, double y) => Sqrt(x * x + y * y);
    private static double ToRadians(double degrees) => degrees * PI / 180.0;
}
