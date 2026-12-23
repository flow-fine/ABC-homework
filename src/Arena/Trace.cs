using System.Text.Json;
using System.Text;

static partial class Arena
{
    sealed class Trace(int[][] positions)
    {
        readonly List<object> frames = new();
        readonly Dictionary<int, int> seat = new();
        readonly HashSet<int> first = new();
        public int Count {get;private set;}
        public void Roster(JsonElement msg)
        {
            foreach(var p in msg.GetProperty("participants").EnumerateArray())
            {
                int i=Array.IndexOf(Names,Txt(p,"name"));
                if(i<0 || Txt(p,"teamName")!=(i<3?"ABC":"Rival"))throw new IOException("Roster mismatch");
                seat.Add(p.GetProperty("id").GetInt32(),i);
            }
            if(seat.Count!=6 || seat.Values.Distinct().Count()!=6)throw new IOException("Expected 3 + 3 bots");
        }
        public void Tick(JsonElement msg, bool replay)
        {
            Count++;
            var bots = new List<int[]>();
            var bullets = new List<int[]>();
            foreach(var b in msg.GetProperty("botStates").EnumerateArray())
            {
                int i=seat[b.GetProperty("id").GetInt32()];
                int Get(string key)=>(int)Math.Round(b.GetProperty(key).GetDouble());
                if(Count==1)
                {
                    if(Get("x")!=positions[i][0] || Get("y")!=positions[i][1] || Get("direction")!=positions[i][2])throw new IOException("Unexpected starting position: "+Names[i]);
                    first.Add(i);
                }
                if(replay)bots.Add([i,Get("x"),Get("y"),Get("direction"),Get("gunDirection"),Get("energy")]);
            }
            if(replay)
            {
                foreach(var b in msg.GetProperty("bulletStates").EnumerateArray())
                    bullets.Add([seat[b.GetProperty("ownerId").GetInt32()],(int)b.GetProperty("x").GetDouble(),(int)b.GetProperty("y").GetDouble()]);
                frames.Add(new { bots,bullets });
            }
        }
        public void Finish(JsonElement msg,string mode,string spar,int seed,bool replay,bool swap)
        {
            var rows=msg.GetProperty("results").EnumerateArray().ToArray();
            if(first.Count!=6 || rows.Length!=2 || rows.Any(r=>!r.GetProperty("isTeam").GetBoolean()))throw new IOException("Expected exactly two teams");
            int Score(string name)=>rows.Single(r=>Txt(r,"name")==name).GetProperty("totalScore").GetInt32();
            int us=Score("ABC"), other=Score("Rival");
            var peaks=children.Skip(1).Select(p=>{p.Refresh();return Math.Round(p.PeakWorkingSet64/1048576.0,2);}).ToArray();
            if (peaks.Take(3).Any(p=>p>=200)) Console.Error.WriteLine("ABC working set reached 200 MiB");
            var summary=new {seed,mode,spar,swap,us,other,turns=Count,skips,radios,rivalSkips,rivalRadios,peaks,positions,results=rows};
            var result=JsonSerializer.Serialize(summary);
            if (!replay) Console.WriteLine(result);
            else Console.WriteLine($"ABC {us} : {other} {spar} | {Count} turns");
            File.WriteAllText(Path.Combine(dir,"last.json"),result);
            if(replay)
            {
                var data=JsonSerializer.Serialize(new {summary,frames});
                var html=File.ReadAllText("src/Arena/replay.html").Replace("/*DATA*/",data);
                File.WriteAllText(Path.Combine(dir,"replay.html"),html);
            }
        }
    }
}
