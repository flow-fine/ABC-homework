using System.Net.WebSockets;
using System.Text.Json;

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
        if (hello.GetProperty("type").GetString() != "ServerHandshake") throw new InvalidDataException("Handshake failed");
        await Send(new { type = role + "Handshake", sessionId = hello.GetProperty("sessionId").GetString(), name = "ABC Arena", version = "1.0", secret = key });
    }
    public Task Send(object request) => socket.SendAsync(new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(request)), WebSocketMessageType.Text, true, token);
    public async Task<JsonElement> Receive()
    {
        using var data = new MemoryStream();
        for (;;)
        {
            var chunk = await socket.ReceiveAsync(new ArraySegment<byte>(buf), token);
            if (chunk.MessageType == WebSocketMessageType.Close) throw new IOException("Match connection closed: " + chunk.CloseStatusDescription);
            if (data.Length + chunk.Count > 4_194_304) throw new InvalidDataException("Observer packet too large");
            data.Write(buf, 0, chunk.Count);
            if (chunk.EndOfMessage) return JsonSerializer.Deserialize<JsonElement>(data.GetBuffer().AsSpan(0, (int)data.Length));
        }
    }
    public void Dispose() => socket.Dispose();
}
