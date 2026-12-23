using System;
using System.Collections.Generic;
using Robocode.TankRoyale.BotApi;
using Robocode.TankRoyale.BotApi.Events;
using Robocode.TankRoyale.BotApi.Graphics;

namespace Challengers;

/// <summary>
/// Compact team report. Public settable properties keep the official JSON codec
/// compatible with the bot assembly's type-name message routing.
/// </summary>
public sealed class KiteReport
{
    public int Kind { get; set; } = 1;
    public int Turn { get; set; }
    public int Target { get; set; } = -1;

    public double X { get; set; }
    public double Y { get; set; }
    public double Dir { get; set; }
    public double Speed { get; set; }
    public double Energy { get; set; }

    public int Enemy { get; set; } = -1;
    public int EnemyTurn { get; set; }
    public double EnemyX { get; set; }
    public double EnemyY { get; set; }
    public double EnemyDir { get; set; }
    public double EnemySpeed { get; set; }
    public double EnemyEnergy { get; set; }
}

/// <summary>
/// Kite: a warm-coloured, team-aware orbiting and long-range interception bot.
/// Each seat has a slightly different preferred engagement radius, while all
/// seats share sightings, target claims and friendly positions over team radio.
/// </summary>
public sealed class Kite : Bot
{
    private const double BotRadius = Constants.BoundingCircleRadius;
    private const double DegToRadFactor = Math.PI / 180.0;
    private const double RadToDegFactor = 180.0 / Math.PI;


    private sealed class EnemyTrack
    {
        public EnemyTrack(int id)
        {
            Id = id;
            Alive = true;
        }

        public int Id { get; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Direction { get; set; }
        public double Speed { get; set; }
        public double Energy { get; set; }
        public int TurnSeen { get; set; }
        public double AngularRate { get; set; }
        public bool Alive { get; set; }
        public int DeathTurn { get; set; }
    }

    private sealed class MateTrack
    {
        public MateTrack(int id)
        {
            Id = id;
            Alive = true;
        }

        public int Id { get; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Direction { get; set; }
        public double Speed { get; set; }
        public double Energy { get; set; }
        public int TurnSeen { get; set; }
        public int TargetId { get; set; } = -1;
        public bool Alive { get; set; }
    }

    private sealed class Observation
    {
        public int Id { get; init; }
        public int Turn { get; init; }
        public double X { get; init; }
        public double Y { get; init; }
        public double Direction { get; init; }
        public double Speed { get; init; }
        public double Energy { get; init; }
    }

    private readonly int _seat;
    private readonly Dictionary<int, EnemyTrack> _enemies = new();
    private readonly Dictionary<int, MateTrack> _mates = new();

    private bool _initialized;
    private int _roundNumber = -1;
    private int _myId;
    private int _teamRank;
    private int _teamSize = 1;
    private int _orbitSign = 1;
    private int _targetId = -1;
    private int _lastReportedTarget = int.MinValue;
    private int _lastReportTurn = -1000;
    private int _shotCount;
    private int _lastSeenTurn = -1000;
    private int _dodgeUntilTurn = -1;
    private double _dodgeBulletDirection;
    private int _dodgeSide = 1;
    private int _wallHitTurn = -1000;
    private int _collisionTurn = -1000;
    private bool _radioAnnounced;
    private Observation? _pendingObservation;

    public Kite(BotInfo info, int seat) : base(info)
    {
        _seat = seat;
    }

    public override void Run()
    {
        while (IsRunning)
        {
            if (!_initialized || _roundNumber != RoundNumber)
                InitializeRound();

            if (!IsDisabled)
                ExecuteTurn();

            Go();
        }
    }

