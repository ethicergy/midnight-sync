// The timing brain. Knows nothing about windows or VLC, so it can be tested on its own.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace MidnightSync
{
    public static class TimeText
    {
        /// <summary>Reads "2:22:38.95", "22:38" or "95.5" as seconds.</summary>
        public static bool TryParse(string text, out double seconds)
        {
            seconds = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string[] parts = text.Trim().Replace(',', '.').Split(':');
            if (parts.Length > 3) return false;
            double total = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                double value;
                if (!double.TryParse(parts[i], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)) return false;
                if (i > 0 && value >= 60) return false;
                if (i < parts.Length - 1 && value != Math.Floor(value)) return false;
                total = total * 60 + value;
            }
            if (total > 7 * 24 * 3600) return false;
            seconds = total;
            return true;
        }

        public static string Format(double seconds, int decimals)
        {
            double scale = Math.Pow(10, decimals);
            long units = (long)Math.Round(Math.Max(0, seconds) * scale);
            long whole = units / (long)scale;
            string text = string.Format("{0}:{1:00}:{2:00}", whole / 3600, whole / 60 % 60, whole % 60);
            if (decimals > 0) text += "." + (units % (long)scale).ToString().PadLeft(decimals, '0');
            return text;
        }
    }

    public class PlayerStatus
    {
        public bool Playing;
        public bool Paused;
        public double Time;     // seconds
        public double Length;   // seconds
        public double Rate = 1;
        public bool Loaded { get { return (Playing || Paused) && Time >= 0 && Length > 0; } }
    }

    public interface IPlayer
    {
        PlayerStatus Read();    // null when the player can't be reached
        void Play();
        void Pause();
        void Seek(double seconds);
        void SetRate(double rate);
        bool Fullscreen();      // false when the player isn't ready for it yet
        double SmallestStep { get; }   // smallest speed change the player can make
    }

    public enum Phase { Countdown, Syncing, Done, Off }

    public class Engine
    {
        public const double CatchUpRate = 1.10;
        public const double SlowRate = 0.95;
        public const double GentleStep = 0.03;    // barely noticeable
        public const double QuietZone = 120;      // no real catching up this close to the scene

        const double TrimLimit = 1.5;             // errors below this get a barely noticeable speed change
        const double Deadband = 0.12;             // errors below this are left alone
        const double SettleSeconds = 1.5;         // let VLC refill its buffers after a jump or start

        readonly DateTime target;
        readonly double scene;
        readonly double lag;
        readonly bool fullscreen;

        struct Sample { public DateTime At; public double Behind; }
        readonly List<Sample> samples = new List<Sample>();

        DateTime quietUntil = DateTime.MinValue;
        DateTime lastRateSet = DateTime.MinValue;
        DateTime catchStart = DateTime.MinValue;
        double catchStartBehind;
        double wantedRate = 1;
        double seekDelay = 0.3;
        bool measureSeek;
        bool wasPlaying;
        bool rewound;
        int retries;
        bool wantFullscreen;
        DateTime lastFullscreenTry = DateTime.MinValue;
        DateTime loadedAt = DateTime.MinValue;
        DateTime startedAt = DateTime.MinValue;
        DateTime lastReplay = DateTime.MinValue;

        public Phase Phase { get; private set; }
        public string Message { get; private set; }
        public double Behind { get; private set; }     // seconds; negative means ahead
        public bool SpeedWorks { get; private set; }
        public double? SceneError { get; private set; }
        public int Jumps { get; private set; }

        /// <param name="lag">How late the picture and sound reach you (TV, Bluetooth). The film runs this much early.</param>
        public Engine(DateTime targetUtc, double sceneSeconds, double lag, bool fullscreen)
        {
            target = targetUtc;
            scene = sceneSeconds;
            this.lag = lag;
            this.fullscreen = fullscreen;
            SpeedWorks = true;
            Phase = Phase.Countdown;
            Message = "Loading the movie...";
        }

        public DateTime StartTime { get { return target.AddSeconds(-(scene + lag)); } }

        public double Expected(DateTime now)
        {
            return scene + lag - (target - now).TotalSeconds;
        }

        /// <summary>How many seconds can be won back by speeding up before the quiet zone.</summary>
        public static double Recoverable(double toScene)
        {
            return Math.Max(0, toScene - QuietZone) * (CatchUpRate - 1);
        }

        public void SyncOff(IPlayer player)
        {
            if (Phase == Phase.Syncing) player.SetRate(1);
            Phase = Phase.Off;
            Message = "Sync is off. The player is all yours.";
        }

        public void Step(DateTime now, IPlayer player)
        {
            if (Phase == Phase.Done || Phase == Phase.Off) return;

            double toScene = (target - now).TotalSeconds;
            PlayerStatus s = player.Read();
            if (toScene <= 0) { Finish(player, s, now); return; }
            if (s == null) { Message = "Waiting for the player..."; samples.Clear(); loadedAt = DateTime.MinValue; rewound = false; return; }
            if (!s.Loaded) { Message = "No movie is loaded in the player. Click Sync off, then Arm again."; samples.Clear(); wasPlaying = false; return; }

            if (Phase == Phase.Countdown) StepCountdown(now, player, s);
            else StepSync(now, toScene, player, s);
        }

        void Finish(IPlayer player, PlayerStatus s, DateTime now)
        {
            if (Phase == Phase.Syncing && s != null && s.Loaded)
            {
                if (s.Playing) SceneError = Behind;
                if (wantedRate != 1) player.SetRate(1);
            }
            Phase = Phase.Done;
            Message = SceneError.HasValue
                ? string.Format(CultureInfo.InvariantCulture, "Happy New Year! The scene landed within {0:0.00} s.", Math.Abs(SceneError.Value))
                : "Happy New Year! The movie wasn't playing at the big moment.";
        }

        void StepCountdown(DateTime now, IPlayer player, PlayerStatus s)
        {
            // VLC reports the movie as loaded slightly before its own "start paused" takes effect.
            if (loadedAt == DateTime.MinValue) loadedAt = now;
            if ((now - loadedAt).TotalSeconds < 1.5) return;

            double expected = Expected(now);
            if (expected < 0)
            {
                if (s.Playing) { player.Pause(); rewound = false; }
                else if (!rewound) { if (s.Time > 0.05) player.Seek(0); rewound = true; }
                Message = "Armed. The movie will start by itself.";
                return;
            }

            if (expected > 1)
            {
                player.Seek(expected + seekDelay);
                measureSeek = true;
                Jumps++;
            }
            if (!s.Playing) player.Play();
            wantFullscreen = fullscreen;
            Phase = Phase.Syncing;
            startedAt = now;
            wasPlaying = true;
            Restart(now);
            Message = "Playing.";
        }

        void Restart(DateTime now)
        {
            samples.Clear();
            quietUntil = now.AddSeconds(SettleSeconds);
            catchStart = DateTime.MinValue;
        }

        void StepSync(DateTime now, double toScene, IPlayer player, PlayerStatus s)
        {
            double behindNow = Expected(now) - s.Time;

            if (!s.Playing)
            {
                // Nobody pauses a movie in its first seconds: our own start didn't take, so press play again.
                double sinceStart = (now - startedAt).TotalSeconds;
                if (sinceStart < 5)
                {
                    if (sinceStart > 0.5 && (now - lastReplay).TotalSeconds > 0.5) { lastReplay = now; player.Play(); }
                    wasPlaying = false;
                    return;
                }
                wasPlaying = false;
                samples.Clear();
                Behind = behindNow;
                Message = PausedMessage(toScene);
                return;
            }

            if (!wasPlaying)
            {
                // Just resumed. The position is exact here, so make up lost ground straight away.
                wasPlaying = true;
                retries = 0;
                Behind = behindNow;
                Restart(now);
                if (behindNow > TrimLimit || behindNow < -TrimLimit) { Correct(now, toScene, player); return; }
            }

            // Some players have no video window until they really play, so keep asking for a while.
            if (wantFullscreen && (now - lastFullscreenTry).TotalSeconds > 0.4)
            {
                lastFullscreenTry = now;
                if (player.Fullscreen() || (now - startedAt).TotalSeconds > 15) wantFullscreen = false;
            }

            if (now < quietUntil) return;

            // VLC only refreshes its clock about four times a second, so the smallest lag seen lately is the true one.
            if (samples.Count > 0 && Math.Abs(samples[samples.Count - 1].Behind - behindNow) > 1.2) Restart(now);
            samples.Add(new Sample { At = now, Behind = behindNow });
            while (samples.Count > 0 && (now - samples[0].At).TotalSeconds > 1.0) samples.RemoveAt(0);
            if (samples.Count < 5 || (now - samples[0].At).TotalSeconds < 0.6) return;

            double best = double.MaxValue;
            foreach (Sample x in samples) best = Math.Min(best, x.Behind);
            Behind = best;

            if (measureSeek)
            {
                measureSeek = false;
                seekDelay = Math.Max(0, Math.Min(5, seekDelay + Behind));
            }
            Correct(now, toScene, player);
        }

        void Correct(DateTime now, double toScene, IPlayer player)
        {
            double size = Math.Abs(Behind);

            // The last few seconds belong to the movie.
            if (toScene < 3 && size < 3) { ApplyRate(now, player, 1); return; }

            // Without speed changes, a second jump (now that the seek time is known) is the only way to fine-tune.
            if (!SpeedWorks && size > 0.3 && size <= TrimLimit && toScene > 10 && retries < 2)
            {
                retries++;
                Jump(now, player, size, "Adjusted by");
                return;
            }

            double step = Math.Max(GentleStep, player.SmallestStep);
            if (size <= TrimLimit)
            {
                bool finishingCatchUp = wantedRate == CatchUpRate && Behind > 0.15;
                if (finishingCatchUp && toScene > QuietZone) { ApplyRate(now, player, CatchUpRate); }
                else if (size > Deadband || (Trimming && size > 0.03 && Math.Sign(Behind) == Math.Sign(wantedRate - 1)))
                    ApplyRate(now, player, Behind > 0 ? 1 + step : 1 - step);
                else ApplyRate(now, player, 1);
                catchStart = DateTime.MinValue;
                Message = size < 0.5 ? "Playing, in sync." : "Playing, fine-tuning.";
                return;
            }

            if (Behind < 0)
            {
                if (size > 5 || toScene < QuietZone) Jump(now, player, size, "Went back");
                else { ApplyRate(now, player, SlowRate); Message = "Slightly ahead, easing off."; }
                return;
            }

            CheckSpeedWorks(now);
            double canRecover = SpeedWorks ? Recoverable(toScene) : 0;
            if (Behind > canRecover + (wantedRate == CatchUpRate ? 2 : 0))
            {
                // Keep a little slack so the rest really is recovered in time.
                double keep = canRecover < 3 ? 0 : canRecover * 0.95;
                Jump(now, player, Behind - keep, "Skipped ahead");
                return;
            }
            ApplyRate(now, player, CatchUpRate);
            if (catchStart == DateTime.MinValue && now >= quietUntil) { catchStart = now; catchStartBehind = Behind; }
            Message = string.Format("{0} behind, catching up at 1.1x (about {1}).",
                Words(Behind), Words(Behind / (CatchUpRate - 1)));
        }

        bool Trimming { get { return wantedRate != 1; } }

        // Some setups ignore speed changes, or can't keep up with them. Notice, and jump instead.
        void CheckSpeedWorks(DateTime now)
        {
            if (catchStart == DateTime.MinValue || wantedRate != CatchUpRate) return;
            double ran = (now - catchStart).TotalSeconds;
            if (ran < 20) return;
            if (catchStartBehind - Behind < ran * (CatchUpRate - 1) * 0.4) SpeedWorks = false;
            catchStart = now;
            catchStartBehind = Behind;
        }

        void Jump(DateTime now, IPlayer player, double amount, string verb)
        {
            bool forward = Behind > 0;
            double left = forward ? Behind - amount : 0;
            player.Seek(Math.Max(0, Expected(now) - left + seekDelay));
            measureSeek = left == 0;
            Jumps++;
            Restart(now);
            double rate = left > TrimLimit ? CatchUpRate : 1;
            ApplyRate(now, player, rate);
            Message = verb + " " + Words(amount) + ".";
        }

        void ApplyRate(DateTime now, IPlayer player, double rate)
        {
            if (rate == wantedRate && (now - lastRateSet).TotalSeconds < 5) return;
            if (rate != wantedRate) samples.Clear();
            else if (rate == 1 && lastRateSet == DateTime.MinValue) return;
            player.SetRate(rate);
            wantedRate = rate;
            lastRateSet = now;
        }

        string PausedMessage(double toScene)
        {
            if (Behind < TrimLimit) return "Paused.";
            double can = SpeedWorks ? Recoverable(toScene) : 0;
            string plan = Behind <= can
                ? "Will catch up at 1.1x."
                : "Will skip " + Words(can < 3 ? Behind : Behind - can * 0.95) + " when you press play.";
            return "Paused, " + Words(Behind) + " behind. " + plan;
        }

        public static string Words(double seconds)
        {
            int t = (int)Math.Round(Math.Abs(seconds));
            if (t < 60) return t + " s";
            if (t < 3600) return (t / 60) + " min " + (t % 60) + " s";
            return (t / 3600) + " h " + (t / 60 % 60) + " min";
        }
    }
}
