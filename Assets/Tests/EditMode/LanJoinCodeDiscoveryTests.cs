using System;
using System.Reflection;
using System.Text;
using System.Threading;
using NUnit.Framework;

public class LanJoinCodeDiscoveryTests
{
    private static Type FindType(string name)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType(name);
            if (type != null) return type;
        }
        throw new Exception("Missing type " + name);
    }

    [Test]
    public void ProtocolRoundTripsValidJoinCodeNormalized()
    {
        var protocolType = FindType("LanJoinCodeProtocol");
        var encode = protocolType.GetMethod("Encode", BindingFlags.Public | BindingFlags.Static);
        var tryDecode = protocolType.GetMethod("TryDecode", BindingFlags.Public | BindingFlags.Static);

        var bytes = (byte[])encode.Invoke(null, new object[] { " ab12cd " });
        Assert.IsNotNull(bytes);

        object[] decodeArgs = { bytes, bytes.Length, null };
        bool ok = (bool)tryDecode.Invoke(null, decodeArgs);
        Assert.IsTrue(ok);
        Assert.AreEqual("AB12CD", (string)decodeArgs[2]);
    }

    [Test]
    public void ProtocolRejectsMalformedOrInvalidPackets()
    {
        var protocolType = FindType("LanJoinCodeProtocol");
        var encode = protocolType.GetMethod("Encode", BindingFlags.Public | BindingFlags.Static);
        var tryDecode = protocolType.GetMethod("TryDecode", BindingFlags.Public | BindingFlags.Static);

        Assert.IsNull(encode.Invoke(null, new object[] { "" }));
        Assert.IsNull(encode.Invoke(null, new object[] { "ABC" }));
        Assert.IsNull(encode.Invoke(null, new object[] { "ABCDEFGHIJKLM" }));
        Assert.IsNull(encode.Invoke(null, new object[] { "AB-12!" }));

        string[] invalidPackets =
        {
            "OTHER_APP:AB12CD",
            "HDVR_JOIN_V1:",
            "HDVR_JOIN_V1:AB",
            "HDVR_JOIN_V1:AB-12!",
            "HDVR_JOIN_V1:ABCDEFGHIJKLM"
        };

        foreach (string packet in invalidPackets)
        {
            byte[] data = Encoding.UTF8.GetBytes(packet);
            object[] args = { data, data.Length, null };
            bool ok = (bool)tryDecode.Invoke(null, args);
            Assert.IsFalse(ok, "Expected packet to be rejected: " + packet);
        }

        object[] nullArgs = { null, 0, null };
        Assert.IsFalse((bool)tryDecode.Invoke(null, nullArgs));
    }

    [Test]
    public void BroadcasterAndListenerExchangeCodeOverLoopback()
    {
        var listenerType = FindType("LanJoinCodeListener");
        var broadcasterType = FindType("LanJoinCodeBroadcaster");

        var listener = (IDisposable)Activator.CreateInstance(listenerType, new object[] { 0 });
        try
        {
            int port = (int)listenerType.GetProperty("LocalPort").GetValue(listener);
            Assert.Greater(port, 0);

            var broadcaster = (IDisposable)Activator.CreateInstance(broadcasterType, new object[] { port, 10.0 });
            try
            {
                var broadcastMethod = broadcasterType.GetMethod("Broadcast");
                var receiveMethod = listenerType.GetMethod("TryReceiveLatestCode");

                bool sent = (bool)broadcastMethod.Invoke(broadcaster, new object[] { "x9k2m7" });
                Assert.IsTrue(sent, "Expected broadcaster to send to at least one target (loopback).");

                string received = null;
                bool gotPacket = false;
                for (int attempt = 0; attempt < 40 && !gotPacket; attempt++)
                {
                    object[] args = { null, 16 };
                    gotPacket = (bool)receiveMethod.Invoke(listener, args);
                    if (gotPacket)
                    {
                        received = (string)args[0];
                        break;
                    }
                    Thread.Sleep(5);
                }

                Assert.IsTrue(gotPacket, "Listener did not receive broadcast packet over loopback.");
                Assert.AreEqual("X9K2M7", received);
            }
            finally
            {
                broadcaster.Dispose();
            }
        }
        finally
        {
            listener.Dispose();
        }
    }

    [Test]
    public void TwoListenersCanSharePortWithReuseAddress()
    {
        var listenerType = FindType("LanJoinCodeListener");
        var isListeningProp = listenerType.GetProperty("IsListening");
        var localPortProp = listenerType.GetProperty("LocalPort");

        var first = (IDisposable)Activator.CreateInstance(listenerType, new object[] { 0 });
        try
        {
            int port = (int)localPortProp.GetValue(first);
            var second = (IDisposable)Activator.CreateInstance(listenerType, new object[] { port });
            try
            {
                Assert.IsTrue((bool)isListeningProp.GetValue(first));
                Assert.IsTrue((bool)isListeningProp.GetValue(second));
                Assert.AreEqual(port, (int)localPortProp.GetValue(second));
            }
            finally
            {
                second.Dispose();
            }
        }
        finally
        {
            first.Dispose();
        }
    }
}
