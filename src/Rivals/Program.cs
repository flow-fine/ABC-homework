using Robocode.TankRoyale.BotApi;
using Challengers;

if (args.Length != 2 || args[0] is not ("Rival-A" or "Rival-B" or "Rival-C"))
    throw new ArgumentException("Run the practice teams using Start.cmd");
var position = Environment.GetEnvironmentVariable("ABC_PRACTICE_POSITION");
var info = new BotInfo(args[0], "1.0", [args[1]], "Local 3v3 challenger", null, [],
    new HashSet<string> { "classic", "melee", "custom" }, ".NET 8", "C#",
    position is null ? null : InitialPosition.FromString(position));
int seat = args[0][^1] - 'A';
Bot bot = args[1] switch
{
    "orca" => new Orca(info, seat),
    "kite" => new Kite(info, seat),
    "comet" => new Comet(info, seat),
    _ => throw new ArgumentException("Unknown challenger")
};
bot.Start();