    private void InitializeRound()
    {
        _roundNumber = RoundNumber;
        _myId = MyId;
        _enemies.Clear();
        _mates.Clear();
        _pendingObservation = null;
        _targetId = -1;
        _lastReportedTarget = int.MinValue;
        _lastReportTurn = -1000;
        _shotCount = 0;
        _lastSeenTurn = -1000;
        _dodgeUntilTurn = -1;
        _dodgeBulletDirection = 0.0;
        _dodgeSide = 1;
        _wallHitTurn = -1000;
        _collisionTurn = -1000;

        var ids = new List<int>();
        foreach (int id in TeammateIds)
        {
            ids.Add(id);
            if (id != _myId)
                _mates[id] = new MateTrack(id);
        }

        ids.Add(_myId);
        ids.Sort();
        _teamSize = ids.Count;
        _teamRank = ids.IndexOf(_myId);
        if (_teamRank < 0)
            _teamRank = 0;

        _orbitSign = (((_roundNumber + _seat * 3 + _teamRank) & 1) == 0) ? 1 : -1;

        Color body;
        Color tracks;
        Color turret;
        Color gun;
        Color radar;
        Color scan;
        Color bullet;

        switch (((_seat % 3) + 3) % 3)
        {
            case 0:
                body = Color.FromRgb(217, 72, 15);
                tracks = Color.FromRgb(255, 176, 0);
                turret = Color.FromRgb(255, 107, 0);
                gun = Color.FromRgb(255, 209, 102);
                radar = Color.FromRgb(255, 59, 48);
                scan = Color.FromRgb(255, 209, 102);
                bullet = Color.FromRgb(255, 140, 66);
                break;
            case 1:
                body = Color.FromRgb(201, 42, 42);
                tracks = Color.FromRgb(240, 140, 0);
                turret = Color.FromRgb(255, 146, 43);
                gun = Color.FromRgb(255, 224, 102);
                radar = Color.FromRgb(232, 89, 12);
                scan = Color.FromRgb(255, 169, 77);
                bullet = Color.FromRgb(255, 146, 43);
                break;
            default:
                body = Color.FromRgb(179, 92, 0);
                tracks = Color.FromRgb(255, 192, 120);
                turret = Color.FromRgb(247, 103, 7);
                gun = Color.FromRgb(255, 212, 59);
                radar = Color.FromRgb(217, 72, 15);
                scan = Color.FromRgb(255, 192, 120);
                bullet = Color.FromRgb(255, 212, 59);
                break;
        }

        BodyColor = body;
        TracksColor = tracks;
        TurretColor = turret;
        GunColor = gun;
        RadarColor = radar;
        ScanColor = scan;
        BulletColor = bullet;

        // Fully independent body, gun and radar. Setting the radar compensation
        // flag also disables fire assistance so every shot uses the predicted aim.
        AdjustGunForBodyTurn = true;
        AdjustRadarForBodyTurn = true;
        AdjustRadarForGunTurn = true;
        SetFireAssist(false);

        _initialized = true;
    }

    private void ExecuteTurn()
    {
        int turn = TurnNumber;

        // Periodically reverse the orbit so long-range gunners cannot settle on a lead.
        int reversalPeriod = 47 + ((_seat * 13 + _roundNumber * 7) & 15);
        if ((turn + _seat * 19) % reversalPeriod == 0)
            _orbitSign = -_orbitSign;

        EnemyTrack? target = ChooseTarget(turn);
        _targetId = target?.Id ?? -1;

        CommandMovement(turn, target);
        CommandGun(turn, target);
        CommandRadar(turn, target);
        MaybeBroadcast(turn);
    }

