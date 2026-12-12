using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public readonly struct DiscoveredRelaySession
{
    public readonly string JoinCode;
    public readonly string HostName;
    public readonly long FirstSeenUtcTicks;
    public readonly long ReceivedUtcTicks;

    public DiscoveredRelaySession(string joinCode, string hostName, long firstSeenUtcTicks, long receivedUtcTicks)
    {
        JoinCode = joinCode;
        HostName = hostName;
        FirstSeenUtcTicks = firstSeenUtcTicks;
        ReceivedUtcTicks = receivedUtcTicks;
    }

    public double GetAgeSeconds(long nowUtcTicks) =>
        (nowUtcTicks - ReceivedUtcTicks) / (double)TimeSpan.TicksPerSecond;

    public double AgeSeconds => GetAgeSeconds(DateTime.UtcNow.Ticks);
}

/// <summary>
/// Lightweight LAN UDP broadcaster/listener that advertises active Unity Relay Join Codes
/// on the local network so VR headsets (and local MPPM clients) can join with zero typing.
/// Supports multiple concurrent PC hosts on the same network without flickering.
/// </summary>
public sealed class LanRelayCodeDiscovery : IDisposable
{
    public const int DefaultPort = 47777;
    private const string MagicHeader = "HDVR_RELAY";
    private const string ProtocolVersion = "v1";

    private readonly int _port;
    private readonly object _sync = new object();
    private readonly Dictionary<string, DiscoveredRelaySession> _sessions =
        new Dictionary<string, DiscoveredRelaySession>(StringComparer.Ordinal);
    private readonly List<string> _expiredKeys = new List<string>(8);

    private CancellationTokenSource _broadcastCts;
    private UdpClient _broadcastClient;

    private CancellationTokenSource _listenCts;
    private UdpClient _listenClient;

    private bool _disposed;

    public bool IsBroadcasting => _broadcastCts != null && !_broadcastCts.IsCancellationRequested;
    public bool IsListening => _listenCts != null && !_listenCts.IsCancellationRequested;

    public LanRelayCodeDiscovery(int port = DefaultPort)
    {
        _port = port;
    }

    public static string FormatPacket(string joinCode, string hostName)
    {
        string cleanCode = SanitizeJoinCode(joinCode);
        if (string.IsNullOrEmpty(cleanCode))
            return string.Empty;

        string cleanHost = SanitizeHostName(hostName);
        return $"{MagicHeader}|{ProtocolVersion}|{cleanCode}|{cleanHost}";
    }

    public static bool TryParsePacket(string payload, out string joinCode, out string hostName)
    {
        joinCode = string.Empty;
        hostName = string.Empty;

        if (string.IsNullOrWhiteSpace(payload))
            return false;

        string[] parts = payload.Trim().Split('|');
        if (parts.Length < 3)
            return false;

        if (!string.Equals(parts[0], MagicHeader, StringComparison.Ordinal))
            return false;

        if (!string.Equals(parts[1], ProtocolVersion, StringComparison.Ordinal))
            return false;

        string code = SanitizeJoinCode(parts[2]);
        if (code.Length < 4 || code.Length > 12)
            return false;

        joinCode = code;
        hostName = parts.Length >= 4 ? SanitizeHostName(parts[3]) : "PC Designer";
        return true;
    }

    public void StartBroadcasting(string joinCode, string hostName)
    {
        if (_disposed) return;

        string packet = FormatPacket(joinCode, hostName);
        if (string.IsNullOrEmpty(packet)) return;

        StopBroadcasting();

        byte[] bytes = Encoding.UTF8.GetBytes(packet);
        _broadcastCts = new CancellationTokenSource();
        CancellationToken token = _broadcastCts.Token;

        try
        {
            _broadcastClient = new UdpClient();
            _broadcastClient.EnableBroadcast = true;
            _ = BroadcastLoopAsync(_broadcastClient, bytes, token);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[LanRelayDiscovery] Failed to start UDP broadcast: {ex.Message}");
            StopBroadcasting();
        }
    }

    public void StopBroadcasting()
    {
        if (_broadcastCts != null)
        {
            try { _broadcastCts.Cancel(); } catch { }
            _broadcastCts.Dispose();
            _broadcastCts = null;
        }

        if (_broadcastClient != null)
        {
            try { _broadcastClient.Close(); } catch { }
            _broadcastClient.Dispose();
            _broadcastClient = null;
        }
    }

    public void StartListening()
    {
        if (_disposed || IsListening) return;

        _listenCts = new CancellationTokenSource();
        CancellationToken token = _listenCts.Token;

        try
        {
            var client = new UdpClient();
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            client.ExclusiveAddressUse = false;
            client.Client.Bind(new IPEndPoint(IPAddress.Any, _port));
            _listenClient = client;

            _ = ListenLoopAsync(client, token);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[LanRelayDiscovery] Failed to bind UDP listener on port {_port}: {ex.Message}");
            StopListening();
        }
    }

