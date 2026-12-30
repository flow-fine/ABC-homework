import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.HashMap;
import java.util.Map;

/** Prints a compact battle timeline and per-bot damage statistics from an EvalRunner JSON. */
public final class BattleAnalysis {
    public static void main(String[] args) throws Exception {
        JsonObject o = JsonParser.parseString(Files.readString(Path.of(args[0]), StandardCharsets.UTF_8)).getAsJsonObject();
        Map<Integer, String> names = new HashMap<>();
        Map<Integer, Integer> team = new HashMap<>();
        if (o.has("participants")) {
            for (JsonElement e : o.getAsJsonArray("participants")) {
                JsonObject p = e.getAsJsonObject();
                int id = p.get("id").getAsInt();
                names.put(id, p.get("name").getAsString());
                team.put(id, p.has("teamId") ? p.get("teamId").getAsInt() : 0);
            }
        }
        Map<String, Double> dealtBullet = new HashMap<>();
        Map<String, Double> takenBullet = new HashMap<>();
        Map<String, Integer> deaths = new HashMap<>();
        Map<String, Integer> shots = new HashMap<>();
        Map<String, Integer> hits = new HashMap<>();
        Map<Integer, Double> teamBulletDealt = new HashMap<>();
        Map<Integer, Double> teamBulletTaken = new HashMap<>();
        Map<Integer, Integer> teamShots = new HashMap<>();
        Map<Integer, Integer> teamHits = new HashMap<>();
        int friendlyHits = 0;
        double friendlyDmg = 0;
        Map<String, Integer> friendlyPairs = new HashMap<>();
        if (o.has("roundEndedEvents")) {
            for (JsonElement re : o.getAsJsonArray("roundEndedEvents")) {
                JsonObject r = re.getAsJsonObject();
                System.out.println("ROUND " + r.get("roundNumber").getAsInt() + " turns=" + r.get("turnNumber").getAsInt());
                for (JsonElement e : r.getAsJsonArray("results")) {
                    JsonObject ro = e.getAsJsonObject();
                    System.out.printf("  %-12s rank=%d total=%d surv=%d last=%d bDmg=%d bKill=%d rDmg=%d rKill=%d%n",
                            ro.get("name").getAsString(), ro.get("rank").getAsInt(), ro.get("totalScore").getAsInt(),
                            ro.get("survival").getAsInt(), ro.get("lastSurvivorBonus").getAsInt(),
                            ro.get("bulletDamage").getAsInt(), ro.get("bulletKillBonus").getAsInt(),
                            ro.get("ramDamage").getAsInt(), ro.get("ramKillBonus").getAsInt());
                }
            }
        }
        if (o.has("battleEvents")) {
            JsonArray evs = o.getAsJsonArray("battleEvents");
            for (JsonElement e : evs) {
                JsonObject ev = e.getAsJsonObject();
                String type = ev.get("type").getAsString();
                int turn = ev.get("turn").getAsInt();
                if ("BotDeathEvent".equals(type)) {
                    int v = ev.get("victimId").getAsInt();
                    deaths.merge(names.getOrDefault(v, "?" + v), 1, Integer::sum);
                    System.out.println("DEATH turn=" + turn + " " + names.getOrDefault(v, "?" + v) + " (team " + team.get(v) + ")");
                } else if ("BulletFiredEvent".equals(type)) {
                    int own = ev.has("ownerId") ? ev.get("ownerId").getAsInt() : -1;
                    shots.merge(names.getOrDefault(own, "?" + own), 1, Integer::sum);
                    teamShots.merge(team.getOrDefault(own, -1), 1, Integer::sum);
                } else if ("BulletHitBotEvent".equals(type)) {
                    int v = ev.get("victimId").getAsInt();
                    int own = ev.has("ownerId") ? ev.get("ownerId").getAsInt() : -1;
                    double dmg = ev.has("damage") ? ev.get("damage").getAsDouble() : 0;
                    String on = names.getOrDefault(own, "?" + own);
                    String vn = names.getOrDefault(v, "?" + v);
                    dealtBullet.merge(on, dmg, Double::sum);
                    takenBullet.merge(vn, dmg, Double::sum);
                    hits.merge(on, 1, Integer::sum);
                    teamBulletDealt.merge(team.getOrDefault(own, -1), dmg, Double::sum);
                    teamBulletTaken.merge(team.getOrDefault(v, -1), dmg, Double::sum);
                    teamHits.merge(team.getOrDefault(own, -1), 1, Integer::sum);
                    if (team.getOrDefault(own, -1).equals(team.getOrDefault(v, -2))) {
                        friendlyHits++;
                        friendlyDmg += dmg;
                        friendlyPairs.merge(on + "->" + vn, 1, Integer::sum);
                    }
                }
            }
        }
        System.out.println("Deaths: " + deaths);
        System.out.println("Friendly bullet hits=" + friendlyHits + " dmg=" + friendlyDmg + " pairs=" + friendlyPairs);
        System.out.println("Bullet dealt: " + dealtBullet);
        System.out.println("Bullet taken: " + takenBullet);
        System.out.println("Shots: " + shots);
        System.out.println("Hits: " + hits);
        System.out.println("Team bullet dealt: " + teamBulletDealt);
        System.out.println("Team bullet taken: " + teamBulletTaken);
        System.out.println("Team shots: " + teamShots + " hits: " + teamHits);
    }
}
