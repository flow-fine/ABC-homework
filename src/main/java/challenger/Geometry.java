package challenger;

/** Small geometry and game-formula helpers shared by the team bots. */
public final class Geometry {
    private Geometry() {}

    public static double norm(double a) {
        a %= 360.0;
        if (a < 0) a += 360.0;
        return a;
    }

    /** Relative angle from a to b in [-180, 180). */
    public static double diff(double a, double b) {
        double d = (b - a) % 360.0;
        if (d >= 180.0) d -= 360.0;
        if (d < -180.0) d += 360.0;
        return d;
    }

    public static double clamp(double v, double lo, double hi) {
        return v < lo ? lo : (v > hi ? hi : v);
    }

    public static double angleTo(double x1, double y1, double x2, double y2) {
        return norm(Math.toDegrees(Math.atan2(y2 - y1, x2 - x1)));
    }

    public static double dist(double x1, double y1, double x2, double y2) {
        return Math.hypot(x2 - x1, y2 - y1);
    }

    public static double bulletSpeed(double power) {
        return 20.0 - 3.0 * power;
    }

    public static double bulletDamage(double power) {
        double p = clamp(power, 0.1, 3.0);
        return p < 1.0 ? 4.0 * p : 6.0 * p - 2.0;
    }

    public static double gunHeat(double power) {
        return 1.0 + power / 5.0;
    }

    public static double maxTurnRate(double speed) {
        return 10.0 - 0.75 * Math.min(8.0, Math.abs(speed));
    }

    public static double sign(double v) {
        return v > 0 ? 1.0 : (v < 0 ? -1.0 : 0.0);
    }
}
