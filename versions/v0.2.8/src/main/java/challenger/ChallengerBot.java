package challenger;

import dev.robocode.tankroyale.botapi.Bot;
import dev.robocode.tankroyale.botapi.BotInfo;
import dev.robocode.tankroyale.botapi.events.BotDeathEvent;
import dev.robocode.tankroyale.botapi.events.BulletHitBotEvent;
import dev.robocode.tankroyale.botapi.events.HitBotEvent;
import dev.robocode.tankroyale.botapi.events.RoundStartedEvent;
import dev.robocode.tankroyale.botapi.events.ScannedBotEvent;
import dev.robocode.tankroyale.botapi.events.TeamMessageEvent;
import dev.robocode.tankroyale.botapi.events.TickEvent;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.Iterator;
import java.util.List;
import java.util.Map;

/**
 * Challenger 3v3 bot.
 *
 * Shared core with three role profiles (Aegis = brawler, Lancer = skirmisher,
 * Oracle = sniper). All roles share enemy tracks and focus the weakest known
 * enemy, use multi-model intercept aiming, and plan short movement trajectories
 * to dodge inferred enemy bullets while keeping their preferred range.
 */
public class ChallengerBot extends Bot {
    private static final String[] NAMES = {"ChallengerAegis", "ChallengerLancer", "ChallengerOracle"};
    private static final String VERSION = "0.2.8";

    private static final int HORIZON = 10;
    private static final int RADAR_RANGE = 1200;
    private static final double BOT_RADIUS = 18.0;
    private static final double[] SPEED_OPTIONS = {8.0, 4.0, 0.0, -4.0, -8.0};
    private static final double[] TURN_OPTIONS = {-1.0, -0.5, 0.0, 0.5, 1.0};

    private static String resolveName() {
        String n = System.getenv("BOT_NAME");
        for (String s : NAMES) if (s.equals(n)) return s;
        return NAMES[0];
    }

    private static BotInfo info(String name) {
        return BotInfo.builder()
                .setName(name)
                .setVersion(VERSION)
                .addAuthor("Challenger")
                .setDescription("Challenger 3v3 team bot")
                .setPlatform("Java 17")
                .setProgrammingLang("Java")
                .addGameType("custom")
                .addGameType("melee")
                .addGameType("1v1")
                .addGameType("classic")
                .build();
    }

    private static final class Enemy {
        final int id;
        boolean alive = true;
        double x, y, dir, speed, energy;
        int lastSeenTurn = -9999;   // last update from any source (scan or team message)
        int localSeenTurn = -9999;  // last local radar scan
        int scanCount = 0;
        double angVel = 0.0;        // estimated degrees per turn
        final double[] modelErr = {25.0, 25.0, 25.0}; // stationary, linear, circular

        Enemy(int id) {
            this.id = id;
        }
    }

    private static final class VBullet {
        int ownerId;
        double x, y, dir, speed, power;
        int age = 0;
    }

    private static final class TeamPos {
        final double x, y, vx, vy;
        final int turn;

        TeamPos(double x, double y, int turn, double vx, double vy) {
            this.x = x;
            this.y = y;
            this.turn = turn;
            this.vx = vx;
            this.vy = vy;
        }

        double predX(int now) {
            int dt = Math.max(0, Math.min(12, now - turn));
            return x + vx * dt;
        }

        double predY(int now) {
            int dt = Math.max(0, Math.min(12, now - turn));
            return y + vy * dt;
        }
    }

    private final int role; // 0 Aegis, 1 Lancer, 2 Oracle
    private final Map<Integer, Enemy> enemies = new HashMap<>();
    private final Map<Integer, TeamPos> teammates = new HashMap<>();
    private final List<VBullet> vbullets = new ArrayList<>();
    private final Map<Integer, Double> selfHitDamage = new HashMap<>();
    private final Map<Integer, Integer> selfHitTurn = new HashMap<>();

