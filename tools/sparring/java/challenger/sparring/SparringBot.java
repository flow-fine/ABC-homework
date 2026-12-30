package challenger.sparring;

import dev.robocode.tankroyale.botapi.Bot;
import dev.robocode.tankroyale.botapi.BotInfo;
import dev.robocode.tankroyale.botapi.events.RoundStartedEvent;
import dev.robocode.tankroyale.botapi.events.ScannedBotEvent;
import dev.robocode.tankroyale.botapi.events.TeamMessageEvent;
import dev.robocode.tankroyale.botapi.events.TickEvent;
import java.util.HashMap;
import java.util.Map;

/**
 * Configurable sparring opponent used only by the local evaluation tools.
 * The fighting style is selected from the BOT_NAME environment variable.
 */
public class SparringBot extends Bot {
    private static final String[] STYLES = {"Rusher", "Orbiter", "Sniper", "Focus", "Evader", "Rammer", "Flanker"};

    private static String resolveName() {
        String n = System.getenv("BOT_NAME");
        return (n == null || n.isBlank()) ? "SparringRusher" : n;
    }

    private static String resolveStyle(String name) {
        for (String s : STYLES) if (name.contains(s)) return s;
        return "Rusher";
    }

    private static BotInfo info(String name, String style) {
        return BotInfo.builder()
                .setName(name)
                .setVersion("0.1.0")
                .addAuthor("ChallengerSparring")
                .setDescription("Sparring opponent (" + style + ")")
                .setPlatform("Java 17")
                .setProgrammingLang("Java")
                .addGameType("custom")
                .addGameType("melee")
                .addGameType("1v1")
                .addGameType("classic")
                .build();
    }

    private static final class Enemy {
        int id;
        double x, y, dir, speed, energy;
        int turn = -9999;
    }

    private final String style;
    private final Map<Integer, Enemy> enemies = new HashMap<>();
    private int targetId = -1;
    private int msgCount = 0;
    private int orbit = 1;

    public static void main(String[] args) {
        ChallengerSparringLauncher.forceTcpLoopbackPipes();
        new SparringBot().start();
    }

    public SparringBot() {
        this(resolveName());
    }

    private SparringBot(String name) {
        super(info(name, resolveStyle(name)));
        this.style = resolveStyle(name);
    }

    @Override
    @SuppressWarnings({"unchecked", "rawtypes"})
    public void run() {
        setAdjustGunForBodyTurn(true);
        setAdjustRadarForGunTurn(true);
        setAdjustRadarForBodyTurn(true);
        setEventPriority((Class) TickEvent.class, 0);
        while (isRunning()) go();
    }

    @Override
    public void onRoundStarted(RoundStartedEvent e) {
        enemies.clear();
        targetId = -1;
        msgCount = 0;
    }

    @Override
    public void onScannedBot(ScannedBotEvent e) {
        int id = e.getScannedBotId();
        if (id == getMyId() || isTeammate(id)) return;
        Enemy en = enemies.computeIfAbsent(id, k -> new Enemy());
        en.id = id;
        en.x = e.getX();
        en.y = e.getY();
        en.dir = e.getDirection();
        en.speed = e.getSpeed();
        en.energy = e.getEnergy();
        en.turn = getTurnNumber();
    }

    @Override
    public void onTeamMessage(TeamMessageEvent e) {
        Object raw = e.getMessage();
        if (!(raw instanceof String)) return;
        String msg = (String) raw;
        if (!msg.startsWith("S|")) return;
        for (String ent : msg.substring(2).split(";")) {
            String[] f = ent.split(",");
            if (f.length < 7) continue;
            try {
                int id = Integer.parseInt(f[0]);
                if (id == getMyId() || isTeammate(id)) continue;
                int t = Integer.parseInt(f[6]);
                Enemy en = enemies.computeIfAbsent(id, k -> new Enemy());
                if (t >= en.turn) {
                    en.id = id;
                    en.x = Double.parseDouble(f[1]);
                    en.y = Double.parseDouble(f[2]);
                    en.dir = Double.parseDouble(f[3]);
                    en.speed = Double.parseDouble(f[4]);
                    en.energy = Double.parseDouble(f[5]);
                    en.turn = t;
                }
            } catch (RuntimeException ignored) {
            }
        }
    }

