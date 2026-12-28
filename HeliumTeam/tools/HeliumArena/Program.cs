using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

static class HeliumArenaRunner
{
    sealed class WsWire : IDisposable
    {
        readonly ClientWebSocket _ws = new();
        readonly byte[] _buf = new byte[65536];
        readonly CancellationToken _ct;
        public WsWire(CancellationToken ct) => _ct = ct;

        public async Task Connect(Uri uri, string role, string secret)
        {
            _ws.Options.Proxy = null;
            await _ws.ConnectAsync(uri, _ct);
            var hello = await Receive();
            await Send(new
            {
                type = role + "Handshake",
                sessionId = hello.GetProperty("sessionId").GetString(),
                name = "HeliumArena",
                version = "1.0",
                secret
            });
        }

        public Task Send(object obj) =>
            _ws.SendAsync(new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(obj)), WebSocketMessageType.Text, true, _ct);

        public async Task<JsonElement> Receive()
        {
            using var ms = new MemoryStream();
            for (;;)
            {
                var r = await _ws.ReceiveAsync(new ArraySegment<byte>(_buf), _ct);
                if (r.MessageType == WebSocketMessageType.Close) throw new IOException("WebSocket closed");
                ms.Write(_buf, 0, r.Count);
                if (r.EndOfMessage)
                    return JsonSerializer.Deserialize<JsonElement>(ms.GetBuffer().AsSpan(0, (int)ms.Length));
            }
        }

