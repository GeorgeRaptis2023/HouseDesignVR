using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

public static class LanJoinCodeProtocol
{
    public const string MagicPrefix = "HDVR_JOIN_V1:";
    public const int DefaultPort = 47777;
    public const int MinCodeLength = 4;
    public const int MaxCodeLength = 12;
    private const int MaxPacketBytes = 128;

    public static string NormalizeCode(string rawCode)
    {
        if (string.IsNullOrWhiteSpace(rawCode)) return null;

        string trimmed = rawCode.Trim().ToUpperInvariant();
        if (trimmed.Length < MinCodeLength || trimmed.Length > MaxCodeLength) return null;

        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            bool isAlphaNum = (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
            if (!isAlphaNum) return null;
        }

        return trimmed;
    }

    public static byte[] Encode(string joinCode)
    {
        string normalized = NormalizeCode(joinCode);
        if (normalized == null) return null;

        return Encoding.UTF8.GetBytes(MagicPrefix + normalized);
    }

    public static bool TryDecode(byte[] data, int length, out string joinCode)
    {
        joinCode = null;
        if (data == null || length <= MagicPrefix.Length || length > data.Length || length > MaxPacketBytes)
        {
            return false;
        }

        string text;
        try
        {
            text = Encoding.UTF8.GetString(data, 0, length);
        }
        catch
        {
            return false;
        }

        if (!text.StartsWith(MagicPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        string normalized = NormalizeCode(text.Substring(MagicPrefix.Length));
        if (normalized == null) return false;

        joinCode = normalized;
        return true;
    }

    public static List<IPEndPoint> BuildBroadcastTargets(int port)
    {
        var targets = new List<IPEndPoint>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void TryAdd(IPAddress address)
        {
            if (address == null || address.AddressFamily != AddressFamily.InterNetwork) return;
            string key = address.ToString();
            if (seen.Add(key))
            {
                targets.Add(new IPEndPoint(address, port));
            }
        }

        try
        {
            NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
            for (int i = 0; i < interfaces.Length; i++)
            {
                NetworkInterface nic = interfaces[i];
                if (nic == null ||
                    nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                IPInterfaceProperties ipProps;
                try
                {
                    ipProps = nic.GetIPProperties();
                }
                catch
                {
                    continue;
                }

                if (ipProps == null || ipProps.UnicastAddresses == null) continue;

                foreach (UnicastIPAddressInformation unicast in ipProps.UnicastAddresses)
                {
                    if (unicast == null || unicast.Address == null ||
                        unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                    {
                        continue;
                    }

                    IPAddress mask = null;
                    try
                    {
                        mask = unicast.IPv4Mask;
                    }
                    catch
                    {
                        // IPv4Mask can throw NotImplementedException on some Android/Mono runtimes.
                    }

                    if (mask == null || mask.AddressFamily != AddressFamily.InterNetwork) continue;

                    byte[] ipBytes = unicast.Address.GetAddressBytes();
                    byte[] maskBytes = mask.GetAddressBytes();
                    if (ipBytes.Length != 4 || maskBytes.Length != 4) continue;

                    var broadcastBytes = new byte[4];
                    for (int b = 0; b < 4; b++)
                    {
                        broadcastBytes[b] = (byte)(ipBytes[b] | ~maskBytes[b]);
                    }

                    TryAdd(new IPAddress(broadcastBytes));
                }
            }
        }
        catch
        {
            // Fall back to limited broadcast and loopback below.
        }

        TryAdd(IPAddress.Broadcast);
        TryAdd(IPAddress.Loopback);
        return targets;
    }
}

public sealed class LanJoinCodeBroadcaster : IDisposable
{
    private readonly int _port;
    private readonly double _targetRefreshIntervalSeconds;
    private readonly Stopwatch _refreshTimer = new Stopwatch();
    private UdpClient _client;
    private List<IPEndPoint> _targets;
    private bool _disposed;

    public int Port => _port;
    public bool IsActive => !_disposed && _client != null;

    public LanJoinCodeBroadcaster(int port, double targetRefreshIntervalSeconds = 10.0)
    {
        _port = port;
        _targetRefreshIntervalSeconds = Math.Max(1.0, targetRefreshIntervalSeconds);

        _client = new UdpClient(AddressFamily.InterNetwork)
        {
            EnableBroadcast = true
        };
    }

    public bool Broadcast(string joinCode)
    {
        if (_disposed || _client == null) return false;

        byte[] payload = LanJoinCodeProtocol.Encode(joinCode);
        if (payload == null) return false;

        if (_targets == null || !_refreshTimer.IsRunning || _refreshTimer.Elapsed.TotalSeconds >= _targetRefreshIntervalSeconds)
        {
            _targets = LanJoinCodeProtocol.BuildBroadcastTargets(_port);
            _refreshTimer.Restart();
        }

        bool anySent = false;
        for (int i = 0; i < _targets.Count; i++)
        {
            try
            {
                _client.Send(payload, payload.Length, _targets[i]);
                anySent = true;
            }
            catch (SocketException)
            {
                // Ignore per-interface send errors (e.g., virtual/VPN adapters) so other targets still succeed.
            }
            catch (ObjectDisposedException)
            {
                return anySent;
            }
        }

        return anySent;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_client != null)
        {
            try { _client.Close(); } catch { }
            try { _client.Dispose(); } catch { }
            _client = null;
        }
    }
}

public sealed class LanJoinCodeListener : IDisposable
{
    private readonly byte[] _receiveBuffer = new byte[256];
    private Socket _socket;
    private bool _disposed;

    public int LocalPort { get; }
    public bool IsListening => !_disposed && _socket != null;

    public LanJoinCodeListener(int port)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            try
            {
                socket.ExclusiveAddressUse = false;
            }
            catch
            {
                // ExclusiveAddressUse is Windows-specific; safe to ignore on other platforms.
            }

            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socket.EnableBroadcast = true;
            socket.Bind(new IPEndPoint(IPAddress.Any, port));
            socket.Blocking = false;

            LocalPort = socket.LocalEndPoint is IPEndPoint boundEp ? boundEp.Port : port;
            _socket = socket;
        }
        catch
        {
            try { socket.Close(); } catch { }
            try { socket.Dispose(); } catch { }
            throw;
        }
    }

    public bool TryReceiveLatestCode(out string joinCode, int maxPacketsPerPoll = 16)
    {
        joinCode = null;
        if (_disposed || _socket == null) return false;

        bool found = false;
        int limit = Math.Max(1, maxPacketsPerPoll);

        for (int i = 0; i < limit; i++)
        {
            int available;
            try
            {
                available = _socket.Available;
            }
            catch (ObjectDisposedException)
            {
                return found;
            }
            catch (SocketException)
            {
                return found;
            }

            if (available <= 0) break;

            EndPoint remoteEndPoint = new IPEndPoint(IPAddress.Any, 0);
            int bytesRead;
            try
            {
                bytesRead = _socket.ReceiveFrom(_receiveBuffer, 0, _receiveBuffer.Length, SocketFlags.None, ref remoteEndPoint);
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.WouldBlock)
            {
                break;
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionReset)
            {
                // Ignore ICMP Port Unreachable noise on Windows UDP sockets.
                continue;
            }
            catch (SocketException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                return found;
            }

            if (bytesRead > 0 && LanJoinCodeProtocol.TryDecode(_receiveBuffer, bytesRead, out string decoded))
            {
                joinCode = decoded;
                found = true;
            }
        }

        return found;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_socket != null)
        {
            try { _socket.Close(); } catch { }
            try { _socket.Dispose(); } catch { }
            _socket = null;
        }
    }
}
