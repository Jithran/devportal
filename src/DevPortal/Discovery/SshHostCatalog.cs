using System.Collections.Concurrent;
using System.Net.Sockets;

namespace DevPortal.Discovery;

public sealed record SshHostStatus(IReadOnlyList<string> Names, string HostName, string? User, int Port, string? IdentityFile, bool? Reachable);

public sealed record SshHostsSnapshot(bool ConfigFound, IReadOnlyList<SshHostStatus> Hosts);

/// <summary>
/// Lists the aliases of the ssh config with a plain TCP connect per host: no handshake, no authentication, no key.
/// </summary>
public sealed class SshHostCatalog(TimeProvider time, string? configPath = null)
{
    internal static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(2);

    private readonly string configPath = configPath
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "config");
    private readonly ConcurrentDictionary<(string Host, int Port), (DateTimeOffset At, bool Reachable)> cache = new();
    private readonly ConcurrentDictionary<(string Host, int Port), Task> inflight = new();

    /// <summary>Never waits for a connect: a host not checked yet reports null until the background check lands.</summary>
    public SshHostsSnapshot Get()
    {
        var hosts = SshConfigParser.Parse(configPath);
        if (hosts is null)
            return new SshHostsSnapshot(false, []);
        return new SshHostsSnapshot(true, hosts.Select(h =>
        {
            var key = (h.HostName, h.Port);
            bool? reachable = null;
            var stale = true;
            if (cache.TryGetValue(key, out var cached))
            {
                reachable = cached.Reachable;
                stale = time.GetUtcNow() - cached.At >= CacheTtl;
            }
            if (stale)
                inflight.GetOrAdd(key, k => Task.Run(() => CheckAsync(k)));
            return new SshHostStatus(h.Names, h.HostName, h.User, h.Port, h.IdentityFile, reachable);
        }).ToList());
    }

    private async Task CheckAsync((string Host, int Port) key)
    {
        var reachable = false;
        try
        {
            using var cancel = new CancellationTokenSource(ConnectTimeout);
            using var client = new TcpClient();
            await client.ConnectAsync(key.Host, key.Port, cancel.Token);
            reachable = true;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or ArgumentException)
        {
        }
        finally
        {
            cache[key] = (time.GetUtcNow(), reachable);
            inflight.TryRemove(key, out _);
        }
    }
}
