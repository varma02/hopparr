using System.Collections.Concurrent;
using System.Net;
using System.Text;

namespace Hopparr.Tests.Downloads;

/// <param name="Event">Null in a regular announce.</param>
/// <param name="Left">What the client says it still lacks, in bytes.</param>
public sealed record Announce(string Client, string? Event, long Left);

/// <summary>A BitTorrent tracker for one torrent, which records what the clients tell it.</summary>
public sealed class LiveTracker : IDisposable
{
    private readonly HttpListener listener = new();
    private readonly ConcurrentDictionary<string, byte[]> peers = [];

    public LiveTracker(int port)
    {
        listener.Prefixes.Add($"http://+:{port}/");
        listener.Start();
        _ = AnswerAsync();
    }

    public ConcurrentQueue<Announce> Announces { get; } = [];

    /// <summary>Answered to every announce, when set.</summary>
    public string? Failure { get; set; }

    public void Dispose() => listener.Close();

    private async Task AnswerAsync()
    {
        while (listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
            {
                return;
            }
            var query = context.Request.QueryString;
            var address = context.Request.RemoteEndPoint.Address.MapToIPv4();
            Announces.Enqueue(new Announce(address.ToString(), query["event"], long.Parse(query["left"]!)));
            var port = ushort.Parse(query["port"]!);
            peers[address.ToString()] = [.. address.GetAddressBytes(), (byte)(port >> 8), (byte)port];
            var others = peers.Where(p => p.Key != address.ToString()).SelectMany(p => p.Value).ToArray();
            byte[] answer = Failure is { } failure
                ? Encoding.ASCII.GetBytes($"d14:failure reason{failure.Length}:{failure}e")
                : [.. Encoding.ASCII.GetBytes($"d8:intervali1800e5:peers{others.Length}:"), .. others, (byte)'e'];
            context.Response.Close(answer, willBlock: false);
        }
    }
}