    private int targetId = -1;
    private int messagesSent = 0;
    private int lastBroadcastTurn = -9999;
    private int nextSweepTurn = 30;
    private int sweepUntilTurn = -1;

    public static void main(String[] args) {
        Launcher.forceTcpLoopbackPipes();
        new ChallengerBot().start();
    }

    public ChallengerBot() {
        this(resolveName());
    }

    private ChallengerBot(String name) {
        super(info(name));
        int r = 0;
        for (int i = 0; i < NAMES.length; i++) if (NAMES[i].equals(name)) r = i;
        this.role = r;
    }

    @Override
    @SuppressWarnings({"unchecked", "rawtypes"})
    public void run() {
        setAdjustGunForBodyTurn(true);
        setAdjustRadarForGunTurn(true);
        setAdjustRadarForBodyTurn(true);
        setEventPriority((Class) TickEvent.class, 0);
        while (isRunning()) {
            go();
        }
    }

    @Override
    public void onRoundStarted(RoundStartedEvent e) {
        enemies.clear();
        teammates.clear();
        vbullets.clear();
        selfHitDamage.clear();
        selfHitTurn.clear();
        targetId = -1;
        messagesSent = 0;
        lastBroadcastTurn = -9999;
        nextSweepTurn = 30;
        sweepUntilTurn = -1;
    }

    @Override
    public void onScannedBot(ScannedBotEvent e) {
        int id = e.getScannedBotId();
        int turn = getTurnNumber();
        if (id == getMyId()) return;
        if (isTeammate(id)) {
            updateTeammate(id, e.getX(), e.getY(), turn);
            return;
        }

        Enemy en = enemies.computeIfAbsent(id, Enemy::new);
        en.alive = true;
        double nx = e.getX(), ny = e.getY(), ndir = e.getDirection(), nspeed = e.getSpeed(), nenergy = e.getEnergy();

        if (en.localSeenTurn >= 0) {
            int dt = turn - en.localSeenTurn;
            if (dt >= 1 && dt <= 8) {
                // Update prediction-model errors using the previous local snapshot.
                for (int m = 0; m < 3; m++) {
                    double[] pr = predictFrom(en.x, en.y, en.dir, en.speed, en.angVel, m, dt);
                    double err = Geometry.dist(pr[0], pr[1], nx, ny);
                    en.modelErr[m] = en.scanCount >= 2
                            ? 0.7 * en.modelErr[m] + 0.3 * Math.min(200.0, err)
                            : Math.min(200.0, err);
                }
                // Infer an enemy shot from an energy drop that we did not cause.
                double drop = en.energy - nenergy;
                Integer hitTurn = selfHitTurn.get(id);
                if (hitTurn != null && hitTurn > en.localSeenTurn) {
                    drop -= selfHitDamage.getOrDefault(id, 0.0);
                }
                if (drop >= 0.45 && en.speed >= -0.01) {
                    double p = Geometry.clamp(drop, 0.1, 3.0);
                    VBullet vb = new VBullet();
                    vb.ownerId = id;
                    vb.x = en.x;
                    vb.y = en.y;
                    vb.dir = Geometry.angleTo(en.x, en.y, getX(), getY());
                    vb.power = p;
                    vb.speed = Geometry.bulletSpeed(p);
                    vb.age = 0;
                    if (vbullets.size() < 16) vbullets.add(vb);
                }
                double d = Geometry.diff(en.dir, ndir);
                double inst = Geometry.clamp(d / dt, -10.0, 10.0);
                en.angVel = en.scanCount >= 1 ? 0.55 * en.angVel + 0.45 * inst : inst;
            } else if (dt > 8) {
                en.scanCount = 0;
                en.angVel = 0.0;
                for (int m = 0; m < 3; m++) en.modelErr[m] = 25.0;
            }
        }

        selfHitDamage.put(id, 0.0);
        en.x = nx;
        en.y = ny;
        en.dir = ndir;
        en.speed = nspeed;
        en.energy = nenergy;
        en.localSeenTurn = turn;
        en.lastSeenTurn = turn;
        en.scanCount++;
    }

