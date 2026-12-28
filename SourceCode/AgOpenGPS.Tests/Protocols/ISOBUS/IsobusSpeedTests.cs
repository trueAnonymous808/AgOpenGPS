using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;

namespace AgOpenGPS.Tests.Protocols.ISOBUS
{
    // The task controller has to know the speed also when it is started while the tractor drives steadily.
    public class IsobusSpeedTests
    {
        private Socket sender, listener;
        private CISOBUS isobus;

        [SetUp]
        public void SetUp()
        {
            listener = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ReceiveTimeout = 2000 };
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            sender = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);

            var mf = (FormGPS)FormatterServices.GetUninitializedObject(typeof(FormGPS));
            Set(mf, "loopBackSocket", sender);
            Set(mf, "epAgIO", listener.LocalEndPoint);
            isobus = new CISOBUS(mf);
        }

        [TearDown]
        public void TearDown()
        {
            sender?.Dispose();
            listener?.Dispose();
        }

        private static void Set(FormGPS mf, string field, object value) =>
            typeof(FormGPS).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(mf, value);

        private int Received()
        {
            var data = new byte[64];
            int length = listener.Receive(data);
            Assert.That(length, Is.EqualTo(12));
            Assert.That(data[3], Is.EqualTo(0xF2), "process data");
            Assert.That(BitConverter.ToUInt16(data, 5), Is.EqualTo(397), "actual speed");
            return BitConverter.ToInt32(data, 7);
        }

        [Test]
        public void ASteadySpeed_IsSentAgainOnceASecond()
        {
            // (counted by what arrives, not by the clock: a busy computer only makes it slower)
            var clock = Stopwatch.StartNew();
            int calls = 0, sent = 0;
            while (sent < 3 && clock.Elapsed < TimeSpan.FromSeconds(20))
            {
                isobus.SetActualSpeed(2222);
                calls++;
                if (!listener.Poll(50000, SelectMode.SelectRead)) continue;
                Assert.That(Received(), Is.EqualTo(2222));
                sent++;
            }

            Assert.That(sent, Is.EqualTo(3), "the same speed again and again");
            Assert.That(clock.Elapsed, Is.GreaterThan(TimeSpan.FromSeconds(1.9)), "but no oftener than once a second");
            Assert.That(calls, Is.GreaterThan(3));
        }

        [Test]
        public void TheFirstSpeed_IsSentAlsoWhenTheTractorStands()
        {
            isobus.SetActualSpeed(0);
            Assert.That(Received(), Is.Zero);
        }
    }
}