    private EnemyTrack? ChooseTarget(int turn)
    {
        if (EnemyCount <= 0 || _enemies.Count == 0)
            return null;

        var candidates = new List<EnemyTrack>();
        foreach (EnemyTrack track in _enemies.Values)
        {
            if (!track.Alive || track.TurnSeen <= 0)
                continue;

            int age = Math.Max(0, turn - track.TurnSeen);
            if (age <= 32)
                candidates.Add(track);
        }

        if (candidates.Count == 0)
        {
            foreach (EnemyTrack track in _enemies.Values)
            {
                if (!track.Alive || track.TurnSeen <= 0)
                    continue;

                int age = Math.Max(0, turn - track.TurnSeen);
                if (age <= 110)
                    candidates.Add(track);
            }
        }

        if (candidates.Count == 0)
            return null;

        candidates.Sort((left, right) => left.Id.CompareTo(right.Id));

        int activeTeamCount = 1;
        int activeTeamRank = 0;
        foreach (MateTrack mate in _mates.Values)
        {
            if (!mate.Alive)
                continue;

            activeTeamCount++;
            if (mate.Id < _myId)
                activeTeamRank++;
        }

        EnemyTrack best = candidates[0];
        double bestScore = double.PositiveInfinity;
        double arenaW = SafeArenaWidth();
        double arenaH = SafeArenaHeight();

        for (int candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
        {
            EnemyTrack track = candidates[candidateIndex];
            int age = Math.Max(0, turn - track.TurnSeen);
            double confidence = Math.Clamp(1.0 - age / 18.0, 0.0, 1.0);
            PropagateState(track.X, track.Y, track.Direction, track.Speed,
                track.AngularRate * 0.35 * confidence, age,
                arenaW, arenaH, out double px, out double py, out _);
            double distance = Distance(X, Y, px, py);
            double energy = Math.Clamp(track.Energy, -5.0, 150.0);

            double score = distance / 310.0;
            score += energy * 0.058;
            score += Math.Min(age, 60) * 0.075;
            score += Math.Min(1.7, Math.Max(0.0, (260.0 - distance) / 180.0));

            if (track.Id == _targetId)
                score -= 0.55;

            if (track.Energy <= 12.0)
                score -= 0.45;
            if (track.Energy <= 4.0)
                score -= 0.75;

            if (EnemyCount > 1)
            {
                foreach (MateTrack mate in _mates.Values)
                {
                    if (!mate.Alive || mate.TurnSeen <= 0)
                        continue;

                    int mateAge = turn - mate.TurnSeen;
                    if (mateAge < 0 || mateAge > 12 || mate.TargetId != track.Id)
                        continue;

                    score += track.Energy <= 5.0 ? 0.45 : 2.25;
                }
            }

            if (candidates.Count > 1 && activeTeamCount > 1)
            {
                if ((candidateIndex % activeTeamCount) == activeTeamRank)
                    score -= 0.68;
                else
                    score += 0.30;
            }

            int hash = (track.Id * 37 + _seat * 19 + _roundNumber * 7) & 7;
            score += hash * 0.012;

            if (score < bestScore)
            {
                bestScore = score;
                best = track;
            }
        }

        return best;
    }

    private void CommandMovement(int turn, EnemyTrack? target)
    {
        double x = X;
        double y = Y;
        double arenaW = SafeArenaWidth();
        double arenaH = SafeArenaHeight();
        double vx = 0.0;
        double vy = 0.0;

        if (target != null)
        {
            int age = Math.Max(0, turn - target.TurnSeen);
            double confidence = Math.Clamp(1.0 - age / 16.0, 0.0, 1.0);
            PropagateState(target.X, target.Y, target.Direction, target.Speed,
                target.AngularRate * 0.45 * confidence, age,
                arenaW, arenaH, out double tx, out double ty, out _);

            double dx = tx - x;
            double dy = ty - y;
            double distance = Math.Sqrt(dx * dx + dy * dy);
            if (distance > 0.01)
            {
                double ux = dx / distance;
                double uy = dy / distance;
                double preferred = PreferredRange(target);

                double radial;
                if (distance < 85.0)
                    radial = -2.35;
                else if (distance < preferred)
                    radial = -Math.Min(1.55, 0.30 + (preferred - distance) / 105.0);
                else if (distance > preferred + 90.0)
                    radial = Math.Min(1.18, 0.22 + (distance - preferred - 90.0) / 110.0);
                else
                    radial = 0.0;

                double tangential = 1.0;
                if (distance < 105.0)
                    tangential = 0.35;
                else if (distance < 155.0)
                    tangential = 0.68;

                // Orbit one way while sliding toward the desired engagement ring.
                vx = -uy * _orbitSign * tangential + ux * radial;
                vy = ux * _orbitSign * tangential + uy * radial;
            }
        }
        else
        {
            // No contact yet: patrol around the middle instead of sitting in a corner.
            double centerX = arenaW * 0.5;
            double centerY = arenaH * 0.5;
            double cdx = centerX - x;
            double cdy = centerY - y;
            double centerDist = Math.Sqrt(cdx * cdx + cdy * cdy);
            if (centerDist > 1.0)
            {
                double ux = cdx / centerDist;
                double uy = cdy / centerDist;
                double inward = centerDist > 150.0 ? 0.85 : 0.30;
                vx = -uy * _orbitSign + ux * inward;
                vy = ux * _orbitSign + uy * inward;
            }
            else
            {
                vx = _orbitSign;
                vy = 0.2;
            }
        }

        // Keep open space from every live enemy, especially when bracketed.
        foreach (EnemyTrack enemy in _enemies.Values)
        {
            if (!enemy.Alive || enemy.TurnSeen <= 0)
                continue;

            int age = Math.Max(0, turn - enemy.TurnSeen);
            if (age > 24)
                continue;

            PropagateState(enemy.X, enemy.Y, enemy.Direction, enemy.Speed,
                enemy.AngularRate * 0.25, age, arenaW, arenaH,
                out double ex, out double ey, out _);
            double dx = x - ex;
            double dy = y - ey;
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d < 195.0 && d > 0.01)
            {
                double push = 1.0 - d / 195.0;
                double strength = push * push * (d < 105.0 ? 3.5 : 2.35);
                vx += dx / d * strength;
                vy += dy / d * strength;
            }
        }

        // Friendly avoidance uses teammate radio positions and direct radar contacts.
        foreach (MateTrack mate in _mates.Values)
        {
            if (!mate.Alive || mate.TurnSeen <= 0)
                continue;

            int age = Math.Clamp(turn - mate.TurnSeen, 0, 7);
            double mx = mate.X + CosDeg(mate.Direction) * mate.Speed * age;
            double my = mate.Y + SinDeg(mate.Direction) * mate.Speed * age;
            double dx = x - mx;
            double dy = y - my;
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d < 96.0)
            {
                if (d < 0.5)
                {
                    dx = CosDeg(_seat * 120.0 + _roundNumber * 17.0);
                    dy = SinDeg(_seat * 120.0 + _roundNumber * 17.0);
                    d = 1.0;
                }

                double push = 1.0 - d / 96.0;
                double strength = push * push * 3.4;
                vx += dx / d * strength;
                vy += dy / d * strength;
            }
        }

