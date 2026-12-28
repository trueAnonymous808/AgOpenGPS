using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AgOpenGPS.Protocols.ISOBUS.Terminal;
using NUnit.Framework;

namespace AgOpenGPS.Tests.Protocols.ISOBUS
{
    /// <summary>The way to the bus, against a gateway that the test plays (only on this computer: 127.0.0.1).</summary>
    public class BusLinkTests
    {
        private TcpListener listener;
        private BusLink link;
        private readonly BlockingCollection<(uint Id, byte[] Data, bool Extended)> frames = new BlockingCollection<(uint, byte[], bool)>();
        private readonly BlockingCollection<string> states = new BlockingCollection<string>();

        [SetUp]
        public void SetUp()
        {
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            link = new BusLink("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, "Trial tablet");
            link.Received += (id, data, extended) => frames.Add((id, data, extended));
            link.Connected += name => states.Add("up " + name);
            link.Down += (reason, text) => states.Add(reason + " " + text);
        }

        [OneTimeTearDown]
        public void Done()
        {
            frames.Dispose();
            states.Dispose();
        }

        [TearDown]
        public void TearDown()
        {
            link.Dispose();
            listener.Stop();
            while (frames.TryTake(out _)) { }
            while (states.TryTake(out _)) { }
        }

        /// <summary>The gateway's end of one connection.</summary>
        internal sealed class Gateway : IDisposable
        {
            private readonly TcpClient client;
            private readonly NetworkStream s;
            private Timer beat;

            public Gateway(TcpClient client)
            {
                this.client = client;
                s = client.GetStream();
                s.ReadTimeout = 5000;
            }

            /// <summary>Takes the terminal's hello, gives its own, and from then on says that it is there.</summary>
            public byte[] Greet(bool beats = true)
            {
                byte[] hello = ReadUntil(1);
                Write(Hello());
                if (beats) beat = new Timer(_ => { try { Beat(7); } catch (Exception) { } }, null, 0, 100);
                return hello;
            }

            public byte[] Read(out byte type)
            {
                type = (byte)s.ReadByte();
                var body = new byte[s.ReadByte()];
                for (int n = 0; n < body.Length;) n += s.Read(body, n, body.Length - n);
                return body;
            }

            public byte[] ReadUntil(byte wanted)
            {
                while (true)
                {
                    byte[] body = Read(out byte type);
                    if (type == wanted) return body;
                }
            }

            public void Write(params byte[] bytes)
            {
                lock (s) s.Write(bytes, 0, bytes.Length);
            }

            public static byte[] Message(byte type, params byte[] body) => new[] { type, (byte)body.Length }.Concat(body).ToArray();

            public static byte[] Hello(byte version = 1) => Message(1, Encoding.ASCII.GetBytes("AOWL").Concat(new byte[] { version, 0, 4 })
                .Concat(Encoding.ASCII.GetBytes("Mill")).Concat(new byte[] { 1, 0x90, 0xD0, 3, 0, 0, 0 }).ToArray());

            public static byte[] Frame(byte channel, uint id, bool extended, params byte[] data) =>
                Message(2, new byte[] { channel, (byte)(extended ? 1 : 0) }.Concat(BitConverter.GetBytes(id)).Concat(new byte[4]).Concat(data).ToArray());

            public void Beat(uint time) => Write(Message(3, BitConverter.GetBytes(time).Concat(new byte[6]).ToArray()));

            public void Dispose()
            {
                beat?.Dispose();
                client.Close();
            }
        }

        private Gateway Accept(bool hello = true, bool beats = true)
        {
            Assert.That(SpinWait.SpinUntil(listener.Pending, 5000), Is.True, "nobody came");
            var g = new Gateway(listener.AcceptTcpClient());
            if (!hello) return g;
            byte[] body = g.Greet(beats);
            Assert.That(Encoding.ASCII.GetString(body, 0, 4), Is.EqualTo("AOWL"));
            Assert.That(new[] { body[4], body[5], body[6] }, Is.EqualTo(new byte[] { 1, 0, 12 }));
            Assert.That(Encoding.UTF8.GetString(body, 7, 12), Is.EqualTo("Trial tablet"));
            return g;
        }

        private string State()
        {
            Assert.That(states.TryTake(out string s, 5000), Is.True, "nothing was told of the link");
            return s;
        }

        [Test]
        public void FramesGoBothWays_AndNoneOfAnotherBus()
        {
            link.Start();
            using (Gateway g = Accept())
            {
                Assert.That(State(), Is.EqualTo("up Mill"));
                byte[] many = Gateway.Frame(0, 0x18E626F7, true, 1, 2, 3, 4, 5, 6, 7, 8).Concat(Gateway.Frame(1, 5, true, 9))
                    .Concat(Gateway.Message(77, 1, 2, 3)).Concat(Gateway.Message(4, new byte[12])).Concat(Gateway.Frame(0, 0x123, false)).ToArray();
                // in pieces that do not end where a message ends
                for (int i = 0; i < many.Length; i += 7) g.Write(many.Skip(i).Take(7).ToArray());
                Assert.That(frames.TryTake(out var a, 3000), Is.True);
                Assert.That(frames.TryTake(out var b, 3000), Is.True);
                Assert.That(a.Id, Is.EqualTo(0x18E626F7));
                Assert.That(a.Extended, Is.True);
                Assert.That(a.Data, Is.EqualTo(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }));
                Assert.That(b.Id, Is.EqualTo(0x123), "the frame of the second bus and the unknown messages are left out");
                Assert.That(b.Extended, Is.False);
                Assert.That(b.Data, Is.Empty);

                link.Send(0x1CE7F726, new byte[] { 0xC7, 0xFF }, true);
                byte[] f = g.ReadUntil(2);
                Assert.That(f, Is.EqualTo(new byte[] { 0, 1, 0x26, 0xF7, 0xE7, 0x1C, 0, 0, 0, 0, 0xC7, 0xFF }));
            }
        }