    public void StopListening()
    {
        if (_listenCts != null)
        {
            try { _listenCts.Cancel(); } catch { }
            _listenCts.Dispose();
            _listenCts = null;
        }

        if (_listenClient != null)
        {
            try { _listenClient.Close(); } catch { }
            _listenClient.Dispose();
            _listenClient = null;
        }
    }

    public void ClearDiscoveredSessions()
    {
        lock (_sync)
        {
            _sessions.Clear();
        }
    }

    public void RecordDiscoveredSession(string joinCode, string hostName, long nowUtcTicks)
    {
        string cleanCode = SanitizeJoinCode(joinCode);
        if (cleanCode.Length < 4 || cleanCode.Length > 12) return;

        string cleanHost = SanitizeHostName(hostName);

        lock (_sync)
        {
            long firstSeen = _sessions.TryGetValue(cleanCode, out var existing)
                ? existing.FirstSeenUtcTicks
                : nowUtcTicks;

            _sessions[cleanCode] = new DiscoveredRelaySession(cleanCode, cleanHost, firstSeen, nowUtcTicks);
        }
    }

    public int GetActiveSessions(double maxAgeSeconds, List<DiscoveredRelaySession> results)
    {
        return GetActiveSessions(maxAgeSeconds, DateTime.UtcNow.Ticks, results);
    }

    public int GetActiveSessions(double maxAgeSeconds, long nowUtcTicks, List<DiscoveredRelaySession> results)
    {
        if (results == null) return 0;
        results.Clear();

        lock (_sync)
        {
            _expiredKeys.Clear();
            foreach (var kvp in _sessions)
            {
                if (kvp.Value.GetAgeSeconds(nowUtcTicks) <= maxAgeSeconds)
                {
                    results.Add(kvp.Value);
                }
                else
                {
                    _expiredKeys.Add(kvp.Key);
                }
            }

            for (int i = 0; i < _expiredKeys.Count; i++)
            {
                _sessions.Remove(_expiredKeys[i]);
            }
            _expiredKeys.Clear();
        }

        results.Sort(CompareSessionsStably);
        return results.Count;
    }

    public bool TryGetActiveSession(double maxAgeSeconds, out DiscoveredRelaySession session)
    {
        var list = new List<DiscoveredRelaySession>(4);
        if (GetActiveSessions(maxAgeSeconds, list) > 0)
        {
            session = list[0];
            return true;
        }

        session = default;
        return false;
    }

    private static int CompareSessionsStably(DiscoveredRelaySession a, DiscoveredRelaySession b)
    {
        int cmp = a.FirstSeenUtcTicks.CompareTo(b.FirstSeenUtcTicks);
        if (cmp != 0) return cmp;
        return string.Compare(a.JoinCode, b.JoinCode, StringComparison.Ordinal);
    }

    private async Task BroadcastLoopAsync(UdpClient client, byte[] bytes, CancellationToken token)
    {
        var broadcastEndpoint = new IPEndPoint(IPAddress.Broadcast, _port);
        var loopbackEndpoint = new IPEndPoint(IPAddress.Loopback, _port);

        while (!token.IsCancellationRequested)
        {
            try
            {
                await client.SendAsync(bytes, bytes.Length, broadcastEndpoint).ConfigureAwait(false);
            }
            catch
            {
                // Ignore transient broadcast failures (e.g. disconnected adapter or firewall)
            }

            try
            {
                await client.SendAsync(bytes, bytes.Length, loopbackEndpoint).ConfigureAwait(false);
            }
            catch
            {
                // Ignore loopback send errors on shutdown
            }

            try
            {
                await Task.Delay(1000, token).ConfigureAwait(false);
            }
            catch (TaskCanceledException)
            {
                break;
            }
        }
    }

    private async Task ListenLoopAsync(UdpClient client, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                UdpReceiveResult result = await client.ReceiveAsync().ConfigureAwait(false);
                if (token.IsCancellationRequested) break;

                string text = Encoding.UTF8.GetString(result.Buffer);
                if (TryParsePacket(text, out string code, out string hostName))
                {
                    RecordDiscoveredSession(code, hostName, DateTime.UtcNow.Ticks);
                }
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                if (token.IsCancellationRequested) break;
                try { await Task.Delay(250, token).ConfigureAwait(false); } catch { break; }
            }
            catch
            {
                if (token.IsCancellationRequested) break;
            }
        }
    }

    private static string SanitizeJoinCode(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var sb = new StringBuilder(12);
        string trimmed = raw.Trim().ToUpperInvariant();
        for (int i = 0; i < trimmed.Length && sb.Length < 12; i++)
        {
            char c = trimmed[i];
            if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
                sb.Append(c);
        }
        return sb.ToString();
    }

    private static string SanitizeHostName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "PC Designer";
        string cleaned = raw.Replace('|', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (cleaned.Length > 32) cleaned = cleaned.Substring(0, 32).Trim();
        return string.IsNullOrEmpty(cleaned) ? "PC Designer" : cleaned;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopBroadcasting();
        StopListening();
    }
}