        // Bullet-hit reaction: jink along the firing line and away from the hidden shooter.
        if (turn <= _dodgeUntilTurn)
        {
            double jink = _dodgeBulletDirection + 90.0 * _dodgeSide;
            vx += CosDeg(jink) * 2.35 + CosDeg(_dodgeBulletDirection) * 0.55;
            vy += SinDeg(jink) * 2.35 + SinDeg(_dodgeBulletDirection) * 0.55;
        }

        AddWallAvoidance(ref vx, ref vy, x, y, arenaW, arenaH, 92.0, 4.1, 24.0);

        double magnitude = Math.Sqrt(vx * vx + vy * vy);
        if (magnitude < 0.04)
        {
            TurnRate = 0.0;
            TargetSpeed = 0.0;
            return;
        }

        vx /= magnitude;
        vy /= magnitude;
        double moveAngle = AngleRadToDeg(Math.Atan2(vy, vx));

        double forwardError = NormRel(moveAngle - Direction);
        double reverseError = NormRel(moveAngle + 180.0 - Direction);
        bool reverse = Math.Abs(reverseError) < Math.Abs(forwardError) - 8.0;

        if (Speed < -0.5 && Math.Abs(reverseError) < 78.0)
            reverse = true;
        else if (Speed > 0.5 && Math.Abs(forwardError) < 78.0)
            reverse = false;

        double bodyError = reverse ? reverseError : forwardError;
        double maxTurn = CalcMaxTurnRate(Speed);
        TurnRate = Math.Clamp(bodyError, -maxTurn, maxTurn);

        double desiredSpeed = Constants.MaxSpeed;
        double edgeClearance = Math.Min(
            Math.Min(x - BotRadius, arenaW - BotRadius - x),
            Math.Min(y - BotRadius, arenaH - BotRadius - y));

        if (edgeClearance < 42.0)
            desiredSpeed = Math.Min(desiredSpeed, 4.5);
        else if (edgeClearance < 70.0 && Math.Abs(bodyError) > 38.0)
            desiredSpeed = Math.Min(desiredSpeed, 5.8);

        if (turn - _wallHitTurn < 4 || turn - _collisionTurn < 3)
            desiredSpeed = Math.Min(desiredSpeed, 4.6);

        TargetSpeed = reverse ? -desiredSpeed : desiredSpeed;
    }

    private double PreferredRange(EnemyTrack target)
    {
        double baseRange;
        switch (((_seat % 3) + 3) % 3)
        {
            case 0:
                baseRange = 220.0;
                break;
            case 1:
                baseRange = 285.0;
                break;
            default:
                baseRange = 345.0;
                break;
        }

        baseRange += 18.0 * Math.Sin((_roundNumber * 1.7 + _seat * 1.3));
        if (Energy < 4.0)
            baseRange += 75.0;
        if (target.Energy <= 4.0 && Energy > 3.0)
            baseRange -= 35.0;

        return Math.Clamp(baseRange, 175.0, 430.0);
    }

    private void CommandGun(int turn, EnemyTrack? target)
    {
        if (target == null || !target.Alive || target.TurnSeen <= 0)
        {
            SetTurnGunLeft(0.0);
            return;
        }

        int age = Math.Max(0, turn - target.TurnSeen);
        double confidence = Math.Clamp(1.0 - age / 18.0, 0.0, 1.0);
        PropagateState(target.X, target.Y, target.Direction, target.Speed,
            target.AngularRate * 0.4 * confidence, age,
            SafeArenaWidth(), SafeArenaHeight(), out double nx, out double ny, out _);
        double directDistance = Distance(X, Y, nx, ny);

        double power = ChooseFirepower(target, directDistance);
        if (power < Constants.MinFirepower)
        {
            SetTurnGunLeft(0.0);
            return;
        }

        double bulletSpeed = 20.0 - 3.0 * power;
        if (!ComputeAim(target, turn, bulletSpeed, out double aimAngle,
                out double predictedDistance, out double flightTime))
        {
            SetTurnGunLeft(0.0);
            return;
        }

        double delta = NormRel(aimAngle - GunDirection);
        double gunTurn = Math.Clamp(delta, -Constants.MaxGunTurnRate, Constants.MaxGunTurnRate);
        SetTurnGunLeft(gunTurn);

        double residual = Math.Abs(delta - gunTurn);
        double hitCone = AngleRadToDeg(Math.Atan2(17.0, Math.Max(45.0, predictedDistance)));
        double tolerance = Math.Clamp(hitCone * 0.72, 1.0, 4.4);

        bool freshEnough = age <= 20;
        bool inRange = predictedDistance <= 1010.0 && flightTime <= 64.0;
        bool ready = GunHeat <= 0.001;
        bool linedUp = residual <= tolerance;
        bool friendlyClear = !FriendlyBlocked(aimAngle, predictedDistance + 40.0, turn);

        if (freshEnough && inRange && ready && linedUp && friendlyClear)
        {
            if (SetFire(power))
                _shotCount++;
        }
    }

