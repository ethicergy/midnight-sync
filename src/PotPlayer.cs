// PotPlayer, through the window messages its remote controls use. Widely used, but not officially documented.
using System;
using System.Globalization;
using System.Threading;

namespace MidnightSync
{
    public class PotPlayer : PlayerApp
    {
        const int User = 0x400, GetLength = 0x5002, GetTime = 0x5004, SetTime = 0x5005, GetState = 0x5006, SetState = 0x5007, SendKey = 0x5010;
        IntPtr window;
        double rate = 1;
        DateTime lastKey = DateTime.MinValue;

        public PotPlayer(string exe) : base(exe) { }

        // Its speed keys move in steps of 0.1. That also finishes off jumps, which only land on the nearest keyframe.
        public override double SmallestStep { get { return 0.1; } }

        protected override void Open(string movie, double startAt)
        {
            window = IntPtr.Zero;
            rate = 1;
            Run("\"" + movie + "\" /new /seek=" + TimeSpan.FromSeconds(startAt).ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture));
        }

        bool Ask(int what, long value, out long answer)
        {
            answer = 0;
            if (!Running) return false;
            if (window == IntPtr.Zero || !Native.IsWindow(window)) window = Native.FindWindow(Process.Id, "PotPlayer");
            if (window == IntPtr.Zero) return false;
            IntPtr result;
            if (Native.SendMessageTimeout(window, User, new IntPtr(what), new IntPtr(value), 2, 1000, out result) == IntPtr.Zero) return false;
            answer = result.ToInt64();
            return true;
        }

        void Tell(int what, long value) { long ignored; Ask(what, value, out ignored); }

        public override PlayerStatus Read()
        {
            long state, time, length;
            if (!Ask(GetState, 0, out state) || !Ask(GetTime, 0, out time) || !Ask(GetLength, 0, out length)) return null;
            state = (int)state;
            return new PlayerStatus { Playing = state == 2, Paused = state == 1, Time = time / 1000.0, Length = length / 1000.0, Rate = rate };
        }

        public override void Play() { Tell(SetState, 2); }
        public override void Pause() { Tell(SetState, 1); }
        public override void Seek(double seconds) { Tell(SetTime, (long)Math.Round(seconds * 1000)); }

        // Default keys: Z is normal speed, C is 0.1 faster, X is 0.1 slower. PotPlayer handles keys with a short
        // delay and mixes them up when they come too quickly, so leave a gap, and send none that aren't needed.
        public override void SetRate(double value)
        {
            double wanted = value > 1.05 ? 1.1 : value < 0.96 ? 0.9 : 1;
            if (wanted == rate) return;
            if (rate != 1) PressKey('Z');
            if (wanted != 1) PressKey(wanted > 1 ? 'C' : 'X');
            rate = wanted;
        }

        void PressKey(char key)
        {
            int wait = (int)(400 - (DateTime.UtcNow - lastKey).TotalMilliseconds);
            if (wait > 0 && wait <= 400) Thread.Sleep(wait);
            Tell(SendKey, key);
            lastKey = DateTime.UtcNow;
        }
        public override bool Fullscreen()
        {
            return ToggleUntilFullscreen(window, () => Tell(SendKey, 0x0D));   // Enter
        }

        protected override void AskToClose() { Process.CloseMainWindow(); }
    }
}
