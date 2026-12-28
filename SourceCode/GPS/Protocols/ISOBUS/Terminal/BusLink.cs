using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace AgOpenGPS.Protocols.ISOBUS.Terminal
{
    /// <summary>
    /// The way to the implement's CAN bus: the "AOW link" (SharpIsoTerm docs/TRANSPORT.md, version 1), a small protocol
    /// over TCP. On the other end stands whoever has the CAN adapter: the task controller on this computer, or a gateway
    /// on the network. Each side says something every 100 ms; after a second of silence the link is cut and made anew, so
    /// a frame is never delivered late. Follows SharpIsoTerm's AowLink (MIT, see THIRD-PARTY-NOTICES.txt).
    /// </summary>
    public sealed class BusLink : IDisposable
    {
        public const int DefaultPort = 2323;
        private const int HeartbeatMs = 100, SilenceMs = 1000, HelloMs = 2000, RetryMs = 250, SlowRetryMs = 5000, BusyFastMs = 1500, ConnectMs = 500, LastWordMs = 200;
        private const byte HelloType = 1, FrameType = 2, HeartbeatType = 3, StatusType = 4, CloseType = 5, Version = 1;

        /// <summary>Why there is no link. The numbers are those of the protocol.</summary>
        public enum Reason { Lost = 0, Version = 1, Busy = 2, Timeout = 3, Protocol = 4, ShuttingDown = 5 }

        private readonly string host, name;
        private readonly int port;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly object outLock = new object();
        private readonly AutoResetEvent outReady = new AutoResetEvent(false);
        private MemoryStream pending = new MemoryStream();
        private Thread thread;
        private volatile Socket socket;
        private volatile bool stopping, up;
        private bool sending;           // under outLock
        private uint heardTime;         // under outLock: the other side's clock in its last heartbeat, and when that came
        private long heardAt = -1;

        /// <param name="name">Shown to another terminal that finds the bus taken.</param>
        public BusLink(string host, int port, string name)
        {
            this.host = host;
            this.port = port;
            this.name = name;
        }

        /// <summary>A frame from the bus: identifier, data, whether it is a 29 bit one. On the link's thread.</summary>
        public event Action<uint, byte[], bool> Received;
        /// <summary>The link is there; the text is the gateway's name.</summary>
        public event Action<string> Connected;
        /// <summary>It is gone, or a try to make it failed. It is tried again by itself.</summary>
        public event Action<Reason, string> Down;

        public bool IsUp => up;

        public void Start()
        {
            if (thread != null) return;
            stopping = false;
            thread = new Thread(Run) { IsBackground = true, Name = "IsobusLink" };
            thread.Start();
        }

        public void Dispose()
        {
            Thread t = thread;
            if (t == null) return;
            // What was said last, the end of a key press perhaps, still goes out.
            for (long end = clock.ElapsedMilliseconds + LastWordMs; Unsent() && clock.ElapsedMilliseconds < end;) Thread.Sleep(1);
            stopping = true;
            if (up)
            {
                outReady.Set();
                try { socket?.Shutdown(SocketShutdown.Send); } catch (Exception) { }
                if (t.Join(LastWordMs))
                {
                    thread = null;
                    return;
                }
            }
            Cut(socket);
            t.Join();
            thread = null;
        }

        /// <summary>A frame for the bus. Any thread, returns at once; while there is no link it is dropped.</summary>
        public void Send(uint id, byte[] data, bool extended)
        {
            var m = new byte[12 + data.Length];
            m[0] = FrameType;
            m[1] = (byte)(10 + data.Length);
            m[3] = (byte)(extended ? 1 : 0);
            BitConverter.GetBytes(id).CopyTo(m, 4);
            data.CopyTo(m, 12);
            lock (outLock)
            {
                if (!up) return;
                pending.Write(m, 0, m.Length);
            }
            outReady.Set();
        }

        private bool Unsent()
        {
            lock (outLock) return up && (sending || pending.Length > 0);
        }

        private static void Cut(Socket s)
        {
            if (s == null) return;
            // Linger 0: what is not sent yet is dropped instead of coming late.
            try { s.LingerState = new LingerOption(true, 0); } catch (Exception) { }
            try { s.Close(); } catch (Exception) { }
        }

        private void Run()
        {
            long busySince = -1;
            while (!stopping)
            {
                Reason reason = OneConnection();
                if (stopping) return;
                if (reason != Reason.Busy) busySince = -1;
                else if (busySince < 0) busySince = clock.ElapsedMilliseconds;
                // Taken: at first perhaps by our own old connection, which the other side drops within a second.
                bool slow = reason == Reason.Version || (busySince >= 0 && clock.ElapsedMilliseconds - busySince > BusyFastMs);
                for (long end = clock.ElapsedMilliseconds + (slow ? SlowRetryMs : RetryMs); !stopping && clock.ElapsedMilliseconds < end;) Thread.Sleep(10);
            }
        }

        private Reason OneConnection()
        {
            var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            socket = s;
            if (stopping)
            {
                Cut(s);
                return Reason.Lost;
            }
            Thread writer = null;
            Reason reason;
            string detail;
            try
            {
                Session(s, ref writer, out reason, out detail);
            }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.TimedOut)
            {
                reason = Reason.Timeout;
                detail = up ? "nothing heard for a second" : "no answer";
            }
            catch (Exception e)
            {
                reason = Reason.Lost;
                detail = e.Message;
            }
            lock (outLock)
            {
                up = false;
                pending.SetLength(0);
                heardAt = -1;
            }
            Cut(s);
            outReady.Set();
            writer?.Join();
            socket = null;
            if (!stopping) Tell(() => Down?.Invoke(reason, detail));
            return reason;
        }

        private static void Tell(Action handler)
        {
            try { handler(); }
            catch (Exception e) { System.Diagnostics.Trace.WriteLine("ISOBUS link: " + e.Message); }
        }

        private void Session(Socket s, ref Thread writer, out Reason reason, out string detail)
        {
            IAsyncResult connecting = s.BeginConnect(host, port, null, null);
            if (!connecting.AsyncWaitHandle.WaitOne(ConnectMs)) throw new SocketException((int)SocketError.TimedOut);
            s.EndConnect(connecting);
            s.Send(Hello());
            s.ReceiveTimeout = HelloMs;
            var reader = new Reader(s);
            byte type = reader.Next(out byte[] body);
            if (type == CloseType) { Closed(body, out reason, out detail); return; }
            if (type != HelloType || body.Length < 7 || Encoding.ASCII.GetString(body, 0, 4) != "AOWL")
            {
                reason = Reason.Protocol;
                detail = "not an ISOBUS gateway";
                return;
            }
            if (body[4] != Version)
            {
                reason = Reason.Version;
                detail = "version " + body[4];
                return;
            }
            lock (outLock)
            {
                pending.SetLength(0);
                up = true;
            }
            writer = new Thread(() => Write(s)) { IsBackground = true, Name = "IsobusLinkOut" };
            writer.Start();
            string gateway = Text(body, 6);
            Tell(() => Connected?.Invoke(gateway));
            s.ReceiveTimeout = SilenceMs;
            while (true)
            {
                type = reader.Next(out body);
                if (type == FrameType && body.Length >= 10)
                {
                    // Only the first bus: the terminal has one.
                    if (body[0] != 0) continue;
                    var data = new byte[body.Length - 10];
                    Array.Copy(body, 10, data, 0, data.Length);
                    uint id = BitConverter.ToUInt32(body, 2);
                    bool extended = (body[1] & 1) != 0;
                    Tell(() => Received?.Invoke(id, data, extended));
                }
                else if (type == HeartbeatType && body.Length >= 10)
                {
                    lock (outLock)
                    {
                        heardTime = BitConverter.ToUInt32(body, 0);
                        heardAt = clock.ElapsedMilliseconds;
                    }
                }
                else if (type == CloseType) { Closed(body, out reason, out detail); return; }
                else if (type == HelloType || type == FrameType || type == HeartbeatType)
                {
                    reason = Reason.Protocol;
                    detail = "message " + type;
                    return;
                }
                // A status, or a message that is newer than this program: left out.
            }
        }

        private static void Closed(byte[] body, out Reason reason, out string detail)
        {
            reason = body.Length > 0 && Enum.IsDefined(typeof(Reason), (int)body[0]) ? (Reason)body[0] : Reason.Lost;
            detail = Text(body, 1);
        }

        private static string Text(byte[] body, int at) =>
            at < body.Length ? Encoding.UTF8.GetString(body, at + 1, Math.Min(body[at], body.Length - at - 1)) : "";

        private byte[] Hello()
        {
            byte[] n = Encoding.UTF8.GetBytes(name);
            if (n.Length > 200) Array.Resize(ref n, 200);
            var m = new byte[9 + n.Length];
            m[0] = HelloType;
            m[1] = (byte)(m.Length - 2);
            Encoding.ASCII.GetBytes("AOWL").CopyTo(m, 2);
            m[6] = Version;
            m[8] = (byte)n.Length;      // m[7]: 0, it sends as well as it hears
            n.CopyTo(m, 9);
            return m;
        }

        // Everything that waits goes out in one piece, and a heartbeat every 100 ms.
        private void Write(Socket s)
        {
            long next = 0;
            while (up && !stopping)
            {
                long now = clock.ElapsedMilliseconds;
                if (now < next) outReady.WaitOne((int)(next - now));
                now = clock.ElapsedMilliseconds;
                byte[] all;
                lock (outLock)
                {
                    if (!up) return;
                    if (now >= next)
                    {
                        next = now + HeartbeatMs;
                        var m = new byte[12];
                        m[0] = HeartbeatType;
                        m[1] = 10;
                        BitConverter.GetBytes((uint)Math.Max(1, now)).CopyTo(m, 2);     // 0 would say "none heard yet"
                        if (heardAt >= 0)
                        {
                            BitConverter.GetBytes(heardTime).CopyTo(m, 6);
                            BitConverter.GetBytes((ushort)Math.Min(ushort.MaxValue, now - heardAt)).CopyTo(m, 10);
                        }
                        pending.Write(m, 0, m.Length);
                    }
                    all = pending.ToArray();
                    pending.SetLength(0);
                    sending = true;
                }
                try
                {
                    for (int sent = 0; sent < all.Length;) sent += s.Send(all, sent, all.Length - sent, SocketFlags.None);
                }
                catch (Exception)
                {
                    if (!stopping) Cut(s);      // the reader sees it, and ends the connection
                    return;
                }
                finally
                {
                    lock (outLock) sending = false;
                }
            }
        }

        /// <summary>Whole messages from the stream: type, length, body.</summary>
        private sealed class Reader
        {
            private readonly Socket s;
            private readonly byte[] buffer = new byte[65536];
            private int start, end;

            public Reader(Socket s)
            {
                this.s = s;
            }

            public byte Next(out byte[] body)
            {
                while (end - start < 2 || end - start < 2 + buffer[start + 1])
                {
                    if (start > 0)
                    {
                        Buffer.BlockCopy(buffer, start, buffer, 0, end - start);
                        end -= start;
                        start = 0;
                    }
                    int n = s.Receive(buffer, end, buffer.Length - end, SocketFlags.None);
                    if (n == 0) throw new SocketException((int)SocketError.ConnectionReset);
                    end += n;
                }
                byte type = buffer[start];
                body = new byte[buffer[start + 1]];
                Buffer.BlockCopy(buffer, start + 2, body, 0, body.Length);
                start += 2 + body.Length;
                return type;
            }
        }
    }
}