    private double ChooseFirepower(EnemyTrack target, double distance)
    {
        double power;
        if (distance < 155.0)
            power = 3.0;
        else if (distance < 270.0)
            power = 2.65;
        else if (distance < 410.0)
            power = 2.25;
        else if (distance < 570.0)
            power = 1.75;
        else
            power = 1.25;

        // Take a cheap, fast kill shot whenever the target is already in reach.
        if (target.Energy <= 13.0)
        {
            double killPower = PowerToKill(target.Energy + 0.04);
            if (killPower <= power)
                power = killPower;
        }

        if (Energy < 6.0)
            power = Math.Min(power, 1.85);
        if (Energy < 3.0)
            power = Math.Min(power, 1.05);

        double reserve = Energy < 2.5 ? 0.06 : 0.42;
        double affordable = Energy - reserve;
        if (affordable < Constants.MinFirepower)
            return 0.0;

        return Math.Clamp(power, Constants.MinFirepower, Math.Min(Constants.MaxFirepower, affordable));
    }

    private static double PowerToKill(double energy)
    {
        if (energy <= 0.02)
            return Constants.MinFirepower;

        double power = energy <= 4.0
            ? energy / 4.0
            : (energy + 2.0) / 6.0;

        return Math.Clamp(power + 0.025, Constants.MinFirepower, Constants.MaxFirepower);
    }

    private bool ComputeAim(EnemyTrack target, int turn, double bulletSpeed,
        out double aimAngle, out double predictedDistance, out double flightTime)
    {
        double age = Math.Clamp(turn - target.TurnSeen, 0, 18);
        double confidence = Math.Clamp(1.0 - age / 11.0, 0.0, 1.0);

        // Rotate through circular, linear and partially-circular leads. Straight
        // movers are identical in all three cases; orbiters are hedged against
        // sudden direction reversals while still getting predictive lead.
        double rateScale = 0.0;
        int model = _shotCount % 3;
        if (Math.Abs(target.AngularRate) >= 0.22 && confidence > 0.02)
        {
            if (model == 0)
                rateScale = 0.92;
            else if (model == 2)
                rateScale = 0.48;
        }

        double modelRate = target.AngularRate * confidence * rateScale;
        double arenaW = SafeArenaWidth();
        double arenaH = SafeArenaHeight();
        double guess = Distance(X, Y, target.X, target.Y) / Math.Max(1.0, bulletSpeed);
        double px = target.X;
        double py = target.Y;

        for (int i = 0; i < 6; i++)
        {
            double advance = age + guess + 1.0;
            PropagateState(target.X, target.Y, target.Direction, target.Speed,
                modelRate, advance, arenaW, arenaH, out px, out py, out _);

            double d = Distance(X, Y, px, py);
            double nextGuess = d / bulletSpeed;
            double change = Math.Abs(nextGuess - guess);
            guess = 0.55 * guess + 0.45 * nextGuess;
            if (change < 0.015)
                break;
        }

        double totalAdvance = age + guess + 1.0;
        PropagateState(target.X, target.Y, target.Direction, target.Speed,
            modelRate, totalAdvance, arenaW, arenaH, out px, out py, out _);

        predictedDistance = Distance(X, Y, px, py);
        flightTime = predictedDistance / bulletSpeed;
        aimAngle = AngleRadToDeg(Math.Atan2(py - Y, px - X));

        return double.IsFinite(aimAngle) && double.IsFinite(predictedDistance);
    }

    private bool FriendlyBlocked(double aimAngle, double maxRange, int turn)
    {
        double ux = CosDeg(aimAngle);
        double uy = SinDeg(aimAngle);

        foreach (MateTrack mate in _mates.Values)
        {
            if (!mate.Alive || mate.TurnSeen <= 0)
                continue;

            int age = Math.Clamp(turn - mate.TurnSeen, 0, 6);
            double mx = mate.X + CosDeg(mate.Direction) * mate.Speed * age;
            double my = mate.Y + SinDeg(mate.Direction) * mate.Speed * age;
            double rx = mx - X;
            double ry = my - Y;
            double distance = Math.Sqrt(rx * rx + ry * ry);

            if (distance < 44.0)
                return true;

            double projection = rx * ux + ry * uy;
            if (projection <= 22.0 || projection >= maxRange)
                continue;

            double lateral = Math.Abs(rx * uy - ry * ux);
            if (lateral < 33.0)
                return true;
        }

        return false;
    }