    @Override
    public void onTeamMessage(TeamMessageEvent e) {
        Object raw = e.getMessage();
        if (!(raw instanceof String)) return;
        String msg = (String) raw;
        int turn = getTurnNumber();
        try {
            if (msg.startsWith("E|")) {
                String[] parts = msg.split("\\|", -1);
                if (parts.length >= 2) {
                    String[] sp = parts[1].split(",");
                    if (sp.length >= 2) {
                        double sx = Double.parseDouble(sp[0]);
                        double sy = Double.parseDouble(sp[1]);
                        updateTeammate(e.getSenderId(), sx, sy, turn);
                    }
                }
                if (parts.length >= 3 && !parts[2].isEmpty()) {
                    for (String ent : parts[2].split(";")) {
                        String[] f = ent.split(",");
                        if (f.length < 7) continue;
                        int id = Integer.parseInt(f[0]);
                        if (id == getMyId() || isTeammate(id)) continue;
                        int st = Integer.parseInt(f[6]);
                        Enemy en = enemies.computeIfAbsent(id, Enemy::new);
                        if (st >= en.lastSeenTurn) {
                            en.alive = true;
                            en.x = Double.parseDouble(f[1]);
                            en.y = Double.parseDouble(f[2]);
                            en.dir = Double.parseDouble(f[3]);
                            en.speed = Double.parseDouble(f[4]);
                            en.energy = Double.parseDouble(f[5]);
                            en.lastSeenTurn = st;
                        }
                    }
                }
            } else if (msg.startsWith("D|")) {
                int id = Integer.parseInt(msg.substring(2).trim());
                Enemy en = enemies.get(id);
                if (en != null) en.alive = false;
            }
        } catch (RuntimeException ignored) {
        }
    }

    private void updateTeammate(int id, double x, double y, int turn) {
        TeamPos old = teammates.get(id);
        double vx = 0.0, vy = 0.0;
        if (old != null) {
            int dt = turn - old.turn;
            if (dt >= 1 && dt <= 15) {
                vx = Geometry.clamp((x - old.x) / dt, -8.0, 8.0);
                vy = Geometry.clamp((y - old.y) / dt, -8.0, 8.0);
            } else if (dt == 0) {
                vx = old.vx;
                vy = old.vy;
            }
        }
        teammates.put(id, new TeamPos(x, y, turn, vx, vy));
    }

    @Override
    public void onBotDeath(BotDeathEvent e) {
        int v = e.getVictimId();
        Enemy en = enemies.get(v);
        if (en != null) en.alive = false;
        if (v == targetId) targetId = -1;
        if (isTeammate(v)) {
            teammates.remove(v);
        } else if (v != getMyId() && messagesSent < 60) {
            broadcastTeamMessage("D|" + v);
            messagesSent++;
        }
    }

    @Override
    public void onBulletHit(BulletHitBotEvent e) {
        int v = e.getVictimId();
        selfHitTurn.put(v, getTurnNumber());
        selfHitDamage.merge(v, e.getDamage(), Double::sum);
    }

    @Override
    public void onHitBot(HitBotEvent e) {
        // Collision damage is visible through energy changes; nothing extra needed.
    }

