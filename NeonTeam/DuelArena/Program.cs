using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

static class DuelRunner
{
    const int Width = 800, Height = 600;

    sealed class Wire : IDisposable
    {
        readonly ClientWebSocket socket = new();
        readonly byte[] buf = new byte[65536];
        readonly CancellationToken token;
        public Wire(CancellationToken ct) => token = ct;
        public async Task Connect(Uri uri, string role, string key)
        {
            socket.Options.Proxy = null;
            await socket.ConnectAsync(uri, token);
            var hello = await Receive();
            await Send(new { type = role + "Handshake", sessionId = hello.GetProperty("sessionId").GetString(), name = "NeonDuelArena", version = "1.0", secret = key });
        }
        public Task Send(object req) => socket.SendAsync(new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(req)), WebSocketMessageType.Text, true, token);
        public async Task<JsonElement> Receive()
        {
            using var ms = new MemoryStream();
            for (;;)
            {
                var chunk = await socket.ReceiveAsync(new ArraySegment<byte>(buf), token);
                if (chunk.MessageType == WebSocketMessageType.Close) throw new IOException("WebSocket closed");
                ms.Write(buf, 0, chunk.Count);
                if (chunk.EndOfMessage) return JsonSerializer.Deserialize<JsonElement>(ms.GetBuffer().AsSpan(0, (int)ms.Length));
            }
        }
        public void Dispose() => socket.Dispose();
    }

    static int[][] Positions(int seed)
    {
        var rng = new Random(seed);
        int[][] positions = new int[6][];
        for (int i = 0; i < 6; ++i)
        {
            int x = rng.Next(72, 262), y = 104 + 196 * (i % 3) + rng.Next(-45, 46);
            if ((i >= 3) ^ (seed % 2 == 1)) x = Width - x;
            positions[i] = [x, y, rng.Next(360)];
        }
        return positions;
    }

    static async Task<(int A, int B, int Turns, int SkipA, int SkipB, double MemA, double MemB, double BulA, double BulB, double SurA, double SurB)> RunOne(
        string abcRoot, string teamADll, string teamAName, string teamAArg,
        string teamBDll, string teamBName, string teamBArg,
        string dotnetExe, int seed, bool swap)
    {
        string[] names = [$"{teamAName}-A", $"{teamAName}-B", $"{teamAName}-C", $"{teamBName}-A", $"{teamBName}-B", $"{teamBName}-C"];
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var children = new List<Process>();
        using var quit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start(); int port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();

            var java = Directory.EnumerateFiles(Path.Combine(abcRoot, "tmp", "jre"), "java.exe", SearchOption.AllDirectories).First();
            var serverJar = Path.Combine(abcRoot, "tmp", "server.jar");
            var srvPsi = new ProcessStartInfo(java)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (var a in new[] { "-Djdk.net.unixdomain.tmpdir=" + serverJar, "-Xmx192m", "-XX:ActiveProcessorCount=4", "-jar", serverJar, "--port", port.ToString(), "-i", "-t", "-1", "-c", secret, "-b", secret })
                srvPsi.ArgumentList.Add(a);
            var srv = Process.Start(srvPsi)!;
            srv.BeginOutputReadLine(); srv.BeginErrorReadLine();
            children.Add(srv);

            Uri? url = null;
            for (int i = 0; i < 60 && !srv.HasExited; i++)
            {
                using var tcp = new TcpClient();
                try { await tcp.ConnectAsync(IPAddress.Loopback, port, quit.Token); url = new Uri($"ws://127.0.0.1:{port}"); break; }
                catch { await Task.Delay(90, quit.Token); }
            }
            if (url == null) throw new IOException("Server failed to start");

            using var obs = new Wire(quit.Token);
            using var ctrl = new Wire(quit.Token);
            await obs.Connect(url, "Observer", secret);
            await ctrl.Connect(url, "Controller", secret);

            var starts = Positions(seed);
            if (swap) starts = [.. starts[3..], .. starts[..3]];

            int skipA = 0, skipB = 0;
            for (int i = 0; i < 6; i++)
            {
                bool isA = i < 3;
                string botLabel = names[i];
                string target = isA ? teamADll : teamBDll;
                ProcessStartInfo psi;
                if (Directory.Exists(target))
                {
                    string cmdPath = Path.Combine(target, botLabel, botLabel + ".cmd");
                    psi = new ProcessStartInfo("cmd.exe")
                    {
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardOutput = true, RedirectStandardError = true
                    };
                    psi.ArgumentList.Add("/c");
                    psi.ArgumentList.Add(cmdPath);
                }
                else
                {
                    psi = new ProcessStartInfo(dotnetExe)
                    {
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardOutput = true, RedirectStandardError = true
                    };
                    psi.ArgumentList.Add(target);
                    psi.ArgumentList.Add(botLabel);
                    psi.ArgumentList.Add(isA ? teamAArg : teamBArg);
                }
                psi.Environment["SERVER_URL"] = url.AbsoluteUri;
                psi.Environment["SERVER_SECRET"] = secret;
                psi.Environment["TEAM_ID"] = isA ? "101" : "202";
                psi.Environment["TEAM_NAME"] = isA ? teamAName : teamBName;
                psi.Environment["TEAM_VERSION"] = "1.0";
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
                        Console.Error.WriteLine($"[{botLabel} ERR] {e.Data}");
                };
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                children.Add(p);
            }

            bool started = false;
            int turns = 0;
            var setup = new
            {
                gameType = "classic", arenaWidth = Width, arenaHeight = Height,
                minNumberOfParticipants = 2, maxNumberOfParticipants = 6, numberOfRounds = 1,
                gunCoolingRate = 0.1, maxInactivityTurns = 450, turnTimeout = 100000,
                readyTimeout = 5000000, defaultTurnsPerSecond = -1,
                isArenaWidthLocked = false, isArenaHeightLocked = false,
                isMinNumberOfParticipantsLocked = false, isMaxNumberOfParticipantsLocked = false,
                isNumberOfRoundsLocked = false, isGunCoolingRateLocked = false,
                isMaxInactivityTurnsLocked = false, isTurnTimeoutLocked = false, isReadyTimeoutLocked = false
            };

            while (!quit.IsCancellationRequested)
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
                else if (kind == "TickEventForObserver") turns++;
                else if (kind == "GameEndedEventForObserver")
                {
                    var results = msg.GetProperty("results").EnumerateArray().ToArray();
                    var resA = results.Single(r => r.GetProperty("name").GetString() == teamAName);
                    var resB = results.Single(r => r.GetProperty("name").GetString() == teamBName);
                    int scoreA = resA.GetProperty("totalScore").GetInt32();
                    int scoreB = resB.GetProperty("totalScore").GetInt32();
                    double bulA = resA.GetProperty("bulletDamage").GetDouble();
                    double bulB = resB.GetProperty("bulletDamage").GetDouble();
                    double surA = resA.GetProperty("survival").GetDouble();
                    double surB = resB.GetProperty("survival").GetDouble();
                    var peaks = children.Skip(1).Select(p => { p.Refresh(); return Math.Round(p.PeakWorkingSet64 / 1048576.0, 1); }).ToArray();
                    return (scoreA, scoreB, turns, skipA, skipB, peaks.Take(3).Max(), peaks.Skip(3).Max(), bulA, bulB, surA, surB);
                }
                else if (kind == "GameAbortedEvent") throw new IOException("Game aborted");
            }
            throw new TimeoutException();
        }
        finally
        {
            foreach (var p in children.AsEnumerable().Reverse())
            {
                try { if (!p.HasExited) p.Kill(true); p.WaitForExit(2000); } catch { }
                p.Dispose();
            }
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

        string abcRoot = Environment.GetEnvironmentVariable("REPO_ROOT") ?? FindRepoRoot();
        string aDll = args[0], aName = args[1], aArg = args[2];
        string bDll = args[3], bName = args[4], bArg = args[5];
        string csv = args[6];
        int[] seeds = args[7].Split(',').Select(int.Parse).ToArray();

        string dotnetExe = Path.Combine(abcRoot, "tmp", "runtime", "dotnet.exe");
        if (!File.Exists(dotnetExe)) dotnetExe = Path.Combine(abcRoot, "tmp", "sdk", "dotnet.exe");

        Directory.CreateDirectory(Path.GetDirectoryName(csv)!);
        bool writeHeader = !File.Exists(csv);
        using var sw = new StreamWriter(csv, append: true, Encoding.UTF8);
        if (writeHeader) sw.WriteLine("teamA,argA,teamB,argB,seed,swap,scoreA,scoreB,bulA,bulB,surA,surB,turns,skipA,skipB,memA_MiB,memB_MiB");

        int wins = 0, losses = 0, ties = 0, sumA = 0, sumB = 0;
        double sumBulA = 0, sumBulB = 0, maxMemA = 0, maxMemB = 0;
        foreach (var seed in seeds)
        {
            foreach (var swap in new[] { false, true })
            {
                var r = await RunOne(abcRoot, aDll, aName, aArg, bDll, bName, bArg, dotnetExe, seed, swap);
                sumA += r.A; sumB += r.B; sumBulA += r.BulA; sumBulB += r.BulB;
                if (r.MemA > maxMemA) maxMemA = r.MemA;
                if (r.MemB > maxMemB) maxMemB = r.MemB;
                if (r.A > r.B) wins++; else if (r.A < r.B) losses++; else ties++;
                Console.WriteLine($"seed={seed} swap={swap,-5} | {aName}({aArg}) {r.A,4} : {r.B,4} {bName}({bArg}) | bul={r.BulA,3:F0}/{r.BulB,3:F0} sur={r.SurA,3:F0}/{r.SurB,3:F0} | t={r.Turns,4} | skip={r.SkipA}/{r.SkipB} | mem={r.MemA:F1}/{r.MemB:F1}");
                sw.WriteLine($"{aName},{aArg},{bName},{bArg},{seed},{swap},{r.A},{r.B},{r.BulA:F0},{r.BulB:F0},{r.SurA:F0},{r.SurB:F0},{r.Turns},{r.SkipA},{r.SkipB},{r.MemA:F1},{r.MemB:F1}");
            }
        }
        int games = seeds.Length * 2;
        Console.WriteLine($"=== {aName}({aArg}) vs {bName}({bArg}) | {wins}W-{losses}L-{ties}T | Avg {(double)sumA/games:F1} : {(double)sumB/games:F1} | AvgBul {sumBulA/games:F1} : {sumBulB/games:F1} | Diff {sumA - sumB} | MaxMem {maxMemA:F1}/{maxMemB:F1} MiB ===");
        return 0;
    }
}