    private void CommandRadar(int turn, EnemyTrack? target)
    {
        if (target == null || !target.Alive || target.TurnSeen <= 0)
        {
            SetTurnRadarLeft(Constants.MaxRadarTurnRate);
            return;
        }

        int age = Math.Max(0, turn - target.TurnSeen);
        if (age > 10)
        {
            // Sweep the whole arena instead of staring at a stale estimate.
            SetTurnRadarLeft(Constants.MaxRadarTurnRate);
            return;
        }

        double confidence = Math.Clamp(1.0 - age / 12.0, 0.0, 1.0);
        PropagateState(target.X, target.Y, target.Direction, target.Speed,
            target.AngularRate * 0.5 * confidence, age + 1.0,
            SafeArenaWidth(), SafeArenaHeight(), out double px, out double py, out _);

        double desired = AngleRadToDeg(Math.Atan2(py - Y, px - X));
        double bearing = NormRel(desired - RadarDirection);
        double radarTurn = Math.Clamp(bearing * 2.25,
            -Constants.MaxRadarTurnRate, Constants.MaxRadarTurnRate);

        // A tiny alternating sweep keeps the scan arc non-degenerate on a lock.
        if (Math.Abs(radarTurn) < 4.0)
            radarTurn = (radarTurn >= 0.0 ? 1.0 : -1.0) * 4.0;

        SetTurnRadarLeft(radarTurn);
    }

    private void MaybeBroadcast(int turn)
    {
        if (_teamSize <= 1)
            return;

        bool targetChanged = _targetId != _lastReportedTarget;
        bool observationReady = _pendingObservation != null;
        bool periodic = turn - _lastReportTurn >= 3;
        if (!targetChanged && !observationReady && !periodic)
            return;

        var report = new KiteReport
        {
            Kind = 1,
            Turn = turn,
            Target = _targetId,
            X = X,
            Y = Y,
            Dir = Direction,
            Speed = Speed,
            Energy = Energy
        };

        Observation? observation = _pendingObservation;
        if (observation != null)
        {
            report.Enemy = observation.Id;
            report.EnemyTurn = observation.Turn;
            report.EnemyX = observation.X;
            report.EnemyY = observation.Y;
            report.EnemyDir = observation.Direction;
            report.EnemySpeed = observation.Speed;
            report.EnemyEnergy = observation.Energy;
        }

        BroadcastTeamMessage(report);
        _lastReportTurn = turn;
        _lastReportedTarget = _targetId;
        _pendingObservation = null;
    }

    private void ObserveEnemy(int id, double x, double y, double direction,
        double speed, double energy, int turn)
    {
        if (id < 0 || id == _myId || turn <= 0)
            return;

        if (!_enemies.TryGetValue(id, out EnemyTrack? track))
        {
            track = new EnemyTrack(id);
            _enemies[id] = track;
        }

        if (!track.Alive)
            return;

        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(direction) ||
            !double.IsFinite(speed) || !double.IsFinite(energy))
            return;

        if (x < -40.0 || x > SafeArenaWidth() + 40.0 ||
            y < -40.0 || y > SafeArenaHeight() + 40.0)
            return;

        if (track.TurnSeen <= 0)
        {
            track.AngularRate = 0.0;
        }
        else if (turn > track.TurnSeen)
        {
            int dt = turn - track.TurnSeen;
            double headingDelta = NormRel(direction - track.Direction);

            if (dt <= 7 && Math.Abs(speed) > 0.15)
            {
                double allowed = Constants.MaxTurnRate * dt + 2.0;
                double instantaneous = Math.Abs(headingDelta) <= allowed
                    ? Math.Clamp(headingDelta / dt, -Constants.MaxTurnRate, Constants.MaxTurnRate)
                    : 0.0;
                double alpha = Math.Min(0.55, 0.26 + 0.11 * dt);
                track.AngularRate = track.AngularRate * (1.0 - alpha) + instantaneous * alpha;
            }
            else
            {
                track.AngularRate *= 0.45;
            }
        }
        else if (turn < track.TurnSeen)
        {
            return;
        }

        track.X = x;
        track.Y = y;
        track.Direction = NormAbs(direction);
        track.Speed = speed;
        track.Energy = energy;
        track.TurnSeen = Math.Max(track.TurnSeen, turn);
        _lastSeenTurn = Math.Max(_lastSeenTurn, turn);
    }

    private void QueueObservation(int id, double x, double y, double direction,
        double speed, double energy, int turn)
    {
        // Prefer the active target's fresh sighting; otherwise keep the newest scan.
        if (_pendingObservation != null &&
            _pendingObservation.Id == _targetId &&
            id != _targetId)
            return;

        if (_pendingObservation != null &&
            _pendingObservation.Id != _targetId &&
            id != _targetId &&
            _pendingObservation.Turn > turn)
            return;

        _pendingObservation = new Observation
        {
            Id = id,
            Turn = turn,
            X = x,
            Y = y,
            Direction = direction,
            Speed = speed,
            Energy = energy
        };
    }

