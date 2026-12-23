using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Globalization;
using System.Text;
using static System.Math;

static partial class Arena
{
    const int Width = 800, Height = 600;
    static readonly string[] Names = ["ABC-A", "ABC-B", "ABC-C", "Rival-A", "Rival-B", "Rival-C"];
    static readonly List<Process> children = new();
    static readonly CancellationTokenSource quit = new(TimeSpan.FromMinutes(3));
    static readonly string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    static readonly string dir = Path.GetFullPath("artifacts");
    static readonly string pathLog = Path.Combine(dir, "match.log");
    static readonly object logLock = new();
    static int skips, radios, rivalSkips, rivalRadios;
    static string Txt(JsonElement p, string prop) => p.GetProperty(prop).GetString()!;
    static void Log(string line)
    {
        lock (logLock) File.AppendAllText(pathLog, line.Replace(secret,"***") + "\n");
    }
    static Process Launch(ProcessStartInfo psi, string name)
    {
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = psi.RedirectStandardError = true;
        var process = new Process { StartInfo = psi };
        void Capture(object _, DataReceivedEventArgs e)
        {
            if (e.Data is not { } text) return;
            if (text.Contains("ABC_SKIP") && name.StartsWith("ABC-")) Interlocked.Increment(ref skips);
            else if (text.Contains("ABC_RADIO") && name.StartsWith("ABC-")) Interlocked.Increment(ref radios);
            else if (name.StartsWith("Rival-") && (text.Contains("RIVAL_SKIP") || text.Contains("ABC_SKIP"))) Interlocked.Increment(ref rivalSkips);
            else if (name.StartsWith("Rival-") && (text.Contains("RIVAL_RADIO") || text.Contains("ABC_RADIO"))) Interlocked.Increment(ref rivalRadios);
            else if (!string.IsNullOrWhiteSpace(text)) Log(name+": "+text);
        }
        process.OutputDataReceived += Capture;
        process.ErrorDataReceived += Capture;
        process.Start(); children.Add(process);
        process.BeginErrorReadLine(); process.BeginOutputReadLine();
        return process;
    }
    static async Task<Uri> Server()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start(); int port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        var java = Directory.EnumerateFiles("tmp/jre", "java.exe", SearchOption.AllDirectories).First();
        var jar = new ProcessStartInfo(java);
        // Use the Windows TCP fallback for JVM selector wakeups on hosts without working AF_UNIX.
        // A non-directory prevents the JDK from creating a Unix socket here.
        foreach (var item in new[]{"-Djdk.net.unixdomain.tmpdir=" + Path.GetFullPath("tmp/server.jar"), "-Xmx192m", "-XX:ActiveProcessorCount=4", "-jar", "tmp/server.jar", "--port", port.ToString(), "-i", "-t", "-1", "-c", secret, "-b", secret}) jar.ArgumentList.Add(item);
        var srv = Launch(jar, "server");
        for (int i = 0; i < 60 && !srv.HasExited; ++i)
        {
            using var test = new TcpClient();
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(quit.Token);
            budget.CancelAfter(220);
            try { await test.ConnectAsync(IPAddress.Loopback, port, budget.Token); return new Uri($"ws://127.0.0.1:{port}"); }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException) { await Task.Delay(90, quit.Token); }
        }
        throw new IOException("Server unavailable");
    }
    static int[][] Positions(int seed)
    {
        var rng = new Random(seed);
        int[][] positions = new int[6][];
        for (int i = 0; i < 6; ++i)
        {
            int x = rng.Next(72, 262), y = 104 + 196 * (i % 3) + rng.Next(-45,46);
            if ((i >= 3) ^ (seed % 2 == 1)) x = Width - x;
            positions[i] = [x, y, rng.Next(360)];
        }
        return positions;
    }
    static void SpawnBots(Uri uri, string strategy, string opponent, int[][] positions)
    {
        for (int i = 0; i < 6; ++i)
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!);
            var project = i >= 3 && opponent is ("orca" or "kite" or "comet") ? "Rivals" : "Pilot";
            psi.ArgumentList.Add(Path.Combine(dir, project, project + ".dll"));
            psi.ArgumentList.Add(Names[i]); psi.ArgumentList.Add(i<3 ? strategy : opponent);
            psi.Environment["SERVER_URL"] = uri.AbsoluteUri;
            psi.Environment["SERVER_SECRET"] = secret;
            psi.Environment["TEAM_ID"] = i<3 ? "101" : "202";
            psi.Environment["TEAM_NAME"] = i<3 ? "ABC" : "Rival";
            psi.Environment["TEAM_VERSION"] = "1.0";
            psi.Environment["ABC_PRACTICE_POSITION"] = string.Join(',', positions[i]);
            psi.Environment["DOTNET_GCHeapHardLimit"] = "4000000";
            psi.Environment["DOTNET_EnableDiagnostics"] = "0";
            Launch(psi, Names[i]);
        }
    }
    static object Setup() => new {
        gameType="classic", arenaWidth=Width, arenaHeight=Height, minNumberOfParticipants=2,
        maxNumberOfParticipants=6, numberOfRounds=1, gunCoolingRate=.1, maxInactivityTurns=450,
        turnTimeout=100000, readyTimeout=5000000, defaultTurnsPerSecond=-1,
        isArenaWidthLocked=false, isArenaHeightLocked=false, isMinNumberOfParticipantsLocked=false,
        isMaxNumberOfParticipantsLocked=false, isNumberOfRoundsLocked=false, isGunCoolingRateLocked=false,
        isMaxInactivityTurnsLocked=false, isTurnTimeoutLocked=false, isReadyTimeoutLocked=false
    };
    static async Task Play(string mode, string spar, int seed, bool replay, bool swap)
    {
        var url = await Server();
        using var obs = new Wire(quit.Token);
        using var control = new Wire(quit.Token);
        await obs.Connect(url, "Observer", secret);
        await control.Connect(url, "Controller", secret);
        var starts = Positions(seed);
        // Keep the same six poses; exchange whole trios, preserving the A/B/C seat order.
        if (swap) starts = [.. starts[3..], .. starts[..3]];
        SpawnBots(url, mode, spar, starts);
        bool started=false;
        var trace = new Trace(starts);
        using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(32));
        do
        {
            var msg = await obs.Receive().WaitAsync(started ? quit.Token : startup.Token);
            string kind = Txt(msg, "type");
            if (kind != "TickEventForObserver" || trace.Count == 0) Log(msg.GetRawText());
            if (kind == "BotListUpdate" && !started)
            {
                var bots=msg.GetProperty("bots").EnumerateArray().ToArray();
                if (bots.Length != 6) continue;
                var addresses=Names.Select(n=>bots.Single(b=>Txt(b,"name")==n)).Select(b=>new {host=Txt(b,"host"),port=b.GetProperty("port").GetInt32()}).ToArray();
                await control.Send(new { type="StartGame", gameSetup=Setup(), botAddresses=addresses });
                started = true;
            }
            if (kind == "GameStartedEventForObserver") { trace.Roster(msg); Console.WriteLine("ABC 3 vs 3 Rival | 800 x 600"); }
            if (kind == "TickEventForObserver") trace.Tick(msg, replay);
            if (kind == "GameAbortedEvent") throw new IOException("Match aborted by server");
            if (kind == "GameEndedEventForObserver") { trace.Finish(msg,mode,spar,seed,replay,swap); return; }
        } while (!quit.IsCancellationRequested);
        throw new TimeoutException();
    }
    public static async Task<int> Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        Console.OutputEncoding=Encoding.UTF8;
        Console.CancelKeyPress += (_,e)=>{e.Cancel=true;quit.Cancel();};
        Directory.CreateDirectory(dir);
        try
        {
            using var guard = File.Open(Path.Combine(dir,"arena.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
            File.WriteAllText(pathLog, "");
            string mode=args.ElementAtOrDefault(0) ?? "balance", spar=args.ElementAtOrDefault(1) ?? "spar";
            if (mode is not ("nearest" or "focus" or "weave" or "bank" or "limit" or "balance") || spar is not ("spar" or "rush" or "nearest" or "orca" or "kite" or "comet" or "weave")) throw new ArgumentException("Unexpected strategy");
            int seed=args.Length>2?int.Parse(args[2]):Random.Shared.Next(1,99999);
            if (args.Skip(3).Any(a => a is not ("--swap" or "--batch"))) throw new ArgumentException("Unexpected match option");
            bool swap = args.Contains("--swap");
            Console.WriteLine($"ABC 3V3 | {mode} vs {spar} | seed {seed} | swap {swap}");
            await Play(mode,spar,seed,!args.Contains("--batch"),swap);
            return 0;
        }
        catch(Exception ex){ Console.Error.WriteLine(ex.Message+" (artifacts/match.log)");Log(ex.ToString());return 1; }
        finally
        {
            foreach(var p in children.AsEnumerable().Reverse())
            {
                try { if(!p.HasExited) p.Kill(true); p.WaitForExit(3000); }
                catch(InvalidOperationException) { }
                p.Dispose();
            }
        }
    }
}
