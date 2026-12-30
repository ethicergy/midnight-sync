// Internet clock check, keep-awake and saved settings.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;

namespace MidnightSync
{
    /// <summary>The PC clock, corrected with internet time (NTP) when that can be reached.</summary>
    public class TrueClock
    {
        static readonly string[] Servers = { "time.windows.com", "pool.ntp.org", "time.google.com" };
        long correctionTicks;
        volatile bool known;

        public bool Known { get { return known; } }
        public TimeSpan Correction { get { return new TimeSpan(Interlocked.Read(ref correctionTicks)); } }
        public DateTime UtcNow { get { return DateTime.UtcNow + Correction; } }

        /// <summary>Takes a few seconds at worst. Returns false and keeps the last value if no server answers.</summary>
        public bool Refresh()
        {
            foreach (string server in Servers)
            {
                TimeSpan best = TimeSpan.Zero;
                double bestTrip = double.MaxValue;
                for (int i = 0; i < 3; i++)
                {
                    TimeSpan offset;
                    double trip;
                    if (!Query(server, out offset, out trip)) break;
                    if (trip < bestTrip) { bestTrip = trip; best = offset; }
                }
                if (bestTrip > 0.5) continue;
                Interlocked.Exchange(ref correctionTicks, best.Ticks);
                known = true;
                return true;
            }
            return false;
        }

        static bool Query(string server, out TimeSpan offset, out double trip)
        {
            offset = TimeSpan.Zero;
            trip = 0;
            try
            {
                byte[] data = new byte[48];
                data[0] = 0x1B;
                using (UdpClient udp = new UdpClient(AddressFamily.InterNetwork))
                {
                    udp.Client.ReceiveTimeout = 1500;
                    udp.Connect(server, 123);
                    DateTime sent = DateTime.UtcNow;
                    System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
                    udp.Send(data, data.Length);
                    IPEndPoint from = null;
                    data = udp.Receive(ref from);
                    trip = watch.Elapsed.TotalSeconds;
                    if (data.Length < 48 || data[1] == 0 || data[1] > 15) return false;
                    DateTime received = ReadStamp(data, 32), replied = ReadStamp(data, 40);
                    DateTime back = sent.AddSeconds(trip);
                    offset = new TimeSpan(((received - sent).Ticks + (replied - back).Ticks) / 2);
                    return true;
                }
            }
            catch (SocketException) { return false; }
        }

        static DateTime ReadStamp(byte[] d, int at)
        {
            uint whole = (uint)(d[at] << 24 | d[at + 1] << 16 | d[at + 2] << 8 | d[at + 3]);
            uint part = (uint)(d[at + 4] << 24 | d[at + 5] << 16 | d[at + 6] << 8 | d[at + 7]);
            double seconds = whole + part / 4294967296.0;
            if (whole < 0x80000000) seconds += 4294967296.0;   // NTP's counter wraps in 2036
            return new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks((long)(seconds * 1e7));
        }
    }

    public static class KeepAwake
    {
        [DllImport("kernel32.dll")]
        static extern uint SetThreadExecutionState(uint flags);

        /// <summary>Holds sleep and screen-off until released or the app closes. Always call from the same thread.</summary>
        public static bool Set(bool on)
        {
            const uint Continuous = 0x80000000, System = 1, Display = 2;
            return SetThreadExecutionState(on ? Continuous | System | Display : Continuous) != 0;
        }
    }

    public class Settings
    {
        public static readonly string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MidnightSync");
        static string FilePath { get { return Path.Combine(Folder, "settings.txt"); } }

        public string Movie = "";
        public string Scene = "";
        public string Player = "";
        public DateTime Target = NextNewYear(DateTime.Now);
        public int LagMs = 0;
        public bool Fullscreen = true;

        public static DateTime NextNewYear(DateTime now) { return new DateTime(now.Year + 1, 1, 1); }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                Dictionary<string, string> map = new Dictionary<string, string>();
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int i = line.IndexOf('=');
                    if (i > 0) map[line.Substring(0, i)] = line.Substring(i + 1);
                }
                string v; DateTime d; int n;
                if (map.TryGetValue("movie", out v)) s.Movie = v;
                if (map.TryGetValue("scene", out v)) s.Scene = v;
                if (map.TryGetValue("vlc", out v)) s.Player = v;      // name used by version 1.0
                if (map.TryGetValue("player", out v)) s.Player = v;
                if (map.TryGetValue("target", out v)
                    && DateTime.TryParseExact(v, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)
                    && d > DateTime.Now) s.Target = d;
                if (map.TryGetValue("lagms", out v) && int.TryParse(v, out n)) s.LagMs = Math.Max(-5000, Math.Min(5000, n));
                if (map.TryGetValue("fullscreen", out v)) s.Fullscreen = v != "no";
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllLines(FilePath, new[] {
                    "movie=" + Movie, "scene=" + Scene, "player=" + Player,
                    "target=" + Target.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    "lagms=" + LagMs, "fullscreen=" + (Fullscreen ? "yes" : "no") });
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