        public void Dispose() => _ws.Dispose();
    }

    static int[][] MakePositions(int width, int height, int seed)
    {
        var rng = new Random(seed ^ (width * 31 + height * 17));
        int[][] pos = new int[6][];
        int minX = 72;
        int maxX = Math.Max(minX + 60, (int)(width * 0.33));
        int marginY = Math.Max(80, height / 6);
        int spanY = Math.Max(120, (height - 2 * marginY) / 2);
        int jitterY = Math.Min(48, spanY / 4);

        for (int i = 0; i < 6; i++)
        {
            int x = rng.Next(minX, maxX);
            int y = marginY + spanY * (i % 3) + rng.Next(-jitterY, jitterY + 1);
            y = Math.Clamp(y, 50, height - 50);
            if ((i >= 3) ^ (seed % 2 == 1)) x = width - x;
            pos[i] = [x, y, rng.Next(360)];
        }
        return pos;
    }

    sealed record MatchResult(
        int ScoreA, int ScoreB, double BulA, double BulB, double SurA, double SurB,
        int Turns, int SkipA, int SkipB,
        double[] PeakWsA, double[] PeakPrivA, double MaxWsB);

    static async Task<MatchResult> RunMatch(
        string javaExe, string serverJar, string dotnetExe,
        int width, int height,
        string teamAPath, string teamAName, string teamAArg,
        string teamBPath, string teamBName, string teamBArg,
        int seed, bool swap)
    {
        string[] names = [$"{teamAName}-A", $"{teamAName}-B", $"{teamAName}-C", $"{teamBName}-A", $"{teamBName}-B", $"{teamBName}-C"];
        string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var procs = new List<Process>();
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));

        try
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            var srvPsi = new ProcessStartInfo(javaExe)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (var a in new[]
            {
                "-Djdk.net.unixdomain.tmpdir=" + serverJar,
                "-Xmx192m", "-XX:ActiveProcessorCount=4",
                "-jar", serverJar,
                "--port", port.ToString(CultureInfo.InvariantCulture),
                "-i", "-t", "-1", "-c", secret, "-b", secret
            }) srvPsi.ArgumentList.Add(a);

            var srv = Process.Start(srvPsi)!;
            srv.BeginOutputReadLine();
            srv.BeginErrorReadLine();
            procs.Add(srv);

            Uri? uri = null;
            for (int i = 0; i < 60 && !srv.HasExited; i++)
            {
                using var tcp = new TcpClient();
                try { await tcp.ConnectAsync(IPAddress.Loopback, port, cts.Token); uri = new Uri($"ws://127.0.0.1:{port}"); break; }
                catch { await Task.Delay(80, cts.Token); }
            }
            if (uri == null) throw new IOException("Tank Royale server failed to start.");

            using var obs = new WsWire(cts.Token);
            using var ctrl = new WsWire(cts.Token);
            await obs.Connect(uri, "Observer", secret);
            await ctrl.Connect(uri, "Controller", secret);

            var starts = MakePositions(width, height, seed);
            if (swap) starts = [.. starts[3..], .. starts[..3]];

            int skipA = 0, skipB = 0;
            for (int i = 0; i < 6; i++)
            {
                bool isA = i < 3;
                string label = names[i];
                string target = isA ? teamAPath : teamBPath;
                ProcessStartInfo psi;
                if (Directory.Exists(target))
                {
                    string cmd = Path.Combine(target, label, label + ".cmd");
                    psi = new ProcessStartInfo("cmd.exe")
                    {
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardOutput = true, RedirectStandardError = true
                    };
                    psi.ArgumentList.Add("/c");
                    psi.ArgumentList.Add(cmd);
                }
                else
                {
                    psi = new ProcessStartInfo(dotnetExe)
                    {
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardOutput = true, RedirectStandardError = true
                    };
                    psi.ArgumentList.Add(target);
                    psi.ArgumentList.Add(label);
                    psi.ArgumentList.Add(isA ? teamAArg : teamBArg);
                }

                psi.Environment["SERVER_URL"] = uri.AbsoluteUri;
                psi.Environment["SERVER_SECRET"] = secret;
                psi.Environment["TEAM_ID"] = isA ? "101" : "202";
                psi.Environment["TEAM_NAME"] = isA ? teamAName : teamBName;
                psi.Environment["TEAM_VERSION"] = "1.0";
                psi.Environment["HELIUM_START_POS"] = string.Join(',', starts[i]);
                psi.Environment["ABC_PRACTICE_POSITION"] = string.Join(',', starts[i]);
                psi.Environment["DOTNET_GCHeapHardLimit"] = "4000000";
                psi.Environment["DOTNET_EnableDiagnostics"] = "0";

                var p = new Process { StartInfo = psi };
                p.OutputDataReceived += (_, e) =>
                {
                    if (e.Data != null && e.Data.Contains("SKIP"))
                    {
                        if (isA) Interlocked.Increment(ref skipA);
                        else Interlocked.Increment(ref skipB);
                    }
                };
                p.ErrorDataReceived += (_, e) =>
                {
                    if (!string.IsNullOrWhiteSpace(e.Data))
                        Console.Error.WriteLine($"[{label} ERR] {e.Data}");
                };
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                procs.Add(p);
            }

            bool started = false;
            int turns = 0;
            double[] peakWsA = new double[3];
            double[] peakPrivA = new double[3];
            double maxWsB = 0;

            var setup = new
            {
                gameType = "classic",
                arenaWidth = width,
                arenaHeight = height,
                minNumberOfParticipants = 2,
                maxNumberOfParticipants = 6,
                numberOfRounds = 1,
                gunCoolingRate = 0.1,
                maxInactivityTurns = 450,
                turnTimeout = 100000,
                readyTimeout = 5000000,
                defaultTurnsPerSecond = -1,
                isArenaWidthLocked = false,
                isArenaHeightLocked = false,
                isMinNumberOfParticipantsLocked = false,
                isMaxNumberOfParticipantsLocked = false,
                isNumberOfRoundsLocked = false,
                isGunCoolingRateLocked = false,
                isMaxInactivityTurnsLocked = false,
                isTurnTimeoutLocked = false,
                isReadyTimeoutLocked = false
            };

            while (!cts.IsCancellationRequested)
            {
                var msg = await obs.Receive();
                string kind = msg.GetProperty("type").GetString()!;
                if (kind == "BotListUpdate" && !started)
                {
                    var bots = msg.GetProperty("bots").EnumerateArray().ToArray();
                    if (bots.Length != 6) continue;
                    var addrs = names.Select(n => bots.Single(b => b.GetProperty("name").GetString() == n))
                        .Select(b => new { host = b.GetProperty("host").GetString()!, port = b.GetProperty("port").GetInt32() }).ToArray();
                    await ctrl.Send(new { type = "StartGame", gameSetup = setup, botAddresses = addrs });
                    started = true;
                }
                else if (kind == "TickEventForObserver")
                {
                    turns++;
                    if (turns % 50 == 1)
                    {
                        SampleMemory(procs, peakWsA, peakPrivA, ref maxWsB);
                    }
                }
                else if (kind == "GameEndedEventForObserver")
                {
                    SampleMemory(procs, peakWsA, peakPrivA, ref maxWsB);
                    var results = msg.GetProperty("results").EnumerateArray().ToArray();
                    var resA = results.Single(r => r.GetProperty("name").GetString() == teamAName);
                    var resB = results.Single(r => r.GetProperty("name").GetString() == teamBName);
                    return new MatchResult(
                        resA.GetProperty("totalScore").GetInt32(),
                        resB.GetProperty("totalScore").GetInt32(),
                        resA.GetProperty("bulletDamage").GetDouble(),
                        resB.GetProperty("bulletDamage").GetDouble(),
                        resA.GetProperty("survival").GetDouble(),
                        resB.GetProperty("survival").GetDouble(),
                        turns, skipA, skipB, peakWsA, peakPrivA, maxWsB);
                }
                else if (kind == "GameAbortedEvent")
                {
                    throw new IOException("Game aborted by server.");
                }
            }
            throw new TimeoutException("Match timed out.");
        }
        finally
        {
            foreach (var p in procs.AsEnumerable().Reverse())
            {
                try { if (!p.HasExited) p.Kill(true); p.WaitForExit(2000); } catch { }
                p.Dispose();
            }
        }
    }

    static void SampleMemory(List<Process> procs, double[] peakWsA, double[] peakPrivA, ref double maxWsB)
    {
        for (int i = 0; i < 6 && i + 1 < procs.Count; i++)
        {
            var p = procs[i + 1];
            try
            {
                if (p.HasExited) continue;
                p.Refresh();
                double ws = p.PeakWorkingSet64 / 1048576.0;
                double priv = p.PrivateMemorySize64 / 1048576.0;
                if (i < 3)
                {
                    if (ws > peakWsA[i]) peakWsA[i] = ws;
                    if (priv > peakPrivA[i]) peakPrivA[i] = priv;
                }
                else if (ws > maxWsB)
                {
                    maxWsB = ws;
                }
            }
            catch { }
        }
    }

    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "tmp", "server.jar"))) return dir.FullName;
            dir = dir.Parent;
        }
        return Directory.GetCurrentDirectory();
    }

    public static async Task<int> Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Console.OutputEncoding = Encoding.UTF8;

        // Args: <mapWxH> <teamAPath> <teamAName> <teamAArg> <teamBPath> <teamBName> <teamBArg> <csvPath> <seeds>
        var dims = args[0].Split('x', 'X');
        int width = int.Parse(dims[0]), height = int.Parse(dims[1]);
        string aPath = args[1], aName = args[2], aArg = args[3];
        string bPath = args[4], bName = args[5], bArg = args[6];
        string csvPath = args[7];
        int[] seeds = args[8].Split(',').Select(int.Parse).ToArray();

        string toolBase = Path.Combine(Environment.GetEnvironmentVariable("REPO_ROOT") ?? FindRepoRoot(), "tmp");
        string javaExe = Directory.EnumerateFiles(Path.Combine(toolBase, "jre"), "java.exe", SearchOption.AllDirectories).First();
        string serverJar = Path.Combine(toolBase, "server.jar");
        string dotnetExe = Path.Combine(toolBase, "runtime", "dotnet.exe");
        if (!File.Exists(dotnetExe)) dotnetExe = Path.Combine(toolBase, "sdk", "dotnet.exe");

        Directory.CreateDirectory(Path.GetDirectoryName(csvPath)!);
        bool writeHeader = !File.Exists(csvPath);
        using var sw = new StreamWriter(csvPath, append: true, Encoding.UTF8);
        if (writeHeader)
        {
            sw.WriteLine("map,teamA,argA,teamB,argB,seed,swap,scoreA,scoreB,bulA,bulB,surA,surB,turns,skipA,skipB,wsA0,wsA1,wsA2,privA0,privA1,privA2,maxWsB");
        }

        int wins = 0, losses = 0, ties = 0, sumA = 0, sumB = 0, sumSkipA = 0, sumSkipB = 0;
        double sumBulA = 0, sumBulB = 0;
        double[] maxWsA = new double[3];
        double[] maxPrivA = new double[3];

        foreach (int seed in seeds)
        {
            foreach (bool swap in new[] { false, true })
            {
                var r = await RunMatch(javaExe, serverJar, dotnetExe, width, height, aPath, aName, aArg, bPath, bName, bArg, seed, swap);
                sumA += r.ScoreA; sumB += r.ScoreB;
                sumBulA += r.BulA; sumBulB += r.BulB;
                sumSkipA += r.SkipA; sumSkipB += r.SkipB;
                for (int k = 0; k < 3; k++)
                {
                    if (r.PeakWsA[k] > maxWsA[k]) maxWsA[k] = r.PeakWsA[k];
                    if (r.PeakPrivA[k] > maxPrivA[k]) maxPrivA[k] = r.PeakPrivA[k];
                }
                if (r.ScoreA > r.ScoreB) wins++; else if (r.ScoreA < r.ScoreB) losses++; else ties++;

                Console.WriteLine($"[{width}x{height}] seed={seed} swap={swap,-5} | {aName}({aArg}) {r.ScoreA,4} : {r.ScoreB,4} {bName}({bArg}) | bul={r.BulA,3:F0}/{r.BulB,3:F0} | t={r.Turns,4} | skip={r.SkipA}/{r.SkipB} | wsA={r.PeakWsA[0]:F1}/{r.PeakWsA[1]:F1}/{r.PeakWsA[2]:F1}");
                sw.WriteLine($"{width}x{height},{aName},{aArg},{bName},{bArg},{seed},{swap},{r.ScoreA},{r.ScoreB},{r.BulA:F0},{r.BulB:F0},{r.SurA:F0},{r.SurB:F0},{r.Turns},{r.SkipA},{r.SkipB},{r.PeakWsA[0]:F1},{r.PeakWsA[1]:F1},{r.PeakWsA[2]:F1},{r.PeakPrivA[0]:F1},{r.PeakPrivA[1]:F1},{r.PeakPrivA[2]:F1},{r.MaxWsB:F1}");
            }
        }

        int n = seeds.Length * 2;
        Console.WriteLine($"=== [{width}x{height}] {aName}({aArg}) vs {bName}({bArg}) | {wins}W-{losses}L-{ties}T | Avg {(double)sumA/n:F1}:{(double)sumB/n:F1} | Diff {sumA - sumB} | Skip {sumSkipA}/{sumSkipB} | PeakWS(A/B/C) {maxWsA[0]:F1}/{maxWsA[1]:F1}/{maxWsA[2]:F1} MiB | PeakPriv {maxPrivA[0]:F1}/{maxPrivA[1]:F1}/{maxPrivA[2]:F1} MiB ===");
        return 0;
    }
}

