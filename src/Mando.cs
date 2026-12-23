using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace MacWin.Juegos
{
    /// <summary>What the user asks for in console mode, whatever the device.</summary>
    public enum Cmd { Up, Down, Left, Right, Ok, Back, Options, System, Perf, Fav, Prev, Next }

    /// <summary>
    /// Reads the game controllers: Xbox and compatible ones through XInput, and the PlayStation ones (which XInput
    /// doesn't see) through the old joystick API. No driver or library to install.
    /// </summary>
    public class Mando
    {
        // the XInput bits; the PlayStation buttons are translated to these
        const int UP = 1, DOWN = 2, LEFT = 4, RIGHT = 8, START = 0x10, SELECT = 0x20, LB = 0x100, RB = 0x200, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;
        const int DIRS = UP | DOWN | LEFT | RIGHT;

        static readonly (int bit, Cmd cmd)[] Map =
        {
            (A, Cmd.Ok), (B, Cmd.Back), (X, Cmd.Perf), (Y, Cmd.Fav), (START, Cmd.Options), (SELECT, Cmd.System), (LB, Cmd.Prev), (RB, Cmd.Next),
        };

        /// <summary>A button was pressed, with the app in front.</summary>
        public event Action<Cmd> Pressed;
        /// <summary>A controller was connected or disconnected, or the one in use is now of another brand.</summary>
        public event Action Changed;
        public bool Connected { get; private set; }
        /// <summary>The controller used last is a PlayStation one.</summary>
        public bool PlayStation { get; private set; }
        /// <summary>It is a DualSense (PS5), whose Share button is called Create.</summary>
        public bool DualSense { get; private set; }

        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Input);
        readonly Func<bool> active;
        int prev;
        DateTime nextRepeat = DateTime.MaxValue, nextProbe = DateTime.MinValue;
        readonly bool[] slots = new bool[4];
        readonly List<uint> sony = new List<uint>();

        /// <param name="active">Whether the app is in front: otherwise the buttons belong to the game.</param>
        public Mando(Func<bool> active)
        {
            this.active = active;
            timer.Tick += (s, e) => Poll();
        }

        public void Start() { prev = -1; nextProbe = DateTime.MinValue; timer.Interval = TimeSpan.FromMilliseconds(16); timer.Start(); }
        public void Stop() => timer.Stop();

        void Poll()
        {
            bool front = active();
            var every = TimeSpan.FromMilliseconds(front && Connected ? 16 : 100);
            if (timer.Interval != every) timer.Interval = every;
            Feed(Read(), front, DateTime.Now);
        }

        /// <summary>Turns the buttons held now into presses, with repetition for the directions.</summary>
        public void Feed(int now, bool front, DateTime t)
        {
            // buttons already held when it starts are not presses
            if (prev < 0) prev = now;
            int down = now & ~prev;
            bool dirChanged = (now & DIRS) != (prev & DIRS);
            prev = now;

            if (!front) { nextRepeat = DateTime.MaxValue; return; }
            foreach (var (bit, cmd) in Map)
                if ((down & bit) != 0) { Pressed?.Invoke(cmd); return; }

            if (dirChanged)
            {
                nextRepeat = (now & DIRS) == 0 ? DateTime.MaxValue : t.AddMilliseconds(380);
                if ((down & DIRS) != 0) Dir(down);
            }
            else if (t >= nextRepeat) { nextRepeat = t.AddMilliseconds(95); Dir(now); }
        }

        void Dir(int b)
        {
            if ((b & UP) != 0) Pressed?.Invoke(Cmd.Up);
            else if ((b & DOWN) != 0) Pressed?.Invoke(Cmd.Down);
            else if ((b & LEFT) != 0) Pressed?.Invoke(Cmd.Left);
            else if ((b & RIGHT) != 0) Pressed?.Invoke(Cmd.Right);
        }

        // =================================================================== devices

        int Read()
        {
            // asking an empty slot is slow: only every few seconds
            bool probe = DateTime.Now >= nextProbe;
            if (probe) nextProbe = DateTime.Now.AddSeconds(3);
            int all = 0, fromSony = 0;
            bool xbox = false, ps = false;
            try
            {
                for (int i = 0; i < 4; i++)
                {
                    if (!slots[i] && !probe) continue;
                    slots[i] = XInputGetState(i, out var s) == 0;
                    if (!slots[i]) continue;
                    xbox = true;
                    all |= s.Buttons | Stick(s.LX / 32768.0, s.LY / 32768.0);
                }
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }

            if (probe) { FindSony(); FindDevices(); }
            foreach (uint id in sony)
            {
                var j = new JOYINFOEX { size = Marshal.SizeOf(typeof(JOYINFOEX)), flags = 0xFF /*JOY_RETURNALL*/ };
                if (joyGetPosEx(id, ref j) != 0) continue;
                ps = true;
                fromSony |= FromSony(j.buttons, j.pov, j.x, j.y);
            }
            bool sonyNow = WhichBrand(PlayStation, slots.Count(x => x), virtualXbox, sonyPresent && (xbox || ps), all, fromSony);
            all |= fromSony;
            if ((xbox || ps) != Connected || sonyNow != PlayStation)
            {
                Connected = xbox || ps;
                PlayStation = sonyNow;
                Changed?.Invoke();
            }
            return all;
        }

        /// <summary>
        /// The brand to show. DS4Windows and the like put a virtual Xbox controller in front of the PlayStation one, and
        /// may leave the real one without readable buttons: if every Xbox controller is virtual, what the user holds is
        /// the PlayStation. With a real one of each, the one whose buttons are pressed.
        /// </summary>
        public static bool WhichBrand(bool was, int xbox, int virtuals, bool ps, int fromXbox, int fromSony) =>
            !ps ? false : xbox <= virtuals ? true : fromSony != 0 ? true : fromXbox != 0 ? false : was;

        bool sonyPresent;
        int virtualXbox;

        /// <summary>Looks in the list of devices: there the real controller appears even if a program hides it from the rest.</summary>
        void FindDevices()
        {
            var hid = DeviceIds("HID").Concat(DeviceIds("BTHENUM")).Select(d => d.ToUpperInvariant()).ToList();
            bool Pad(string d, params string[] pids) => (d.Contains("VID_054C") || d.Contains("VID&0002054C")) && pids.Any(p => d.Contains("PID_" + p) || d.Contains("PID&" + p));
            DualSense = hid.Any(d => Pad(d, "0CE6", "0DF2"));
            sonyPresent = DualSense || hid.Any(d => Pad(d, "05C4", "09CC", "0BA0"));
            // a real one hangs from a USB hub; the virtual ones, from a bus that is only software
            virtualXbox = DeviceIds("USB").Count(d => d.StartsWith("USB\\VID_045E&PID_028E\\", StringComparison.OrdinalIgnoreCase) && ParentOf(d).StartsWith("ROOT\\", StringComparison.OrdinalIgnoreCase));
        }

        static string[] DeviceIds(string bus)
        {
            const uint flags = 0x101;   // of this bus, and connected now
            if (CM_Get_Device_ID_List_Size(out uint n, bus, flags) != 0 || n == 0) return new string[0];
            var buf = new char[n];
            return CM_Get_Device_ID_List(bus, buf, n, flags) != 0 ? new string[0] : new string(buf).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
        }

        static string ParentOf(string id)
        {
            var sb = new StringBuilder(201);
            return CM_Locate_DevNode(out uint dev, id, 0) == 0 && CM_Get_Parent(out uint parent, dev, 0) == 0 && CM_Get_Device_ID(parent, sb, sb.Capacity, 0) == 0 ? sb.ToString() : "";
        }

        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_List_SizeW", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_List_Size(out uint len, string filter, uint flags);
        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_ListW", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_List(string filter, [Out] char[] buf, uint len, uint flags);
        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNode(out uint dev, string id, uint flags);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint parent, uint dev, uint flags);
        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_IDW", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID(uint dev, StringBuilder buf, int len, uint flags);

        void FindSony()
        {
            sony.Clear();
            for (uint i = 0; i < 16; i++)
                if (joyGetDevCaps((UIntPtr)i, out var c, Marshal.SizeOf(typeof(JOYCAPS))) == 0 && c.wMid == 0x054C) sony.Add(i);
        }

        static int Stick(double x, double y)
        {
            const double dead = 0.55;
            if (Math.Abs(x) < dead && Math.Abs(y) < dead) return 0;
            return Math.Abs(x) > Math.Abs(y) ? (x < 0 ? LEFT : RIGHT) : (y < 0 ? DOWN : UP);   // one direction at a time
        }

        /// <summary>DualShock 4 and DualSense: buttons in the order the controller reports them.</summary>
        public static int FromSony(uint buttons, uint pov, uint x, uint y)
        {
            int r = 0;
            var order = new[] { X, A, B, Y, LB, RB, 0, 0, SELECT, START };
            for (int i = 0; i < order.Length; i++) if ((buttons & (1u << i)) != 0) r |= order[i];
            if (pov < 36000)
            {
                if (pov >= 31500 || pov <= 4500) r |= UP;
                if (pov >= 4500 && pov <= 13500) r |= RIGHT;
                if (pov >= 13500 && pov <= 22500) r |= DOWN;
                if (pov >= 22500 && pov <= 31500) r |= LEFT;
            }
            return r | Stick(x / 32767.5 - 1, 1 - y / 32767.5);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct XINPUT_STATE { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }

        [DllImport("xinput1_4.dll")] static extern int XInputGetState(int user, out XINPUT_STATE s);

        [StructLayout(LayoutKind.Sequential)]
        struct JOYINFOEX { public int size, flags; public uint x, y, z, r, u, v, buttons, buttonNumber, pov, res1, res2; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct JOYCAPS
        {
            public ushort wMid, wPid;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 19)] public uint[] numbers;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string regKey;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string vxd;
        }

        [DllImport("winmm.dll")] static extern int joyGetPosEx(uint id, ref JOYINFOEX info);
        [DllImport("winmm.dll", EntryPoint = "joyGetDevCapsW", CharSet = CharSet.Unicode)] static extern int joyGetDevCaps(UIntPtr id, out JOYCAPS caps, int size);
    }
}
