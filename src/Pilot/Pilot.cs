using Robocode.TankRoyale.BotApi;
using Robocode.TankRoyale.BotApi.Events;
using Robocode.TankRoyale.BotApi.Graphics;
using static System.Math;

namespace ABC;

// Every process has its own state. Only the official team channel carries sightings.
public sealed record Track(int Id, int Turn, double X, double Y, double Heading, double Speed, double Energy);
public sealed record Radio(Track Friend, Track? Enemy);

public sealed class Pilot : Bot
{
    private readonly Dictionary<int, Track> targets = new(), friends = new();
    private readonly HashSet<int> dead = new();
    private readonly string tactic;
    private readonly int seat;
    private const double Rad = PI / 180;
    private int orbit, targetId, lastFlip;
    private int nextFlip, cycle;
    private Track? latest;

    private Pilot(string name, string mode, InitialPosition? position)
        : base(new BotInfo(name, "1.0", ["ABC"], "ABC Tank Royale", null, [],
            new HashSet<string> { "classic", "melee", "custom" }, ".NET 8", "C#", position))
    {
        tactic = mode;
        seat = name[^1] - 'A';
    }

    public static void Main(string[] args)
    {
        var name = args.ElementAtOrDefault(0) ?? "ABC-A";
        var mode = args.ElementAtOrDefault(1) ?? "weave";
        var start = Environment.GetEnvironmentVariable("ABC_PRACTICE_POSITION");
        new Pilot(name, mode, start == null ? null : InitialPosition.FromString(start)).Start();
    }

    public override void Run()
    {
        targets.Clear(); friends.Clear(); dead.Clear(); latest = null;
        nextFlip = 12 + 5 * seat; cycle = 0;
        targetId = -1; lastFlip = 0; orbit = seat == 1 ? -1 : 1;
        AdjustRadarForGunTurn = AdjustRadarForBodyTurn = AdjustGunForBodyTurn = true;
        SetFireAssist(false);
        bool spar = tactic is "spar" or "rush";
        BodyColor = spar ? Color.FromRgb(218, 94, 38) : Color.FromRgb(8, 154, 152);
        TurretColor = spar ? Color.FromRgb(255, 193, 100) : Color.FromRgb(115, 246, 223);
        BulletColor = RadarColor = TurretColor;
        while (IsRunning)
        {
            RadarTurnRate = seat == 1 ? -45 : 45;
            if (!spar && TeammateIds.Count != 0 && (TurnNumber + seat) % 3 == 0)
            {
                BroadcastTeamMessage(new Radio(new Track(MyId, TurnNumber, X, Y, Direction, Speed, Energy), latest));
                latest = null;
            }
            var target = SelectEnemy();
            if (target != null)
            {
                targetId = target.Id;
                Aim(target, tactic == "spar");
            }
            else GunTurnRate = 15;
            Move(target);
            Go();
        }
    }

    public override void OnScannedBot(ScannedBotEvent e)
    {
        var t = new Track(e.ScannedBotId, e.TurnNumber, e.X, e.Y, e.Direction, e.Speed, e.Energy);
        if (IsTeammate(t.Id)) Remember(friends, t);
        else { Remember(targets, t); latest = t; }
    }

    private bool received;
    public override void OnSkippedTurn(SkippedTurnEvent e) => Console.Error.WriteLine("ABC_SKIP");
    public override void OnTeamMessage(TeamMessageEvent e)
    {
        if (e.Message is not Radio m || e.SenderId != m.Friend.Id || !IsTeammate(e.SenderId)) return;
        if (!received) { Console.Error.WriteLine("ABC_RADIO"); received = true; }
        Remember(friends, m.Friend);
        if (m.Enemy is { } t && t.Id != MyId && !IsTeammate(t.Id)) Remember(targets, t);
    }

    private void Remember(Dictionary<int, Track> map, Track t)
    {
        if (!dead.Contains(t.Id) && (!map.TryGetValue(t.Id, out var old) || t.Turn >= old.Turn)) map[t.Id] = t;
    }

    public override void OnBotDeath(BotDeathEvent e)
    {
        dead.Add(e.VictimId); friends.Remove(e.VictimId); targets.Remove(e.VictimId);
    }

