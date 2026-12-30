import com.google.gson.Gson;
import com.google.gson.GsonBuilder;
import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;

import java.io.BufferedReader;
import java.io.BufferedWriter;
import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.lang.reflect.Field;
import java.io.InputStreamReader;
import java.io.OutputStreamWriter;
import java.net.Socket;
import java.net.URI;
import java.net.http.HttpClient;
import java.net.http.WebSocket;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.time.Duration;
import java.time.Instant;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.UUID;
import java.util.concurrent.BlockingQueue;
import java.util.concurrent.CompletionStage;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.LinkedBlockingQueue;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicInteger;

/**
 * Headless battle runner for Robocode Tank Royale 1.6.0.
 * Starts the official server and booter, joins as controller, starts a game,
 * and records the official result plus skipped-turn and memory statistics.
 */
public final class EvalRunner {
    private static final Gson GSON = new GsonBuilder().serializeNulls().create();

    private static final class WsController implements WebSocket.Listener {
        final BlockingQueue<JsonObject> queue = new LinkedBlockingQueue<>();
        final StringBuilder partial = new StringBuilder();
        volatile WebSocket socket;

        @Override
        public void onOpen(WebSocket webSocket) {
            this.socket = webSocket;
            webSocket.request(1);
        }

        @Override
        public CompletionStage<?> onText(WebSocket webSocket, CharSequence data, boolean last) {
            partial.append(data);
            if (last) {
                String text = partial.toString();
                partial.setLength(0);
                try {
                    JsonElement el = JsonParser.parseString(text);
                    if (el.isJsonObject()) queue.add(el.getAsJsonObject());
                } catch (Exception ignored) {
                }
            }
            webSocket.request(1);
            return null;
        }

        @Override
        public CompletionStage<?> onClose(WebSocket webSocket, int statusCode, String reason) {
            return null;
        }

        @Override
        public void onError(WebSocket webSocket, Throwable error) {
            System.err.println("[controller] websocket error: " + error);
        }

        void send(JsonObject obj) {
            socket.sendText(GSON.toJson(obj), true).join();
        }
    }

    private static String arg(Map<String, String> a, String key, String def) {
        return a.getOrDefault(key, def);
    }

    private static int argInt(Map<String, String> a, String key, int def) {
        return Integer.parseInt(a.getOrDefault(key, String.valueOf(def)));
    }

    private static void drain(InputStream in, Path logFile, List<String> keep) {
        try (BufferedReader r = new BufferedReader(new InputStreamReader(in, StandardCharsets.UTF_8));
             BufferedWriter w = Files.newBufferedWriter(logFile, StandardCharsets.UTF_8)) {
            String line;
            while ((line = r.readLine()) != null) {
                w.write(line);
                w.newLine();
                w.flush();
                if (keep != null) synchronized (keep) {
                    keep.add(line);
                    keep.notifyAll();
                }
            }
        } catch (IOException ignored) {
        }
    }

    private static JsonObject obj(Object... kv) {
        JsonObject o = new JsonObject();
        for (int i = 0; i + 1 < kv.length; i += 2) {
            String k = (String) kv[i];
            Object v = kv[i + 1];
            if (v == null) o.add(k, null);
            else if (v instanceof JsonElement) o.add(k, (JsonElement) v);
            else if (v instanceof Number) o.addProperty(k, (Number) v);
            else if (v instanceof Boolean) o.addProperty(k, (Boolean) v);
            else o.addProperty(k, String.valueOf(v));
        }
        return o;
    }

    private static long peakMemory(long pid) {
        try {
            Process p = new ProcessBuilder("powershell", "-NoProfile", "-Command",
                    "(Get-Process -Id " + pid + " -ErrorAction SilentlyContinue).PeakWorkingSet64")
                    .redirectErrorStream(true).start();
            String s = new String(p.getInputStream().readAllBytes(), StandardCharsets.UTF_8).trim();
            p.waitFor(5, TimeUnit.SECONDS);
            if (s.isEmpty()) return -1;
            return Long.parseLong(s.split("\\s+")[0]);
        } catch (Exception e) {
            return -1;
        }
    }

