// MPC-HC and MPC-BE, through their official remote API ("slave" mode): short text messages between two windows.
using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MidnightSync
{
    public class Mpc : PlayerApp
    {
        // Numbers from MpcApi.h in the MPC-HC source.
        const uint Connected = 0x50000000, State = 0x50000001, PlayMode = 0x50000002, NowPlaying = 0x50000003, Position = 0x50000007,
            CmdPlay = 0xA0000004, CmdPause = 0xA0000005, CmdSeek = 0xA0002000, CmdGetPosition = 0xA0003004,
            CmdFullscreen = 0xA0004000, CmdClose = 0xA0004006, CmdSpeed = 0xA0004008;
        const int CopyDataMessage = 0x4A;

        class Inbox : NativeWindow
        {
            readonly Mpc owner;
            public Inbox(Mpc owner) { this.owner = owner; CreateHandle(new CreateParams()); }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == CopyDataMessage)
                {
                    Native.CopyData d = (Native.CopyData)Marshal.PtrToStructure(m.LParam, typeof(Native.CopyData));
                    string text = d.Data == IntPtr.Zero ? "" : Marshal.PtrToStringUni(d.Data, d.Size / 2).TrimEnd('\0');
                    owner.Received(m.WParam, unchecked((uint)d.Kind.ToInt64()), text);
                    m.Result = new IntPtr(1);
                    return;
                }
                base.WndProc(ref m);
            }
        }

        readonly AutoResetEvent gotPosition = new AutoResetEvent(false);
        Inbox inbox;
        IntPtr player;
        volatile bool loaded, playing;
        double position, length, rate = 1;

        public Mpc(string exe) : base(exe) { }

        protected override void Open(string movie, double startAt)
        {
            if (inbox == null)
            {
                // The player answers by messaging a window, so give it a hidden one with its own thread.
                ManualResetEvent ready = new ManualResetEvent(false);
                Thread t = new Thread(() => { inbox = new Inbox(this); ready.Set(); Application.Run(); }) { IsBackground = true };
                t.SetApartmentState(ApartmentState.STA);
                t.Start();
                ready.WaitOne();
            }
            player = IntPtr.Zero;
            loaded = playing = false;
            position = length = 0;
            rate = 1;
            Run("/new /open \"" + movie + "\" /start " + ((long)(startAt * 1000)).ToString(CultureInfo.InvariantCulture)
                + " /slave " + inbox.Handle.ToInt64().ToString(CultureInfo.InvariantCulture));
        }

        void Received(IntPtr sender, uint kind, string text)
        {
            if (kind == Connected)
            {
                long handle;
                int process;
                if (!long.TryParse(text, out handle) || !Running) return;
                Native.GetWindowThreadProcessId(new IntPtr(handle), out process);
                if (process == Process.Id) player = new IntPtr(handle);
                return;
            }
            if (player == IntPtr.Zero || sender != player) return;
            if (kind == State) { loaded = text == "2"; if (!loaded) playing = false; }
            else if (kind == PlayMode) playing = text == "0";
            else if (kind == NowPlaying)
            {
                // title|author|description|file|seconds
                double seconds;
                if (double.TryParse(text.Substring(text.LastIndexOf('|') + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds)) length = seconds;
            }
            else if (kind == Position)
            {
                double seconds;
                if (double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds)) { position = seconds; gotPosition.Set(); }
            }
        }

        bool Send(uint kind, string text)
        {
            if (!Running || player == IntPtr.Zero) return false;
            IntPtr data = Marshal.StringToHGlobalUni(text), result;
            try
            {
                Native.CopyData d = new Native.CopyData { Kind = IntPtr.Size == 8 ? new IntPtr((long)kind) : new IntPtr(unchecked((int)kind)), Size = (text.Length + 1) * 2, Data = data };
                return Native.SendMessageTimeout(player, CopyDataMessage, inbox.Handle, ref d, 2, 1000, out result) != IntPtr.Zero;
            }
            finally { Marshal.FreeHGlobal(data); }
        }

        public override PlayerStatus Read()
        {
            if (!Running || player == IntPtr.Zero) return null;
            if (!loaded || length <= 0) return new PlayerStatus { Time = -1 };
            gotPosition.Reset();
            if (!Send(CmdGetPosition, "") || !gotPosition.WaitOne(500)) return null;
            return new PlayerStatus { Playing = playing, Paused = !playing, Time = position, Length = length, Rate = rate };
        }

        public override void Play() { Send(CmdPlay, ""); }
        public override void Pause() { Send(CmdPause, ""); }
        public override void Seek(double seconds) { Send(CmdSeek, seconds.ToString("0.000", CultureInfo.InvariantCulture)); }
        public override void SetRate(double value) { if (Send(CmdSpeed, value.ToString("0.00", CultureInfo.InvariantCulture))) rate = value; }
        // The API can only toggle fullscreen, so check first.
        public override bool Fullscreen() { return player != IntPtr.Zero && (Native.FillsScreen(player) || Send(CmdFullscreen, "")); }
        protected override void AskToClose() { Send(CmdClose, ""); }
    }
}
