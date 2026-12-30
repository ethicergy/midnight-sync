// Tests.exe                          simulated nights, no VLC needed
// Tests.exe live <player.exe> <movie> <scene> <seconds> <pauseAt> <pauseFor> [stopAfter]   a real player
using System;
using System.Collections.Generic;
using System.Threading;

namespace MidnightSync
{
    // A pretend VLC: refreshes its clock every 250 ms, and takes a moment to seek and to start.
    class FakePlayer : IPlayer
    {
        public double Pos, Rate = 1, SeekCost = 0.8, StartCost = 0.3, Drift = 0;
        public bool Playing, IgnoreRate, Coarse;
        public double SmallestStep { get { return Coarse ? 0.1 : 0.01; } }
        public double Fastest = 1;
        double shown, stall, sinceShown;

        public double SelfPauseAt = double.NaN;   // like VLC's "start paused" arriving late
        double clock;

        public void Advance(double dt)
        {
            clock += dt;
            if (clock >= SelfPauseAt) { SelfPauseAt = double.NaN; Pause(); }
            if (!Playing) return;
            double use = Math.Min(stall, dt);
            stall -= use;
            Pos += (dt - use) * (IgnoreRate ? 1 : Rate) * (1 + Drift);
            sinceShown += dt;
            if (sinceShown >= 0.25) { shown = Pos; sinceShown = 0; }
        }
        public PlayerStatus Read() { return new PlayerStatus { Playing = Playing, Paused = !Playing, Time = shown, Length = 20000, Rate = Rate }; }
        public void Play() { if (!Playing) { Playing = true; stall += StartCost; } }
        public void Pause() { Playing = false; shown = Pos; }
        public void Seek(double s) { if (Coarse) s = Math.Floor(s / 4) * 4; Pos = shown = s; stall = SeekCost; }
        public void SetRate(double r) { if (Coarse && Math.Abs(r - 1) < 0.04) r = 1; Rate = r; Fastest = Math.Max(Fastest, r); }
        public int FullscreenAsks;
        public bool Fullscreen() { return Playing && ++FullscreenAsks == 3; }   // refuses twice, like VLC while it opens its window

    }

    static class Tests
    {
        static int failed;
        static void Check(bool ok, string name) { Console.WriteLine((ok ? "ok    " : "FAIL  ") + name); if (!ok) failed++; }

        class Night
        {
            public FakePlayer P = new FakePlayer();
            public Engine E;
            public double StartedAt = double.NaN;   // seconds after the ideal start
            public double RateInQuietZone = 0;
        }

        // armBefore: seconds between arming and midnight. pauses: {film position, how long}.
        static Night Run(double scene, double armBefore, double[][] pauses, Action<FakePlayer> setup, double lag)
        {
            Night n = new Night();
            if (setup != null) setup(n.P);
            DateTime target = new DateTime(2026, 12, 31, 18, 30, 0, DateTimeKind.Utc);
            n.E = new Engine(target, scene, lag, true);
            Queue<double[]> left = new Queue<double[]>(pauses ?? new double[0][]);
            double resumeAt = double.NaN, dt = 0.1;
            double truth = double.NaN;
            for (long i = 0; ; i++)
            {
                double t = -armBefore + i * dt;
                if (t > 1) break;
                n.E.Step(target.AddSeconds(t), n.P);
                if (n.P.Playing && double.IsNaN(n.StartedAt)) n.StartedAt = t + scene + lag;
                if (t > -118 && t < -1 && n.E.Phase == Phase.Syncing) n.RateInQuietZone = Math.Max(n.RateInQuietZone, n.P.Rate);
                if (left.Count > 0 && n.P.Playing && n.E.Phase == Phase.Syncing && n.P.Pos >= left.Peek()[0]) { n.P.Pause(); resumeAt = t + left.Dequeue()[1]; }
                if (!double.IsNaN(resumeAt) && t >= resumeAt) { n.P.Play(); resumeAt = double.NaN; }
                if (Math.Abs(t) < dt / 2) truth = n.P.Pos - scene - lag;
                n.P.Advance(dt);
            }
            error = truth;
            return n;
        }
        static double error;