    public override void OnScannedBot(ScannedBotEvent scannedBotEvent)
    {
        int turn = scannedBotEvent.TurnNumber > 0 ? scannedBotEvent.TurnNumber : TurnNumber;

        if (scannedBotEvent.ScannedBotId == _myId)
            return;

        if (IsTeammate(scannedBotEvent.ScannedBotId))
        {
            UpdateMateFromScan(scannedBotEvent, turn);
            return;
        }

        ObserveEnemy(scannedBotEvent.ScannedBotId, scannedBotEvent.X, scannedBotEvent.Y,
            scannedBotEvent.Direction, scannedBotEvent.Speed, scannedBotEvent.Energy, turn);
        QueueObservation(scannedBotEvent.ScannedBotId, scannedBotEvent.X, scannedBotEvent.Y,
            scannedBotEvent.Direction, scannedBotEvent.Speed, scannedBotEvent.Energy, turn);
    }

    private void UpdateMateFromScan(ScannedBotEvent scannedBotEvent, int turn)
    {
        int id = scannedBotEvent.ScannedBotId;
        if (!_mates.TryGetValue(id, out MateTrack? mate))
        {
            mate = new MateTrack(id);
            _mates[id] = mate;
        }

        if (!mate.Alive || turn < mate.TurnSeen)
            return;

        mate.X = scannedBotEvent.X;
        mate.Y = scannedBotEvent.Y;
        mate.Direction = NormAbs(scannedBotEvent.Direction);
        mate.Speed = scannedBotEvent.Speed;
        mate.Energy = scannedBotEvent.Energy;
        mate.TurnSeen = turn;
    }

    public override void OnTeamMessage(TeamMessageEvent teamMessageEvent)
    {
        if (!_radioAnnounced)
        {
            _radioAnnounced = true;
            Console.WriteLine("RIVAL_RADIO");
        }

        if (!IsTeammate(teamMessageEvent.SenderId))
            return;

        if (teamMessageEvent.Message is not KiteReport report || report.Kind != 1)
            return;

        UpdateMateFromReport(teamMessageEvent.SenderId, report, teamMessageEvent.TurnNumber);

        if (report.Enemy < 0 || report.EnemyTurn <= 0 ||
            report.Enemy == _myId || IsTeammate(report.Enemy))
            return;

        if (report.EnemyTurn > teamMessageEvent.TurnNumber + 2)
            return;

        ObserveEnemy(report.Enemy, report.EnemyX, report.EnemyY, report.EnemyDir,
            report.EnemySpeed, report.EnemyEnergy, report.EnemyTurn);
    }

    private void UpdateMateFromReport(int senderId, KiteReport report, int receivedTurn)
    {
        if (!_mates.TryGetValue(senderId, out MateTrack? mate))
        {
            mate = new MateTrack(senderId);
            _mates[senderId] = mate;
        }

        if (!mate.Alive)
            return;

        if (report.Turn <= 0 || report.Turn > receivedTurn + 2 ||
            report.Turn < mate.TurnSeen)
            return;

        if (!double.IsFinite(report.X) || !double.IsFinite(report.Y) ||
            !double.IsFinite(report.Dir) || !double.IsFinite(report.Speed) ||
            !double.IsFinite(report.Energy))
            return;

        if (report.X < -40.0 || report.X > SafeArenaWidth() + 40.0 ||
            report.Y < -40.0 || report.Y > SafeArenaHeight() + 40.0)
            return;

        mate.X = report.X;
        mate.Y = report.Y;
        mate.Direction = NormAbs(report.Dir);
        mate.Speed = report.Speed;
        mate.Energy = report.Energy;
        mate.TurnSeen = report.Turn;
        mate.TargetId = report.Target;
    }

    public override void OnHitByBullet(HitByBulletEvent hitByBulletEvent)
    {
        _dodgeUntilTurn = hitByBulletEvent.TurnNumber + 7 + ((_seat + hitByBulletEvent.TurnNumber) & 3);
        _dodgeBulletDirection = hitByBulletEvent.Bullet.Direction;
        _dodgeSide = (((_dodgeSide + _seat + hitByBulletEvent.TurnNumber) & 1) == 0) ? 1 : -1;
        _orbitSign = -_orbitSign;
    }

    public override void OnHitWall(HitWallEvent hitWallEvent)
    {
        _wallHitTurn = hitWallEvent.TurnNumber;
        _orbitSign = -_orbitSign;
    }

    public override void OnHitBot(HitBotEvent hitBotEvent)
    {
        _collisionTurn = hitBotEvent.TurnNumber;
        _orbitSign = -_orbitSign;

        if (!IsTeammate(hitBotEvent.VictimId) &&
            _enemies.TryGetValue(hitBotEvent.VictimId, out EnemyTrack? enemy))
        {
            enemy.Energy = hitBotEvent.Energy;
        }
    }