        [Test]
        public void WhatWasSaidLast_StillGoesOut()
        {
            link.Start();
            using (Gateway g = Accept())
            {
                State();
                Task<List<byte>> heard = Task.Run(() =>
                {
                    var last = new List<byte>();
                    try
                    {
                        while (true) last.Add(g.ReadUntil(2)[10]);
                    }
                    catch (Exception)
                    {
                        g.Dispose();
                        return last;
                    }
                });
                for (byte i = 0; i < 100; i++) link.Send(1, new[] { i }, true);
                var clock = Stopwatch.StartNew();
                link.Dispose();
                Assert.That(clock.ElapsedMilliseconds, Is.LessThan(500));
                Assert.That(heard.Wait(5000), Is.True);
                Assert.That(heard.Result, Is.EqualTo(Enumerable.Range(0, 100).Select(i => (byte)i)));
            }
        }

        [Test]
        public void ItSaysTenTimesASecondThatItIsThere_AndGivesTheTimeBack()
        {
            link.Start();
            using (Gateway g = Accept(beats: false))
            {
                State();
                g.Beat(4711);
                var clock = Stopwatch.StartNew();
                int beats = 0;
                bool echoed = false;
                while (clock.ElapsedMilliseconds < 800)
                {
                    byte[] b = g.ReadUntil(3);
                    beats++;
                    echoed |= BitConverter.ToUInt32(b, 4) == 4711;
                }
                Assert.That(beats, Is.InRange(5, 11));
                Assert.That(echoed, Is.True);
            }
        }

        [Test]
        public void AfterASecondOfSilence_ItConnectsAnew_AndOldFramesAreNotSentLate()
        {
            link.Start();
            using (Gateway g = Accept(beats: false))
            {
                Assert.That(State(), Is.EqualTo("up Mill"));
                var clock = Stopwatch.StartNew();
                Assert.That(State(), Does.StartWith("Timeout"));
                Assert.That(clock.ElapsedMilliseconds, Is.InRange(700, 2500));
                Assert.That(link.IsUp, Is.False);
                link.Send(1, new byte[] { 1 }, true);
                using (Gateway again = Accept())
                {
                    Assert.That(State(), Is.EqualTo("up Mill"));
                    link.Send(2, new byte[] { 2 }, true);
                    Assert.That(BitConverter.ToUInt32(again.ReadUntil(2), 2), Is.EqualTo(2), "what was sent without a link is gone");
                }
            }
        }

        [Test]
        public void AGatewayThatIsTaken_OrOfAnotherVersion_OrNoGateway_IsSaidSo()
        {
            link.Start();
            using (Gateway g = Accept(false))
            {
                byte[] who = Encoding.UTF8.GetBytes("in use by Tablet 2");
                g.Write(Gateway.Message(5, new byte[] { 2, (byte)who.Length }.Concat(who).ToArray()));
                Assert.That(State(), Is.EqualTo("Busy in use by Tablet 2"));
            }
            using (Gateway g = Accept(false))
            {
                g.Write(Encoding.ASCII.GetBytes("HTTP/1.1 400 Bad Request\r\n\r\n").Concat(new byte[120]).ToArray());
                Assert.That(State(), Does.StartWith("Protocol"));
            }
            using (Gateway g = Accept(false))
            {
                g.Write(Gateway.Hello(2));
                Assert.That(State(), Is.EqualTo("Version version 2"));
            }
            Assert.That(link.IsUp, Is.False);
        }

        [Test]
        public void ItStopsAtOnce_ConnectedOrNot()
        {
            link.Start();
            using (Accept()) State();
            link.Dispose();
            listener.Stop();
            link.Start();       // nobody listens now
            Thread.Sleep(300);
            var clock = Stopwatch.StartNew();
            link.Dispose();
            Assert.That(clock.ElapsedMilliseconds, Is.LessThan(2000));
        }
    }
}