    @Override
    public void onTick(TickEvent e) {
        if (!isRunning()) return;
        int turn = getTurnNumber();
        double myX = getX(), myY = getY(), myDir = getDirection();
        double gunDir = getGunDirection(), radarDir = getRadarDirection();
        double mySpeed = getSpeed(), myEnergy = getEnergy();
        double W = getArenaWidth(), H = getArenaHeight();

        // Drop expired virtual bullets.
        Iterator<VBullet> it = vbullets.iterator();
        while (it.hasNext()) {
            VBullet b = it.next();
            if (b.age > 70) it.remove();
        }

        // Team centroid (own position plus recently shared teammate positions).
        double cx = myX, cy = myY;
        int cnt = 1;
        for (TeamPos tp : teammates.values()) {
            if (turn - tp.turn <= 80) {
                cx += Geometry.clamp(tp.predX(turn), 20, getArenaWidth() - 20);
                cy += Geometry.clamp(tp.predY(turn), 20, getArenaHeight() - 20);
                cnt++;
            }
        }
        cx /= cnt;
        cy /= cnt;

        // Focus the weakest known enemy, with small penalties for distance and staleness.
        Enemy target = null;
        double bestScore = Double.MAX_VALUE;
        for (Enemy en : enemies.values()) {
            if (!en.alive) continue;
            int age = turn - en.lastSeenTurn;
            if (age > 150) continue;
            double score = en.energy + 0.004 * Geometry.dist(cx, cy, en.x, en.y) + 0.05 * age + en.id * 0.001;
            if (score < bestScore) {
                bestScore = score;
                target = en;
            }
        }
        targetId = target != null ? target.id : -1;

        // Share enemy table and own position at a bounded message rate (64/round limit).
        int broadcastInterval = messagesSent < 48 ? 4 : 12;
        if (turn % broadcastInterval == 0 && messagesSent < 60 && turn != lastBroadcastTurn) {
            StringBuilder sb = new StringBuilder("E|");
            sb.append(Math.round(myX)).append(',').append(Math.round(myY)).append('|');
            boolean first = true;
            for (Enemy en : enemies.values()) {
                if (!en.alive) continue;
                if (turn - en.lastSeenTurn > 150) continue;
                if (!first) sb.append(';');
                first = false;
                sb.append(en.id).append(',')
                        .append(Math.round(en.x)).append(',')
                        .append(Math.round(en.y)).append(',')
                        .append(Math.round(en.dir)).append(',')
                        .append(Math.round(en.speed * 10) / 10.0).append(',')
                        .append(Math.round(en.energy * 10) / 10.0).append(',')
                        .append(en.lastSeenTurn);
            }
            if (!first) {
                broadcastTeamMessage(sb.toString());
                messagesSent++;
                lastBroadcastTurn = turn;
            }
        }

        // Radar: lock the target while it is fresh, otherwise sweep at maximum rate.
        int tAge = target != null ? turn - target.lastSeenTurn : 9999;
        if (turn >= nextSweepTurn && turn > sweepUntilTurn) {
            sweepUntilTurn = turn + 8;
            nextSweepTurn = turn + 24;
        }
        boolean sweeping = turn <= sweepUntilTurn;
        if (target != null && tAge <= 45 && !sweeping) {
            int model = bestModel(target);
            double[] pr = predictFrom(target.x, target.y, target.dir, target.speed, target.angVel, model, tAge);
            double a = Geometry.angleTo(myX, myY, pr[0], pr[1]);
            setRadarTurnRate(Geometry.clamp(Geometry.diff(radarDir, a), -45.0, 45.0));
        } else {
            setRadarTurnRate(45.0);
        }

        // Gun: multi-model intercept prediction and conservative firing.
        if (target != null) {
            int localAge = turn - target.localSeenTurn;
            int model = bestModel(target);
            double distNow = Geometry.dist(myX, myY, target.x, target.y);
            double power = choosePower(distNow, myEnergy, target);
            double bs = Geometry.bulletSpeed(power);
            double px, py;
            if (localAge >= 0 && localAge <= 20) {
                double t = distNow / bs;
                double[] pr = predictFrom(target.x, target.y, target.dir, target.speed, target.angVel, model, localAge + t);
                px = pr[0];
                py = pr[1];
                for (int i = 0; i < 6; i++) {
                    t = Geometry.dist(myX, myY, px, py) / bs;
                    pr = predictFrom(target.x, target.y, target.dir, target.speed, target.angVel, model, localAge + t);
                    px = pr[0];
                    py = pr[1];
                }
            } else {
                double[] pr = predictFrom(target.x, target.y, target.dir, target.speed, target.angVel, model,
                        Math.max(0, tAge));
                px = pr[0];
                py = pr[1];
            }
            double aim = Geometry.angleTo(myX, myY, px, py);
            double gunErr = Geometry.diff(gunDir, aim);
            setGunTurnRate(Geometry.clamp(gunErr, -20.0, 20.0));

            boolean visible = localAge >= 0 && localAge <= 8;
            if (visible && getGunHeat() <= 1e-6 && myEnergy > power + 1.5) {
                double tol = Geometry.clamp(Math.toDegrees(Math.atan2(15.0, Math.max(80.0, distNow))), 0.8, 3.2);
                if (Math.abs(gunErr) < tol) {
                    double aimDist = Geometry.dist(myX, myY, px, py);
                    if (!lineBlockedByTeammate(myX, myY, aim, aimDist, turn)
                            && !teammateCrowdingTarget(myX, myY, target, turn)) {
                        setFire(power);
                    }
                }
            }
        } else {
            setGunTurnRate(0.0);
        }

        // Movement: evaluate short candidate trajectories.
        double prefDist = preferredDistance(target, myEnergy);
        double curDist = target != null ? Geometry.dist(myX, myY, target.x, target.y) : 9999.0;
        if (target != null && myEnergy >= 20.0 && curDist < 115.0) {
            // Do not run away from a brawler; stay close and orbit / trade rams.
            prefDist = Math.min(prefDist, 95.0);
        }
        double orbitSign = ((turn / 90 + role) % 2 == 0) ? 1.0 : -1.0;
        double startAng = target != null ? Geometry.angleTo(target.x, target.y, myX, myY) : 0.0;

        double bestCost = Double.MAX_VALUE;
        double bestTurn = 0.0, bestSpeed = 0.0;
        for (double tf : TURN_OPTIONS) {
            for (double ts : SPEED_OPTIONS) {
                double x = myX, y = myY, dir = myDir, spd = mySpeed;
                double cost = 0.0;
                boolean hitTeammate = false;
                for (int k = 1; k <= HORIZON; k++) {
                    spd = calcNewSpeed(spd, ts);
                    double rad = Math.toRadians(dir);
                    x += Math.cos(rad) * spd;
                    y += Math.sin(rad) * spd;
                    double maxT = Geometry.maxTurnRate(spd);
                    dir = Geometry.norm(dir + Geometry.clamp(tf * 10.0, -maxT, maxT));

                    // Walls.
                    double margin = 75.0;
                    if (x < margin) cost += (margin - x) * (margin - x) * 1.2;
                    if (y < margin) cost += (margin - y) * (margin - y) * 1.2;
                    if (x > W - margin) cost += (x - (W - margin)) * (x - (W - margin)) * 1.2;
                    if (y > H - margin) cost += (y - (H - margin)) * (y - (H - margin)) * 1.2;
                    if (x < 22 || x > W - 22 || y < 22 || y > H - 22) cost += 1.0e6;

                    // Enemy bullets inferred from energy drops.
                    for (VBullet vb : vbullets) {
                        double br = Math.toRadians(vb.dir);
                        double dist = vb.age + k;
                        double bx = vb.x + Math.cos(br) * vb.speed * dist;
                        double by = vb.y + Math.sin(br) * vb.speed * dist;
                        if (bx < -50 || bx > W + 50 || by < -50 || by > H + 50) continue;
                        double d = Geometry.dist(x, y, bx, by);
                        if (d < 27.0) {
                            cost += 5000.0 * (0.4 + 0.6 * (HORIZON - k + 1) / HORIZON);
                        }
                    }

                    // Keep spacing from teammates.
                    for (TeamPos tp : teammates.values()) {
                        if (turn - tp.turn > 80) continue;
                        double d = Geometry.dist(x, y, tp.predX(turn), tp.predY(turn));
                        if (d < 80.0) cost += (80.0 - d) * 18.0;
                        if (d < 42.0) hitTeammate = true;
                    }

                    // Enemy collision: brawling is worth it against weak targets, and
                    // trading rams denies the opponent free ram score.
                    if (target != null) {
                        double d = Geometry.dist(x, y, target.x, target.y);
                        boolean ramming = myEnergy >= 18.0
                                && (role == 0 || target.energy < 45.0);
                        if (d < 38.0) cost += ramming ? -400.0 : 80.0;
                        if (ramming && d > 1.0) {
                            double vx = Math.cos(rad) * spd, vy = Math.sin(rad) * spd;
                            double closing = (vx * (target.x - x) + vy * (target.y - y)) / d;
                            cost -= closing * 6.0;
                        }
                    }
                }
                if (hitTeammate) cost += 2500.0;

                if (target != null) {
                    double dEnd = Geometry.dist(x, y, target.x, target.y);
                    double pref = prefDist;
                    boolean ramming = myEnergy >= 18.0
                            && (role == 0 || target.energy < 45.0);
                    if (ramming) pref = 30.0;
                    cost += Math.abs(dEnd - pref) * (ramming ? 3.5 : 2.0);
                    if (dEnd > 700.0) cost += (dEnd - 700.0) * 3.0;
                    double endAng = Geometry.angleTo(target.x, target.y, x, y);
                    cost -= orbitSign * Geometry.diff(startAng, endAng) * 1.4;

                    // Spread teammates around the target so firing lanes do not overlap.
                    for (TeamPos tp : teammates.values()) {
                        if (turn - tp.turn > 80) continue;
                        double tpx = Geometry.clamp(tp.predX(turn), 20, W - 20);
                        double tpy = Geometry.clamp(tp.predY(turn), 20, H - 20);
                        if (Geometry.dist(tpx, tpy, target.x, target.y) > 380.0) continue;
                        double tAng = Geometry.angleTo(target.x, target.y, tpx, tpy);
                        double sep = Math.abs(Geometry.diff(tAng, endAng));
                        if (sep < 38.0) cost += (38.0 - sep) * 14.0;
                    }
                } else {
                    double dEnd = Geometry.dist(x, y, cx, cy);
                    cost += dEnd * 0.5;
                    if (dEnd < 140.0) cost += (140.0 - dEnd) * 3.0;
                }
                cost -= Math.abs(spd) * 1.5;

                if (cost < bestCost) {
                    bestCost = cost;
                    bestTurn = tf * 10.0;
                    bestSpeed = ts;
                }
            }
        }
        setTurnRate(bestTurn);
        setTargetSpeed(bestSpeed);

        for (VBullet b : vbullets) b.age++;
    }