    private Track? SelectEnemy()
    {
        double best = double.PositiveInfinity;
        Track? pick = null;
        foreach (var t in targets.Values)
        {
            int age = TurnNumber - t.Turn;
            if (age > 16) continue;
            double distance = DistanceTo(t.X, t.Y), cost = distance;
            // The only difference between nearest and focus is target ranking.
            if (tactic == "focus")
            {
                double sum = distance;
                int count = 1;
                foreach (var ally in friends.Values)
                {
                    if (TurnNumber - ally.Turn > 10) continue;
                    sum += Length(ally.X - t.X, ally.Y - t.Y);
                    count++;
                }
                cost = .22 * distance + .78 * sum / count + 2.6 * t.Energy + age * 3 - (targetId == t.Id ? 32 : 0);
            }
            if (cost < best) { best = cost; pick = t; }
        }
        return pick;
    }

    private static double Length(double a, double b) => Sqrt(a * a + b * b);
    private void Aim(Track t, bool direct)
    {
        double range = DistanceTo(t.X, t.Y);
        double power = Min(range < 200 ? 3 : range < 430 ? 2.3 : 1.5, Max(.2, Energy / 6));
        double px = t.X, py = t.Y;
        // Predict intercept time with constant heading, bounded by the arena.
        for (int i = 0; !direct && i < 4; i++)
        {
            double lead = TurnNumber - t.Turn + DistanceTo(px, py) / CalcBulletSpeed(power);
            px = Clamp(t.X + t.Speed * Cos(t.Heading * Rad) * lead, 18, ArenaWidth - 18);
            py = Clamp(t.Y + t.Speed * Sin(t.Heading * Rad) * lead, 18, ArenaHeight - 18);
        }
        double delta = GunBearingTo(px, py);
        GunTurnRate = Clamp(delta, -20, 20);
        if (GunHeat > 0 || Energy <= power + .1 || TurnNumber - t.Turn > 9) return;
        if (Abs(delta) > Clamp(850 / Max(range, 1), 1.8, 12)) return;
        if (!AllyInLine(DistanceTo(px, py), power)) SetFire(power);
    }

    private bool AllyInLine(double range, double power)
    {
        double vx = Cos(GunDirection * Rad), vy = Sin(GunDirection * Rad);
        foreach (var f in friends.Values)
        {
            if (TurnNumber - f.Turn > 10) continue;
            double time = Max(0, (f.X-X)*vx + (f.Y-Y)*vy) / CalcBulletSpeed(power);
            double travel = f.Speed * (TurnNumber - f.Turn + time);
            double dx = f.X + travel * Cos(f.Heading * Rad) - X;
            double dy = f.Y + travel * Sin(f.Heading * Rad) - Y;
            double ahead = dx * vx + dy * vy;
            if (ahead > 0 && ahead < range + 18 && Abs(dy*vx - dx*vy) < 28) return true;
        }
        return false;
    }

    private void Move(Track? t)
    {
        double angle = t == null ? DirectionTo(ArenaWidth / 2.0, ArenaHeight / 2.0) : DirectionTo(t.X, t.Y);
        double distance = t == null ? 400 : DistanceTo(t.X, t.Y);
        // Spread the first reversals across seats. At close range, shorten the
        // straight run; at long range, give the bot time to regain speed.
        if (tactic == "weave")
        {
            if (TurnNumber >= nextFlip)
            {
                orbit = -orbit;
                int phase = (++cycle * 7 + seat * 5) % 11;
                int rangeDelay = (int)Clamp((distance - 160) / 45, 0, 6);
                nextFlip = TurnNumber + 16 + phase + rangeDelay;
            }
        }
        else if (TurnNumber - lastFlip > 43 + seat * 9 && tactic != "spar") { orbit *= -1; lastFlip = TurnNumber; }
        if (t != null) angle += orbit * (tactic switch {
            "spar" => 72, "rush" => distance > 160 ? 22 : 81,
            _ => Clamp(90 + (255 - distance) * .15, 42, 127)
        });
        double dx = Cos(angle * Rad), dy = Sin(angle * Rad);
        // Repel from walls and from nearby friends before choosing forward or reverse.
        dx += Max(0, 105 - X) / 43 - Max(0, X - ArenaWidth + 105) / 43;
        dy += Max(0, 105 - Y) / 43 - Max(0, Y - ArenaHeight + 105) / 43;
        foreach (var f in friends.Values)
        {
            if (TurnNumber - f.Turn > 9) continue;
            double d = Max(1, DistanceTo(f.X, f.Y));
            if (d < 126) { dx += (X-f.X)/d * (126-d)/60; dy += (Y-f.Y)/d * (126-d)/60; }
        }
        double turn = CalcBearing(Atan2(dy, dx) / Rad);
        bool reverse = Abs(turn) > 90;
        if (reverse) turn = NormalizeRelativeAngle(turn + 180);
        TurnRate = Clamp(turn, -10, 10);
        TargetSpeed = (reverse ? -1 : 1) * (Abs(turn) > 47 ? 4 : 8);
    }
}