    @Override
    public void onTick(TickEvent e) {
        if (!isRunning()) return;
        int turn = getTurnNumber();
        double myX = getX(), myY = getY(), myDir = getDirection();
        double gunDir = getGunDirection(), radarDir = getRadarDirection();
        double myEnergy = getEnergy();
        double W = getArenaWidth(), H = getArenaHeight();

        Enemy target = null;
        if ("Focus".equals(style)) {
            double best = Double.MAX_VALUE;
            for (Enemy en : enemies.values()) {
                if (turn - en.turn > 60) continue;
                double sc = en.energy + 0.004 * dist(myX, myY, en.x, en.y) + 0.05 * (turn - en.turn);
                if (sc < best) { best = sc; target = en; }
            }
        } else {
            double best = Double.MAX_VALUE;
            for (Enemy en : enemies.values()) {
                if (turn - en.turn > 40) continue;
                double d = dist(myX, myY, en.x, en.y);
                if (en.id == targetId) d -= 40;
                if (d < best) { best = d; target = en; }
            }
        }
        if (target != null) targetId = target.id;

        if ("Focus".equals(style) && turn % 15 == 0 && msgCount < 60) {
            StringBuilder sb = new StringBuilder("S|");
            boolean first = true;
            for (Enemy en : enemies.values()) {
                if (turn - en.turn > 60) continue;
                if (!first) sb.append(';');
                first = false;
                sb.append(en.id).append(',').append(Math.round(en.x)).append(',').append(Math.round(en.y)).append(',')
                        .append(Math.round(en.dir)).append(',').append(Math.round(en.speed * 10) / 10.0).append(',')
                        .append(Math.round(en.energy * 10) / 10.0).append(',').append(en.turn);
            }
            if (!first) { broadcastTeamMessage(sb.toString()); msgCount++; }
        }

        if (target == null) {
            setRadarTurnRate(45);
            setGunTurnRate(0);
            double cx = W / 2, cy = H / 2;
            double a = angleTo(myX, myY, cx, cy);
            setTurnRate(clamp(diff(myDir, a), -8, 8));
            setTargetSpeed(6);
            return;
        }

        int age = turn - target.turn;
        double[] pp = predict(target, age);
        double a = angleTo(myX, myY, pp[0], pp[1]);
        setRadarTurnRate(clamp(diff(radarDir, a), -45, 45));

        double d = dist(myX, myY, target.x, target.y);
        double power;
        if ("Sniper".equals(style)) power = d < 350 ? 2.0 : 1.5;
        else if ("Rusher".equals(style) || "Rammer".equals(style)) power = d < 200 ? 3.0 : 2.2;
        else if ("Evader".equals(style)) power = 1.2;
        else if ("Flanker".equals(style)) power = target.energy < 45 ? 2.8 : 1.6;
        else power = 2.0;
        if (myEnergy < 15) power = Math.min(power, 0.8);
        power = clamp(power, 0.1, 3.0);
        double bs = 20.0 - 3.0 * power;
        double px = target.x, py = target.y;
        double t = d / bs;
        for (int i = 0; i < 5; i++) {
            pp = predict(target, age + t);
            px = pp[0]; py = pp[1];
            t = dist(myX, myY, px, py) / bs;
        }
        double aim = angleTo(myX, myY, px, py);
        double gerr = diff(gunDir, aim);
        setGunTurnRate(clamp(gerr, -20, 20));
        if (getGunHeat() <= 1e-6 && Math.abs(gerr) < 2.5 && myEnergy > power + 1) setFire(power);

        double pref;
        double orbitBias;
        switch (style) {
            case "Rusher": pref = 80; orbitBias = 0; break;
            case "Rammer": pref = 20; orbitBias = 0; break;
            case "Orbiter": pref = 240; orbitBias = 1; break;
            case "Sniper": pref = 520; orbitBias = 0.15; break;
            case "Evader": pref = 360; orbitBias = 1.4; break;
            case "Flanker": pref = target.energy < 45 ? 60 : 480; orbitBias = 0.5; break;
            default: pref = 300; orbitBias = 0.8; break;
        }
        if (myEnergy < 20 && !"Rammer".equals(style)) pref += 120;
        double desired;
        if ("Rusher".equals(style) || "Rammer".equals(style)) {
            desired = angleTo(myX, myY, target.x, target.y);
        } else {
            double toT = angleTo(myX, myY, target.x, target.y);
            double side = orbit;
            if (turn % 90 == 0) orbit = -orbit;
            if (d > pref + 60) desired = toT;
            else if (d < pref - 60) desired = toT + 180;
            else desired = toT + side * (90 + 25 * Math.sin(turn / 13.0));
        }
        double margin = 80;
        double cx = W / 2, cy = H / 2;
        if (myX < margin || myY < margin || myX > W - margin || myY > H - margin) {
            desired = angleTo(myX, myY, cx, cy);
        }
        double berr = diff(myDir, desired);
        setTurnRate(clamp(berr * 1.5, -8, 8));
        setTargetSpeed(Math.abs(berr) > 60 ? 3.0 : ("Sniper".equals(style) ? 5.0 : 8.0));
    }

    private static double[] predict(Enemy en, double t) {
        double rad = Math.toRadians(en.dir);
        return new double[]{en.x + Math.cos(rad) * en.speed * t, en.y + Math.sin(rad) * en.speed * t};
    }

    private static double norm(double a) {
        a %= 360.0;
        if (a < 0) a += 360.0;
        return a;
    }

    private static double diff(double a, double b) {
        double d = (b - a) % 360.0;
        if (d >= 180.0) d -= 360.0;
        if (d < -180.0) d += 360.0;
        return d;
    }

    private static double clamp(double v, double lo, double hi) {
        return v < lo ? lo : (v > hi ? hi : v);
    }

    private static double angleTo(double x1, double y1, double x2, double y2) {
        return norm(Math.toDegrees(Math.atan2(y2 - y1, x2 - x1)));
    }

    private static double dist(double x1, double y1, double x2, double y2) {
        return Math.hypot(x2 - x1, y2 - y1);
    }
}