    private double preferredDistance(Enemy target, double myEnergy) {
        double pref;
        if (role == 0) pref = 150.0;
        else if (role == 1) pref = 320.0;
        else pref = 470.0;
        if (target != null && role == 0 && target.energy < 60.0) pref = 45.0;
        if (myEnergy < 25.0) pref += 130.0;
        if (target != null && target.energy < 45.0 && role != 0) pref -= 80.0;
        return pref;
    }

    private double choosePower(double dist, double myEnergy, Enemy target) {
        double p;
        if (dist < 200.0) p = 3.0;
        else if (dist < 380.0) p = 2.5;
        else if (dist < 600.0) p = 2.0;
        else p = 1.6;

        if (role == 0) p = Math.min(3.0, p + 0.2);
        else if (role == 2) p = Math.max(1.6, p - 0.2);

        if (target != null && target.energy < 30.0) {
            double need = Math.max(0.4, (target.energy + 1.5 + 2.0) / 6.0);
            p = Math.min(p, need);
        }
        if (myEnergy < 20.0) p = Math.min(p, 1.5);
        if (myEnergy < 10.0) p = Math.min(p, 0.8);
        p = Geometry.clamp(p, 0.1, 3.0);
        if (myEnergy - p < 1.5) p = Math.max(0.1, myEnergy - 1.5);
        return p;
    }

