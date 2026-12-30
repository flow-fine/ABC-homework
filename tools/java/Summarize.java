import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;

import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.List;

/** Summarizes EvalRunner JSON files (one row per file plus an aggregate row). */
public final class Summarize {
    public static void main(String[] args) throws Exception {
        int files = 0, rounds = 0, wins = 0, unfinished = 0;
        double sumC = 0, sumO = 0, sumDur = 0;
        long totalSkipped = 0, maxPeak = 0;
        System.out.printf("%-22s %-9s %4s %4s %6s %6s %6s %6s %7s %5s %7s %8s%n",
                "label", "opponent", "map", "rd", "C_avg", "O_avg", "margin", "win%", "dur_s", "skip", "peakMB", "ok");
        for (String f : args) {
            Path p = Path.of(f);
            if (!Files.isRegularFile(p)) continue;
            JsonObject o = JsonParser.parseString(Files.readString(p, StandardCharsets.UTF_8)).getAsJsonObject();
            String label = str(o, "label");
            int w = o.has("arenaWidth") ? o.get("arenaWidth").getAsInt() : 0;
            int h = o.has("arenaHeight") ? o.get("arenaHeight").getAsInt() : 0;
            boolean ok = o.has("finished") && o.get("finished").getAsBoolean();
            long dur = o.has("durationMs") ? o.get("durationMs").getAsLong() : 0;
            long skip = o.has("skippedTurns") ? o.get("skippedTurns").getAsLong() : 0;
            long peak = o.has("maxPeakWorkingSetBytes") ? o.get("maxPeakWorkingSetBytes").getAsLong() : 0;
            String opp = "?";
            double cSum = 0, oSum = 0, prevC = 0, prevO = 0;
            int nRounds = 0, wRounds = 0;
            if (o.has("roundEndedEvents")) {
                for (JsonElement re : o.getAsJsonArray("roundEndedEvents")) {
                    JsonObject r = re.getAsJsonObject();
                    if (!r.has("results")) continue;
                    JsonArray res = r.getAsJsonArray("results");
                    Double c = null, other = null;
                    for (JsonElement e : res) {
                        JsonObject ro = e.getAsJsonObject();
                        String name = str(ro, "name");
                        double score = ro.has("totalScore") ? ro.get("totalScore").getAsDouble() : 0;
                        if ("Challenger".equals(name)) c = score;
                        else { other = score; opp = name; }
                    }
                    if (c != null && other != null) {
                        double cDelta = c >= prevC ? c - prevC : c;
                        double oDelta = other >= prevO ? other - prevO : other;
                        prevC = c; prevO = other;
                        cSum += cDelta; oSum += oDelta; nRounds++;
                        if (cDelta > oDelta) wRounds++;
                    }
                }
            }
            double cAvg = nRounds > 0 ? cSum / nRounds : 0;
            double oAvg = nRounds > 0 ? oSum / nRounds : 0;
            double winPct = nRounds > 0 ? 100.0 * wRounds / nRounds : 0;
            System.out.printf("%-22s %-9s %4dx%-4d %4d %6.1f %6.1f %+6.1f %5.1f%% %7.1f %5d %7.1f %8s%n",
                    label, opp, w, h, nRounds, cAvg, oAvg, cAvg - oAvg, winPct, dur / 1000.0, skip, peak / 1048576.0,
                    ok ? "yes" : "NO");
            files++; rounds += nRounds; wins += wRounds; sumC += cSum; sumO += oSum; sumDur += dur;
            totalSkipped += skip; maxPeak = Math.max(maxPeak, peak);
            if (!ok) unfinished++;
        }
        if (files > 0 && rounds > 0) {
            System.out.printf("TOTAL files=%d rounds=%d wins=%d winRate=%.1f%% C_avg=%.1f O_avg=%.1f margin=%+.1f dur_avg=%.1fs skipped=%d maxPeak=%.1fMB unfinished=%d%n",
                    files, rounds, wins, 100.0 * wins / rounds, sumC / rounds, sumO / rounds, (sumC - sumO) / rounds,
                    sumDur / 1000.0 / files, totalSkipped, maxPeak / 1048576.0, unfinished);
        }
    }

    private static String str(JsonObject o, String k) {
        return o.has(k) && !o.get(k).isJsonNull() ? o.get(k).getAsString() : "";
    }
}
