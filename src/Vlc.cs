// Starts VLC and controls it through its own web interface, reachable from this PC only.
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace MidnightSync
{
    public class Vlc : PlayerApp
    {
        // VLC's stock page only reports whole seconds. This one reports milliseconds.
        const string Page = @"<?vlc
local cmd=_GET['command']
local val=tonumber(_GET['val'] or '')
local input=vlc.object.input()
if cmd=='play' then vlc.playlist.play()
elseif cmd=='pause' then vlc.playlist.pause()
elseif cmd=='seek' and input then vlc.var.set(input,'time',val*1000)
elseif cmd=='rate' and input then vlc.var.set(input,'rate',val/1000)
elseif cmd=='full' then vlc.video.fullscreen('on')
elseif cmd=='quit' then vlc.misc.quit() end
local t,l,r=-1,-1,1000
if input then
t=math.floor(vlc.var.get(input,'time')/1000)
l=math.floor(vlc.var.get(input,'length')/1000)
r=math.floor(vlc.var.get(input,'rate')*1000+0.5)
end
print(string.format('MS1 %s %d %d %d',vlc.playlist.status(),t,l,r))
?>";

        string password;
        int port;

        public Vlc(string exe) : base(exe) { }

        protected override void Open(string movie, double startAt)
        {
            string web = Path.Combine(Settings.Folder, "vlc-page");
            Directory.CreateDirectory(web);
            File.WriteAllText(Path.Combine(web, "sync.json"), Page);
            File.WriteAllText(Path.Combine(web, "index.html"), "Midnight Sync");

            byte[] secret = new byte[16];
            using (RandomNumberGenerator random = RandomNumberGenerator.Create()) random.GetBytes(secret);
            password = BitConverter.ToString(secret).Replace("-", "");
            TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            // These apply to this VLC window only; the user's saved VLC preferences are not touched.
            // Passthrough is off because raw DTS/Dolby output can't be sped up.
            string arguments = "--extraintf=http --http-host=127.0.0.1 --http-port=" + port
                + " --http-password=" + password + " --http-src=\"" + web + "\""
                + " --no-one-instance --no-one-instance-when-started-from-file --start-paused --rate=1"
                + " --no-loop --no-repeat --no-random --no-input-fast-seek --qt-continue=0"
                + " --no-qt-privacy-ask --no-video-title-show --mmdevice-passthrough=0 "
                + "--start-time=" + startAt.ToString("0.###", CultureInfo.InvariantCulture) + " -- \"" + new Uri(movie).AbsoluteUri + "\"";
            Run(arguments);
        }

        string Send(string query)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/sync.json" + query);
            request.Proxy = null;
            request.Timeout = 2000;
            request.ReadWriteTimeout = 2000;
            request.Headers["Authorization"] = "Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes(":" + password));
            using (WebResponse response = request.GetResponse())
            using (StreamReader reader = new StreamReader(response.GetResponseStream()))
                return reader.ReadToEnd();
        }

        void Command(string name, double? value)
        {
            if (!Running) return;
            string query = "?command=" + name;
            if (value.HasValue) query += "&val=" + ((long)Math.Round(value.Value)).ToString(CultureInfo.InvariantCulture);
            try { Send(query); } catch (WebException) { } catch (IOException) { }
        }

        public override PlayerStatus Read()
        {
            if (!Running) return null;
            try { return ParseStatus(Send("")); }
            catch (WebException) { return null; }
            catch (IOException) { return null; }
        }

        public static PlayerStatus ParseStatus(string text)
        {
            string[] p = (text ?? "").Trim().Split(' ');
            long time, length, rate;
            if (p.Length != 5 || p[0] != "MS1" || !long.TryParse(p[2], out time)
                || !long.TryParse(p[3], out length) || !long.TryParse(p[4], out rate)) return null;
            return new PlayerStatus
            {
                Playing = p[1] == "playing", Paused = p[1] == "paused",
                Time = time / 1000.0, Length = length / 1000.0, Rate = rate / 1000.0
            };
        }

        // VLC's "pause" is a toggle, so check before using it.
        public override void Pause()
        {
            PlayerStatus s = Read();
            if (s != null && s.Playing) Command("pause", null);
        }

        public override void Play() { Command("play", null); }
        public override void Seek(double seconds) { Command("seek", seconds * 1000); }
        public override void SetRate(double rate) { Command("rate", rate * 1000); }
        public override bool Fullscreen()
        {
            // While VLC has no video window yet, the page fails and there is no proper reply.
            if (!Running) return false;
            try { return ParseStatus(Send("?command=full")) != null; }
            catch (WebException) { return false; }
            catch (IOException) { return false; }
        }

        protected override void AskToClose() { Command("quit", null); }
    }
}