    private static void stopProcess(Process p) {
        if (p == null) return;
        try {
            p.descendants().forEach(ProcessHandle::destroyForcibly);
            p.destroy();
            if (!p.waitFor(3, TimeUnit.SECONDS)) p.destroyForcibly();
        } catch (Exception ignored) {
        }
    }

    private static void forceTcpLoopbackPipes() {
        try {
            Field f = Class.forName("sun.nio.ch.PipeImpl").getDeclaredField("noUnixDomainSockets");
            f.setAccessible(true);
            f.setBoolean(null, true);
        } catch (Throwable ignored) {
        }
    }

    public static void main(String[] args) throws Exception {
        forceTcpLoopbackPipes();
        Map<String, String> a = new LinkedHashMap<>();
        for (int i = 0; i < args.length; i++) {
            if (args[i].startsWith("--")) {
                if (i + 1 < args.length && !args[i + 1].startsWith("--")) a.put(args[i].substring(2), args[++i]);
                else a.put(args[i].substring(2), "true");
            }
        }
        Path java = Path.of(arg(a, "java", "java")).toAbsolutePath();
        Path serverJar = Path.of(arg(a, "server-jar", "")).toAbsolutePath();
        Path booterJar = Path.of(arg(a, "booter-jar", "")).toAbsolutePath();
        Path out = Path.of(arg(a, "out", "result.json")).toAbsolutePath();
        Path logDir = Path.of(arg(a, "log-dir", "logs")).toAbsolutePath();
        Files.createDirectories(logDir);
        Files.createDirectories(out.getParent());

        int port = argInt(a, "port", 7654);
        int rounds = argInt(a, "rounds", 3);
        int width = argInt(a, "width", 800);
        int height = argInt(a, "height", 600);
        int tps = argInt(a, "tps", 30);
        int botCount = argInt(a, "bot-count", 6);
        int minParticipants = argInt(a, "min-participants", botCount);
        int maxParticipants = argInt(a, "max-participants", botCount);
        int gameTimeoutSec = argInt(a, "game-timeout", 600);
        String gameType = arg(a, "game-type", "custom");
        String label = arg(a, "label", "battle");
        String[] bootDirs = arg(a, "boot-dirs", "").split(";");

        Instant started = Instant.now();
        Process server = null, booter = null;
        Path serverLog = logDir.resolve(label + ".server.log");
        Path booterLog = logDir.resolve(label + ".booter.log");
        JsonObject summary = new JsonObject();
        summary.addProperty("label", label);
        summary.addProperty("startedAt", started.toString());
        summary.addProperty("gameType", gameType);
        summary.addProperty("arenaWidth", width);
        summary.addProperty("arenaHeight", height);
        summary.addProperty("tps", tps);
        summary.addProperty("numberOfRounds", rounds);
        JsonArray bootDirsJson = new JsonArray();
        for (String d : bootDirs) if (!d.isBlank()) bootDirsJson.add(d.trim());
        summary.add("bootDirs", bootDirsJson);

        try {
            String toolsCp = new File(EvalRunner.class.getProtectionDomain().getCodeSource().getLocation().toURI()).getAbsolutePath();
            List<String> serverCmd = new ArrayList<>(List.of(
                    java.toString(), "--add-opens", "java.base/sun.nio.ch=ALL-UNNAMED",
                    "-Xmx256m", "-cp", toolsCp + File.pathSeparator + serverJar,
                    "challenger.Launcher", "dev.robocode.tankroyale.server.MainKt",
                    "-p", String.valueOf(port), "-g", "custom,1v1,melee,classic",
                    "-t", String.valueOf(tps), "--no-debug-mode", "--no-breakpoint-mode"));
            server = new ProcessBuilder(serverCmd).redirectErrorStream(true).start();
            final Process fServer = server;
            Thread serverGobbler = new Thread(() -> drain(fServer.getInputStream(), serverLog, null), "server-log");
            serverGobbler.setDaemon(true);
            serverGobbler.start();

            boolean up = false;
            long deadline = System.currentTimeMillis() + 20000;
            while (System.currentTimeMillis() < deadline) {
                try (Socket s = new Socket("127.0.0.1", port)) {
                    up = true;
                    break;
                } catch (IOException e) {
                    Thread.sleep(150);
                }
            }
            if (!up) throw new IllegalStateException("server did not open port " + port);

            WsController ctl = new WsController();
            HttpClient http = HttpClient.newBuilder().connectTimeout(Duration.ofSeconds(10)).build();
            WebSocket ws = http.newWebSocketBuilder()
                    .buildAsync(URI.create("ws://127.0.0.1:" + port + "/"), ctl).get(10, TimeUnit.SECONDS);

            JsonObject serverHandshake = null;
            deadline = System.currentTimeMillis() + 10000;
            while (System.currentTimeMillis() < deadline && serverHandshake == null) {
                JsonObject m = ctl.queue.poll(200, TimeUnit.MILLISECONDS);
                if (m != null && "ServerHandshake".equals(str(m, "type"))) serverHandshake = m;
            }
            if (serverHandshake == null) throw new IllegalStateException("no ServerHandshake");
            summary.add("serverHandshake", serverHandshake);
            // The server rejects any handshake whose sessionId was not generated by it.
            String sessionId = str(serverHandshake, "sessionId");
            JsonObject handshake = obj("type", "ControllerHandshake", "sessionId", sessionId,
                    "name", "ChallengerEval", "version", "1.0", "author", "Challenger");
            ctl.send(handshake);

            ProcessBuilder pb = new ProcessBuilder(new String[]{
                    java.toString(), "--add-opens", "java.base/sun.nio.ch=ALL-UNNAMED",
                    "-Xmx128m", "-cp", toolsCp + File.pathSeparator + booterJar,
                    "challenger.Launcher", "dev.robocode.tankroyale.booter.MainKt", "boot"});
            List<String> cmd = new ArrayList<>(pb.command());
            for (String d : bootDirs) if (!d.isBlank()) cmd.add(d.trim());
            pb.command(cmd);
            pb.environment().put("SERVER_URL", "ws://127.0.0.1:" + port);
            pb.environment().put("CHALLENGER_JAVA", java.toString());
            pb.redirectErrorStream(true);
            booter = pb.start();
            final Process fBooter = booter;
            Thread booterGobbler = new Thread(() -> drain(fBooter.getInputStream(), booterLog, null), "booter-log");
            booterGobbler.setDaemon(true);
            booterGobbler.start();

            // Collect bot list until the expected number of bots connected.
            List<JsonObject> latestBots = new ArrayList<>();
            long botDeadline = System.currentTimeMillis() + 30000;
            while (System.currentTimeMillis() < botDeadline) {
                JsonObject m = ctl.queue.poll(200, TimeUnit.MILLISECONDS);
                if (m == null) continue;
                String type = str(m, "type");
                if ("BotListUpdate".equals(type) && m.has("bots")) {
                    latestBots.clear();
                    for (JsonElement e : m.getAsJsonArray("bots")) latestBots.add(e.getAsJsonObject());
                    if (latestBots.size() >= botCount) break;
                } else if ("GameAbortedEvent".equals(type)) {
                    throw new IllegalStateException("game aborted before start: " + m);
                }
            }
            if (latestBots.size() < botCount) {
                throw new IllegalStateException("only " + latestBots.size() + "/" + botCount + " bots connected");
            }

            JsonArray addresses = new JsonArray();
            JsonArray botInfos = new JsonArray();
            for (int i = 0; i < latestBots.size() && i < botCount; i++) {
                JsonObject b = latestBots.get(i);
                botInfos.add(obj("name", str(b, "name"), "teamName", str(b, "teamName"),
                        "teamId", b.has("teamId") && !b.get("teamId").isJsonNull() ? b.get("teamId").getAsInt() : null,
                        "host", str(b, "host"), "port", b.get("port").getAsInt(),
                        "sessionId", str(b, "sessionId")));
                addresses.add(obj("host", str(b, "host"), "port", b.get("port").getAsInt()));
            }
            summary.add("bots", botInfos);

            JsonObject setup = obj(
                    "gameType", gameType,
                    "arenaWidth", width, "isArenaWidthLocked", true,
                    "arenaHeight", height, "isArenaHeightLocked", true,
                    "minNumberOfParticipants", minParticipants, "isMinNumberOfParticipantsLocked", true,
                    "maxNumberOfParticipants", maxParticipants, "isMaxNumberOfParticipantsLocked", true,
                    "numberOfRounds", rounds, "isNumberOfRoundsLocked", true,
                    "gunCoolingRate", 0.1, "isGunCoolingRateLocked", true,
                    "maxInactivityTurns", 450, "isMaxInactivityTurnsLocked", true,
                    "turnTimeout", 30000, "isTurnTimeoutLocked", true,
                    "readyTimeout", 10000, "isReadyTimeoutLocked", true,
                    "defaultTurnsPerSecond", tps);
            JsonObject start = obj("type", "StartGame", "gameSetup", setup, "botAddresses", addresses, "debugMode", false);
            ctl.send(start);

            JsonArray roundResults = new JsonArray();
            JsonArray battleEvents = new JsonArray();
            JsonObject finalResults = null;
            JsonArray participants = null;
            JsonObject lastTick = null;
            AtomicInteger skipped = new AtomicInteger();
            AtomicBoolean skippedEvent = new AtomicBoolean(false);
            AtomicInteger maxTurn = new AtomicInteger();
            Map<String, Integer> skippedByBot = new ConcurrentHashMap<>();
            long gameDeadline = System.currentTimeMillis() + gameTimeoutSec * 1000L;
            boolean finished = false;
            String abortReason = null;
            while (System.currentTimeMillis() < gameDeadline) {
                JsonObject m = ctl.queue.poll(250, TimeUnit.MILLISECONDS);
                if (m == null) {
                    if (!fServer.isAlive()) {
                        abortReason = "server process exited";
                        break;
                    }
                    continue;
                }
                String type = str(m, "type");
                switch (type) {
                    case "GameStartedEventForObserver":
                        if (m.has("participants")) participants = m.getAsJsonArray("participants");
                        break;
                    case "RoundStartedEvent":
                        break;
                    case "TickEventForObserver":
                        lastTick = m;
                        if (m.has("events")) {
                            int tn = m.has("turnNumber") ? m.get("turnNumber").getAsInt() : -1;
                            for (JsonElement ev : m.getAsJsonArray("events")) {
                                if (!ev.isJsonObject()) continue;
                                JsonObject eo = ev.getAsJsonObject();
                                String et = str(eo, "type");
                                if ("SkippedTurnEvent".equals(et)) {
                                    skipped.incrementAndGet();
                                    skippedEvent.set(true);
                                    String bid = eo.has("botId") ? eo.get("botId").getAsString() : "unknown";
                                    skippedByBot.merge(bid, 1, Integer::sum);
                                } else if (battleEvents.size() < 4000 && ("BotDeathEvent".equals(et) || "BotHitBotEvent".equals(et) || "BotHitWallEvent".equals(et) || "BulletHitBotEvent".equals(et) || "BulletHitWallEvent".equals(et) || "BulletFiredEvent".equals(et))) {
                                    JsonObject rec = new JsonObject();
                                    rec.addProperty("turn", tn);
                                    rec.addProperty("type", et);
                                    if (eo.has("victimId")) rec.add("victimId", eo.get("victimId"));
                                    if (eo.has("botId")) rec.add("botId", eo.get("botId"));
                                    if (eo.has("damage")) rec.add("damage", eo.get("damage"));
                                    if (eo.has("rammed")) rec.add("rammed", eo.get("rammed"));
                                    if (eo.has("bullet") && eo.get("bullet").isJsonObject()) {
                                        JsonObject bo = eo.getAsJsonObject("bullet");
                                        if (bo.has("ownerId")) rec.add("ownerId", bo.get("ownerId"));
                                        if (bo.has("power")) rec.add("power", bo.get("power"));
                                    }
                                    battleEvents.add(rec);
                                }
                            }
                        }
                        break;
                    case "RoundEndedEventForObserver":
                        roundResults.add(m);
                        if (m.has("turnNumber")) maxTurn.accumulateAndGet(m.get("turnNumber").getAsInt(), Math::max);
                        break;
                    case "GameEndedEventForObserver":
                        finalResults = m;
                        finished = true;
                        break;
                    case "GameAbortedEvent":
                        abortReason = "GameAbortedEvent";
                        break;
                    default:
                        break;
                }
                if (finished || abortReason != null) break;
            }
            // allow remaining round-ended messages to arrive
            if (finished) {
                try { Thread.sleep(150); } catch (InterruptedException ignored) {}
                JsonObject extra;
                while ((extra = ctl.queue.poll()) != null) {
                    if ("RoundEndedEventForObserver".equals(str(extra, "type"))) roundResults.add(extra);
                }
            }

            summary.addProperty("finished", finished);
            if (abortReason != null) summary.addProperty("abortReason", abortReason);
            if (participants != null) summary.add("participants", participants);
            summary.add("roundEndedEvents", roundResults);
            summary.add("battleEvents", battleEvents);
            if (finalResults != null) summary.add("final", finalResults);
            summary.addProperty("skippedTurns", skipped.get());
            summary.addProperty("skippedTurnEventsPresent", skippedEvent.get());
            summary.add("skippedByBot", GSON.toJsonTree(skippedByBot));
            summary.addProperty("maxTurnSeen", maxTurn.get());

            // Query bot peak working set before shutting down the booter.
            JsonObject peaks = new JsonObject();
            try {
                List<String> lines = Files.readAllLines(booterLog, StandardCharsets.UTF_8);
                for (String line : lines) {
                    int semi = line.indexOf(';');
                    if (semi > 0) {
                        String pidStr = line.substring(0, semi).trim();
                        if (pidStr.matches("\\d+")) {
                            long pid = Long.parseLong(pidStr);
                            long peak = peakMemory(pid);
                            peaks.addProperty(line.substring(semi + 1).trim(), peak);
                        }
                    }
                }
            } catch (Exception ignored) {
            }
            summary.add("peakWorkingSetBytesByBotDir", peaks);
            long maxPeak = 0;
            for (Map.Entry<String, JsonElement> en : peaks.entrySet()) {
                maxPeak = Math.max(maxPeak, en.getValue().getAsLong());
            }
            summary.addProperty("maxPeakWorkingSetBytes", maxPeak);
            summary.addProperty("durationMs", Duration.between(started, Instant.now()).toMillis());

            try (BufferedWriter w = new BufferedWriter(new OutputStreamWriter(booter.getOutputStream(), StandardCharsets.UTF_8))) {
                w.write("quit\n");
                w.flush();
            } catch (Exception ignored) {
            }
            try { ws.sendClose(WebSocket.NORMAL_CLOSURE, "done").get(2, TimeUnit.SECONDS); } catch (Exception ignored) {}
        } catch (Exception ex) {
            summary.addProperty("finished", false);
            summary.addProperty("error", ex.toString());
            ex.printStackTrace();
        } finally {
            stopProcess(booter);
            stopProcess(server);
            Files.writeString(out, new GsonBuilder().setPrettyPrinting().create().toJson(summary), StandardCharsets.UTF_8);
            System.out.println("WROTE " + out);
        }
    }

    private static String str(JsonObject o, String key) {
        if (o == null || !o.has(key) || o.get(key).isJsonNull()) return null;
        return o.get(key).getAsString();
    }
}
