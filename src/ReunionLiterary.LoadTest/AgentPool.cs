using System.Diagnostics;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace ReunionLiterary.LoadTest;

/// <summary>A tool call the server answered with a refusal; the message is the server's.</summary>
public sealed class ToolRefusedException(string message) : Exception(message);

/// <summary>
/// Several MCP clients standing for several agents, used in turn, with at most one call in flight for each. Every call is timed; a call
/// refused by the rate limit waits and tries again.
/// </summary>
public sealed class AgentPool : IAsyncDisposable
{
    private readonly McpClient[] _clients;
    private readonly SemaphoreSlim _slots;
    private readonly System.Collections.Concurrent.ConcurrentQueue<McpClient> _free = new();
    private readonly TimeSpan _retryDelay;

    private AgentPool(McpClient[] clients, CallStats stats, TimeSpan retryDelay)
    {
        _clients = clients;
        _slots = new SemaphoreSlim(clients.Length);
        _retryDelay = retryDelay;
        Stats = stats;
        foreach (var client in clients)
        {
            _free.Enqueue(client);
        }
    }

    public CallStats Stats { get; }

    public static async Task<AgentPool> ConnectAsync(int size, Func<int, Task<McpClient>> connect, CallStats stats, TimeSpan? retryDelay = null)
    {
        var clients = new McpClient[size];
        for (var i = 0; i < size; i++)
        {
            clients[i] = await connect(i);
        }

        return new AgentPool(clients, stats, retryDelay ?? TimeSpan.FromSeconds(5));
    }

    public static Task<McpClient> ConnectHttpAsync(Uri endpoint, string token) => McpClient.CreateAsync(new HttpClientTransport(
        new HttpClientTransportOptions
        {
            Endpoint = endpoint,
            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer " + token },
        }));

    public async Task<JsonElement> CallAsync(string tool, Dictionary<string, object?> args, CancellationToken ct = default)
    {
        while (true)
        {
            await _slots.WaitAsync(ct);
            _free.TryDequeue(out var client);
            var watch = Stopwatch.StartNew();
            string text;
            bool refused;
            try
            {
                var result = await client!.CallToolAsync(tool, args, cancellationToken: ct);
                text = string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));
                refused = result.IsError == true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Stats.Record(tool, watch.Elapsed, ok: false);
                throw;
            }
            finally
            {
                _free.Enqueue(client!);
                _slots.Release();
            }

            if (refused && text.Contains("Too many calls", StringComparison.Ordinal))
            {
                Stats.RecordThrottled();
                await Task.Delay(_retryDelay, ct);
                continue;
            }

            Stats.Record(tool, watch.Elapsed, !refused);
            if (refused)
            {
                throw new ToolRefusedException($"{tool}: {text}");
            }

            // delete_item answers with plain text; everything this program calls answers with JSON.
            return JsonElement.Parse(text);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var client in _clients)
        {
            await client.DisposeAsync();
        }

        _slots.Dispose();
    }
}