    private boolean teammateCrowdingTarget(double myX, double myY, Enemy target, int turn) {
        double myAng = Geometry.angleTo(target.x, target.y, myX, myY);
        for (TeamPos tp : teammates.values()) {
            if (turn - tp.turn > 90) continue;
            double tpx = Geometry.clamp(tp.predX(turn), 20, getArenaWidth() - 20);
            double tpy = Geometry.clamp(tp.predY(turn), 20, getArenaHeight() - 20);
            if (Geometry.dist(tpx, tpy, target.x, target.y) > 80.0) continue;
            double tpAng = Geometry.angleTo(target.x, target.y, tpx, tpy);
            if (Math.abs(Geometry.diff(myAng, tpAng)) < 42.0) return true;
        }
        return false;
    }

    private boolean lineBlockedByTeammate(double sx, double sy, double angle, double range, int turn) {
        double rad = Math.toRadians(angle);
        double dx = Math.cos(rad), dy = Math.sin(rad);
        for (TeamPos tp : teammates.values()) {
            if (turn - tp.turn > 90) continue;
            double rx = tp.predX(turn) - sx, ry = tp.predY(turn) - sy;
            double proj = rx * dx + ry * dy;
            if (proj > 5.0 && proj < range - 10.0) {
                double perp = Math.abs(-rx * dy + ry * dx);
                if (perp < 34.0) return true;
            }
        }
        return false;
    }

