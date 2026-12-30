// mpv and mpv.net, through mpv's official control channel (JSON IPC over a named pipe).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace MidnightSync
{
    public class Mpv : PlayerApp
    {
        static readonly string[] Properties = { "time-pos", "duration", "pause", "speed", "eof-reached" };

        readonly bool net;
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        readonly byte[] buffer = new byte[8192];
        string pipeName;
        NamedPipeClientStream pipe;
        MemoryStream line = new MemoryStream();
        int lastId;

        public Mpv(string exe, bool isMpvNet) : base(exe) { net = isMpvNet; }

        protected override void Open(string movie, double startAt)
        {
            Disconnect();
            pipeName = "midnight-sync-" + Guid.NewGuid().ToString("N");
            // Raw DTS/Dolby output can't be sped up, so sound is decoded here. Nothing is saved to the user's settings.
            Run(@"--input-ipc-server=\\.\pipe\" + pipeName
                + " --pause --speed=1 --keep-open=yes --hr-seek=yes --audio-spdif= --no-resume-playback"
                + " --save-position-on-quit=no --loop-file=no --loop-playlist=no"
                + (net ? " --process-instance=multi" : " --force-window=yes")
                + " --start=" + startAt.ToString("0.###", CultureInfo.InvariantCulture)
                + " \"" + movie + "\"");
        }

        bool Connect()
        {
            if (pipe != null && pipe.IsConnected) return true;
            Disconnect();
            if (!Running) return false;
            NamedPipeClientStream p = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            try { p.Connect(50); pipe = p; return true; }
            catch (TimeoutException) { p.Dispose(); return false; }
            catch (IOException) { p.Dispose(); return false; }
        }

        void Disconnect()
        {
            if (pipe != null) pipe.Dispose();
            pipe = null;
            line = new MemoryStream();
        }

        int Send(params object[] command)
        {
            int id = ++lastId;
            byte[] data = Encoding.UTF8.GetBytes(json.Serialize(new Dictionary<string, object> { { "command", command }, { "request_id", id } }) + "\n");
            pipe.Write(data, 0, data.Length);
            return id;
        }

        // Reads replies until the one with this id has arrived. mpv mixes in event messages, which are ignored.
        Dictionary<int, object> ReadReplies(int untilId)
        {
            Dictionary<int, object> replies = new Dictionary<int, object>();
            Stopwatch watch = Stopwatch.StartNew();
            while (!replies.ContainsKey(untilId))
            {
                IAsyncResult wait = pipe.BeginRead(buffer, 0, buffer.Length, null, null);
                int left = (int)Math.Max(0, 1000 - watch.ElapsedMilliseconds);
                if (!wait.AsyncWaitHandle.WaitOne(left)) throw new IOException("mpv did not answer");
                int count = pipe.EndRead(wait);
                if (count == 0) throw new IOException("mpv closed the connection");
                for (int i = 0; i < count; i++)
                {
                    if (buffer[i] != '\n') { line.WriteByte(buffer[i]); continue; }
                    Dictionary<string, object> m = null;
                    try { m = json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(line.ToArray())); }
                    catch (ArgumentException) { }
                    line.SetLength(0);
                    object id, value;
                    if (m == null || !m.TryGetValue("request_id", out id) || m.ContainsKey("event")) continue;
                    m.TryGetValue("data", out value);
                    replies[Convert.ToInt32(id)] = value;
                }
            }
            return replies;
        }

        void Command(params object[] command)
        {
            try { if (Connect()) ReadReplies(Send(command)); }
            catch (IOException) { Disconnect(); }
            catch (ObjectDisposedException) { Disconnect(); }
            catch (InvalidOperationException) { Disconnect(); }
        }

        public override PlayerStatus Read()
        {
            try
            {
                if (!Connect()) return null;
                int first = lastId + 1;
                foreach (string name in Properties) Send("get_property", name);
                Dictionary<int, object> r = ReadReplies(lastId);
                object[] v = new object[Properties.Length];
                for (int i = 0; i < v.Length; i++) r.TryGetValue(first + i, out v[i]);
                if (v[0] == null || v[1] == null) return new PlayerStatus { Time = -1 };
                bool stopped = Equals(v[2], true) || Equals(v[4], true);
                return new PlayerStatus
                {
                    Playing = !stopped, Paused = stopped, Time = Math.Max(0, Convert.ToDouble(v[0])),
                    Length = Convert.ToDouble(v[1]), Rate = v[3] == null ? 1 : Convert.ToDouble(v[3])
                };
            }
            catch (IOException) { Disconnect(); return null; }
            catch (ObjectDisposedException) { Disconnect(); return null; }
            catch (InvalidOperationException) { Disconnect(); return null; }
        }

        public override void Play() { Command("set_property", "pause", false); }
        public override void Pause() { Command("set_property", "pause", true); }
        public override void Seek(double seconds) { Command("seek", seconds, "absolute+exact"); }
        public override void SetRate(double rate) { Command("set_property", "speed", rate); }
        public override bool Fullscreen() { Command("set_property", "fullscreen", true); return true; }
        protected override void AskToClose() { Command("quit"); Disconnect(); }
    }
}