        static void Simulate()
        {
            double v;
            Check(TimeText.TryParse("2:22:38.95", out v) && Math.Abs(v - 8558.95) < 1e-9, "reads 2:22:38.95");
            Check(TimeText.TryParse("22:38", out v) && v == 1358, "reads 22:38");
            Check(!TimeText.TryParse("2:75:00", out v) && !TimeText.TryParse("abc", out v) && !TimeText.TryParse("-5", out v) && !TimeText.TryParse("", out v), "rejects nonsense times");
            Check(TimeText.Format(8558.95, 2) == "2:22:38.95" && TimeText.Format(59.999, 2) == "0:01:00.00", "writes times");
            Check(Vlc.ParseStatus("MS1 playing 602041 1500020 1100").Rate == 1.1 && Vlc.ParseStatus("<html>") == null, "reads VLC replies");
            Check(Settings.NextNewYear(new DateTime(2026, 12, 30)) == new DateTime(2027, 1, 1), "next new year");

            const double T = 8558.95;
            DateTime midnight = new DateTime(2027, 1, 1, 0, 0, 0);
            Engine plan = new Engine(midnight, T, 0, false);
            Check(plan.StartTime == new DateTime(2026, 12, 31, 21, 37, 21, 50), "Tenet starts at 21:37:21.05");

            Night n = Run(T, 5 * 3600, null, null, 0);
            Check(Math.Abs(n.StartedAt) < 0.15 && Math.Abs(error) < 0.2 && n.E.Jumps == 0, "armed 5 h early: starts on time, lands " + error.ToString("0.000"));
            Check(n.P.FullscreenAsks == 3, "keeps asking for fullscreen until it works, then stops");
            n = Run(4.2 * 3600, 5 * 3600, null, null, 0);
            Check(Math.Abs(error) < 0.2 && n.E.Jumps == 0, "extended LOTR length lands " + error.ToString("0.000"));
            n = Run(T, 3600, null, null, 0);
            Check(Math.Abs(error) < 0.2 && n.E.Jumps == 1, "armed late: joins and lands " + error.ToString("0.000"));
            foreach (double at in new[] { 0.3, 1.0, 2.0, 3.0 })
            {
                n = Run(T, 3600, null, p => { p.Playing = at < 1.5; p.SelfPauseAt = at; }, 0);
                Check(Math.Abs(error) < 0.2, "VLC pausing itself " + at + " s into a late join doesn't strand it, lands " + error.ToString("0.000"));
            }
            n = Run(T, 9000, new[] { new[] { 1000.0, 300.0 } }, null, 0);
            Check(Math.Abs(error) < 0.2 && n.E.Jumps == 0 && n.P.Fastest <= 1.101, "5 min pause: caught up by speed alone, lands " + error.ToString("0.000"));
            Check(n.RateInQuietZone <= 1.031, "normal speed near the scene");
            n = Run(T, 9000, new[] { new[] { 1000.0, 300.0 }, new[] { 4000.0, 420.0 }, new[] { 6000.0, 60.0 } }, null, 0);
            Check(Math.Abs(error) < 0.2 && n.RateInQuietZone <= 1.031, "three pauses land " + error.ToString("0.000") + ", jumps " + n.E.Jumps);
            n = Run(T, 9000, new[] { new[] { 5000.0, 1800.0 } }, null, 0);
            Check(Math.Abs(error) < 0.2 && n.E.Jumps >= 1 && n.E.Jumps <= 2, "30 min pause: skips only the rest, lands " + error.ToString("0.000"));
            n = Run(T, 9000, new[] { new[] { T - 60, 20.0 } }, null, 0);
            Check(Math.Abs(error) < 0.2, "20 s pause in the last minute lands " + error.ToString("0.000"));
            n = Run(T, 9000, new[] { new[] { 1000.0, 300.0 } }, p => p.IgnoreRate = true, 0);
            Check(Math.Abs(error) < 0.35 && !n.E.SpeedWorks, "speed ignored by VLC: jumps instead, lands " + error.ToString("0.000"));
            n = Run(T, 9000, new[] { new[] { 1000.0, 300.0 } }, p => p.Coarse = true, 0);
            Check(Math.Abs(error) < 0.2 && n.E.Jumps == 0, "coarse speed steps, 5 min pause, lands " + error.ToString("0.000") + ", jumps " + n.E.Jumps);
            n = Run(T, 3600, new[] { new[] { 7000.0, 1200.0 } }, p => p.Coarse = true, 0);
            Check(Math.Abs(error) < 0.2, "jumps only to keyframes, late join and 20 min pause, lands " + error.ToString("0.000") + ", jumps " + n.E.Jumps);
            n = Run(T, 9000, null, p => p.Drift = -0.0005, 0);
            Check(Math.Abs(error) < 0.2 && n.E.Jumps == 0, "slow playback clock is trimmed, lands " + error.ToString("0.000"));
            n = Run(T, 9000, null, null, 0.2);
            Check(Math.Abs(error) < 0.2, "200 ms screen delay is respected");
            n = Run(T, 9000, new[] { new[] { T - 30, 600.0 } }, null, 0);
            Check(n.E.Phase == Phase.Done && !n.E.SceneError.HasValue, "paused through midnight: ends calmly");
        }

        static void Live(string[] a)
        {
            double scene = double.Parse(a[3]), total = double.Parse(a[4]), pauseAt = double.Parse(a[5]), pauseFor = double.Parse(a[6]);
            PlayerApp player = PlayerChoice.From(a[1]).Create();
            player.Launch(a[2], 0);
            DateTime begin = DateTime.UtcNow, target = begin.AddSeconds(total);
            Engine e = new Engine(target, scene, 0, true);
            bool paused = false, resumed = pauseFor <= 0;
            string last = "";
            double nextPrint = 0;
            double stopAfter = a.Length > 7 ? double.Parse(a[7]) : total + 5;
            while (e.Phase != Phase.Done)
            {
                if ((DateTime.UtcNow - begin).TotalSeconds > stopAfter)
                {
                    Console.WriteLine("stopped early at speed {0}, {1:0.00} s behind, speed works: {2}", player.Read().Rate, e.Behind, e.SpeedWorks);
                    player.Close();
                    return;
                }
                DateTime now = DateTime.UtcNow;
                double t = (now - begin).TotalSeconds;
                e.Step(now, player);
                if (!resumed && !paused && t >= pauseAt) { player.Pause(); paused = true; Console.WriteLine("-- pause"); }
                if (paused && !resumed && t >= pauseAt + pauseFor) { player.Play(); resumed = true; Console.WriteLine("-- play"); }
                if (e.Message != last || t >= nextPrint) { Console.WriteLine("{0,6:0.0}s  behind {1,7:0.000}  {2}", t, e.Behind, e.Message); last = e.Message; nextPrint = t + 5; }
                Thread.Sleep(80);
            }
            Check(e.SceneError.HasValue && Math.Abs(e.SceneError.Value) < 0.5, "landed, error " + e.SceneError);
            player.Close();
        }

        static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "live") Live(args); else Simulate();
            Console.WriteLine(failed == 0 ? "ALL PASSED" : failed + " FAILED");
            return failed;
        }
    }
}
