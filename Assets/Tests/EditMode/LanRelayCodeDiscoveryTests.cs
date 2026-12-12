using System;
using System.Collections;
using NUnit.Framework;

public class LanRelayCodeDiscoveryTests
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
    public void FormatAndParseRoundTripsValidRelayPacket()
    {
        var type = FindType("LanRelayCodeDiscovery");
        var format = type.GetMethod("FormatPacket");
        var parse = type.GetMethod("TryParsePacket");

        string packet = (string)format.Invoke(null, new object[] { " ab12cd ", "Studio|PC\n" });
        Assert.AreEqual("HDVR_RELAY|v1|AB12CD|Studio PC", packet);

        object[] args = { packet, null, null };
        bool ok = (bool)parse.Invoke(null, args);

        Assert.IsTrue(ok);
        Assert.AreEqual("AB12CD", args[1]);
        Assert.AreEqual("Studio PC", args[2]);
    }

    [Test]
    public void ParseRejectsInvalidHeaderVersionOrShortCodes()
    {
        var type = FindType("LanRelayCodeDiscovery");
        var parse = type.GetMethod("TryParsePacket");

        string[] invalid =
        {
            null,
            "",
            "WRONG|v1|ABCDEF|Host",
            "HDVR_RELAY|v2|ABCDEF|Host",
            "HDVR_RELAY|v1|AB|Host",
            "HDVR_RELAY|v1"
        };

        foreach (string payload in invalid)
        {
            object[] args = { payload, null, null };
            Assert.IsFalse((bool)parse.Invoke(null, args), $"Expected invalid payload to fail: '{payload}'");
        }
    }

    [Test]
    public void MultiHostInterleavedHeartbeatsKeepStableOrderAndExpireIndividually()
    {
        var discoveryType = FindType("LanRelayCodeDiscovery");
        var sessionType = FindType("DiscoveredRelaySession");
        var listType = typeof(System.Collections.Generic.List<>).MakeGenericType(sessionType);

        using (var discovery = (IDisposable)Activator.CreateInstance(discoveryType, new object[] { 47777 }))
        {
            var record = discoveryType.GetMethod("RecordDiscoveredSession");
            var getActive = discoveryType.GetMethod("GetActiveSessions", new[] { typeof(double), typeof(long), listType });
            var codeField = sessionType.GetField("JoinCode");
            var hostField = sessionType.GetField("HostName");

            long t0 = 1_000_000_000L;
            long sec = TimeSpan.TicksPerSecond;

            // Host 1 broadcasts first, then Host 2, then Host 1 & Host 2 interleave
            record.Invoke(discovery, new object[] { "AB12CD", "Host-Alpha", t0 });
            record.Invoke(discovery, new object[] { "XY98ZW", "Host-Beta", t0 + sec });
            record.Invoke(discovery, new object[] { "AB12CD", "Host-Alpha", t0 + 2 * sec });
            record.Invoke(discovery, new object[] { "XY98ZW", "Host-Beta", t0 + 3 * sec });

            var results = (IList)Activator.CreateInstance(listType);
            int count = (int)getActive.Invoke(discovery, new object[] { 4.5, t0 + 3 * sec, results });

            Assert.AreEqual(2, count);
            Assert.AreEqual("AB12CD", codeField.GetValue(results[0]));
            Assert.AreEqual("Host-Alpha", hostField.GetValue(results[0]));
            Assert.AreEqual("XY98ZW", codeField.GetValue(results[1]));
            Assert.AreEqual("Host-Beta", hostField.GetValue(results[1]));

            // Host 1 stops broadcasting; Host 2 refreshes at t0 + 7s -> only Host 2 remains active
            record.Invoke(discovery, new object[] { "XY98ZW", "Host-Beta", t0 + 7 * sec });
            count = (int)getActive.Invoke(discovery, new object[] { 4.5, t0 + 7 * sec, results });

            Assert.AreEqual(1, count);
            Assert.AreEqual("XY98ZW", codeField.GetValue(results[0]));
        }
    }
}