    private static int bestModel(Enemy en) {
        if (en.scanCount < 2) {
            if (Math.abs(en.speed) < 0.5) return 0;
            if (Math.abs(en.angVel) > 1.0) return 2;
            return 1;
        }
        int best = 1;
        if (en.modelErr[0] < en.modelErr[best]) best = 0;
        if (en.modelErr[2] < en.modelErr[best] && Math.abs(en.angVel) > 0.25) best = 2;
        return best;
    }

    /** Predicts an enemy position t turns after its last local snapshot. */
    private static double[] predictFrom(double x, double y, double dir, double speed, double angVel,
                                        int model, double t) {
        double px = x, py = y, pd = dir;
        if (model == 0 || Math.abs(speed) < 0.01) {
            return new double[]{px, py, pd};
        }
        if (model == 1) {
            double rad = Math.toRadians(dir);
            px += Math.cos(rad) * speed * t;
            py += Math.sin(rad) * speed * t;
            return new double[]{px, py, pd};
        }
        int full = (int) Math.floor(t);
        double rem = t - full;
        for (int i = 0; i < full; i++) {
            double rad = Math.toRadians(pd);
            px += Math.cos(rad) * speed;
            py += Math.sin(rad) * speed;
            pd = Geometry.norm(pd + angVel);
        }
        double rad = Math.toRadians(pd);
        px += Math.cos(rad) * speed * rem;
        py += Math.sin(rad) * speed * rem;
        return new double[]{px, py, pd};
    }

    /** Server speed transition rule (MathKt.calcNewBotSpeed). */
    private static double calcNewSpeed(double speed, double target) {
        target = Geometry.clamp(target, -8.0, 8.0);
        if (speed < 0.0) return -calcNewSpeed(-speed, -target);
        if (speed > 0.0) {
            if (Math.signum(speed) == Math.signum(target)) {
                double diff = target - speed;
                if (diff >= 0.0) return Math.min(8.0, speed + Math.min(diff, 1.0));
                return Math.max(-8.0, speed + Math.max(diff, -2.0));
            }
            if (target == 0.0) return 0.0;
            return speed / 2.0 - 1.0;
        }
        double diff = target - speed;
        double step = Math.min(Math.abs(diff), 1.0);
        if (diff >= 0.0) return Math.min(8.0, speed + step);
        return Math.max(-8.0, speed - step);
    }
}