    public override void OnBulletHit(BulletHitBotEvent bulletHitBotEvent)
    {
        if (IsTeammate(bulletHitBotEvent.VictimId))
            return;

        if (_enemies.TryGetValue(bulletHitBotEvent.VictimId, out EnemyTrack? enemy))
            enemy.Energy = bulletHitBotEvent.Energy;
    }

    public override void OnBotDeath(BotDeathEvent botDeathEvent)
    {
        int victim = botDeathEvent.VictimId;
        if (IsTeammate(victim))
        {
            if (!_mates.TryGetValue(victim, out MateTrack? mate))
            {
                mate = new MateTrack(victim);
                _mates[victim] = mate;
            }

            mate.Alive = false;
            return;
        }

        if (!_enemies.TryGetValue(victim, out EnemyTrack? enemy))
        {
            enemy = new EnemyTrack(victim);
            _enemies[victim] = enemy;
        }

        enemy.Alive = false;
        enemy.DeathTurn = botDeathEvent.TurnNumber;
        if (_targetId == victim)
            _targetId = -1;
    }

    public override void OnSkippedTurn(SkippedTurnEvent skippedTurnEvent)
    {
        Console.WriteLine("RIVAL_SKIP");
    }

    private static void PropagateState(double x, double y, double direction,
        double speed, double angularRate, double time,
        double arenaW, double arenaH,
        out double outX, out double outY, out double outDirection)
    {
        double remaining = Math.Max(0.0, Math.Min(time, 90.0));
        int wholeSteps = (int)Math.Floor(remaining);
        double fraction = remaining - wholeSteps;

        double maxRate = Math.Max(0.0,
            Constants.MaxTurnRate - 0.75 * Math.Min(Math.Abs(speed), Constants.MaxSpeed));
        double rate = Math.Clamp(angularRate, -maxRate, maxRate);

        for (int i = 0; i < wholeSteps; i++)
        {
            double moveDirection = direction + rate * 0.5;
            x += CosDeg(moveDirection) * speed;
            y += SinDeg(moveDirection) * speed;
            x = ClampToArena(x, BotRadius, arenaW - BotRadius);
            y = ClampToArena(y, BotRadius, arenaH - BotRadius);
            direction = NormAbs(direction + rate);
        }

        if (fraction > 0.0)
        {
            double moveDirection = direction + rate * fraction * 0.5;
            x += CosDeg(moveDirection) * speed * fraction;
            y += SinDeg(moveDirection) * speed * fraction;
            x = ClampToArena(x, BotRadius, arenaW - BotRadius);
            y = ClampToArena(y, BotRadius, arenaH - BotRadius);
            direction = NormAbs(direction + rate * fraction);
        }

        outX = x;
        outY = y;
        outDirection = direction;
    }

    private static void AddWallAvoidance(ref double vx, ref double vy,
        double x, double y, double arenaW, double arenaH,
        double margin, double gain, double radius)
    {
        double left = x - radius;
        double right = arenaW - radius - x;
        double top = y - radius;
        double bottom = arenaH - radius - y;

        if (left < margin)
        {
            double w = (margin - Math.Max(0.0, left)) / margin;
            vx += w * w * gain;
        }

        if (right < margin)
        {
            double w = (margin - Math.Max(0.0, right)) / margin;
            vx -= w * w * gain;
        }

        if (top < margin)
        {
            double w = (margin - Math.Max(0.0, top)) / margin;
            vy += w * w * gain;
        }

        if (bottom < margin)
        {
            double w = (margin - Math.Max(0.0, bottom)) / margin;
            vy -= w * w * gain;
        }
    }

    private double SafeArenaWidth()
    {
        int width = ArenaWidth;
        return width > 100 ? width : 800.0;
    }

    private double SafeArenaHeight()
    {
        int height = ArenaHeight;
        return height > 100 ? height : 600.0;
    }

    private static double ClampToArena(double value, double min, double max)
    {
        if (max < min)
            return (min + max) * 0.5;
        return Math.Clamp(value, min, max);
    }

    private static double Distance(double x1, double y1, double x2, double y2)
    {
        double dx = x2 - x1;
        double dy = y2 - y1;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static double NormAbs(double angle)
    {
        angle %= 360.0;
        if (angle < 0.0)
            angle += 360.0;
        return angle;
    }

    private static double NormRel(double angle)
    {
        angle %= 360.0;
        if (angle >= 180.0)
            angle -= 360.0;
        else if (angle < -180.0)
            angle += 360.0;
        return angle;
    }

    private static double CosDeg(double degrees) => Math.Cos(degrees * DegToRadFactor);
    private static double SinDeg(double degrees) => Math.Sin(degrees * DegToRadFactor);
    private static double AngleRadToDeg(double radians) => radians * RadToDegFactor;
}
