using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace MacWin.Juegos
{
    /// <summary>
    /// When a game closes, this app comes to the front. It follows the window of the last game that was in front, not
    /// only its process: some (Roblox) keep running hidden after being closed.
    /// </summary>
    public partial class JuegosWindow
    {
        readonly DispatcherTimer returnTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        Game seenGame;
        IntPtr seenWindow;
        DateTime closedAt = DateTime.MaxValue;
        bool checking;

        void StartReturn()
        {
            returnTimer.Tick += (s, e) => FollowGame();
            returnTimer.Start();
        }

        async void FollowGame()
        {
            var front = Native.GetForegroundWindow();
            var g = front == Hwnd ? null : Runner.GameOf(front, games, settings);
            MonitorLink.MarkGame(Hwnd, g == null ? IntPtr.Zero : front);
            if (checking) return;
            if (g != null) { seenGame = g; seenWindow = front; closedAt = DateTime.MaxValue; return; }
            if (seenGame == null || (Native.IsWindow(seenWindow) && Native.IsWindowVisible(seenWindow))) { closedAt = DateTime.MaxValue; return; }

            if (closedAt == DateTime.MaxValue) closedAt = DateTime.Now;
            double gone = (DateTime.Now - closedAt).TotalSeconds;
            if (gone < 3) return;
            // it may have changed window (a launcher that opens the game): wait longer while it is still running
            var last = seenGame;
            var other = Runner.WindowOf(last, games, settings);
            if (other != IntPtr.Zero) { seenWindow = other; closedAt = DateTime.MaxValue; return; }
            if (gone < 20)
            {
                checking = true;
                bool alive;
                try { alive = await Task.Run(() => last.Source == "ps4" ? Runner.ProcessRunning(settings.Ps4Emulator) : Runner.Running(new[] { last }).Count > 0); }
                finally { checking = false; }
                if (alive || seenGame != last) return;
            }
            seenGame = null;
            seenWindow = IntPtr.Zero;
            closedAt = DateTime.MaxValue;
            ComeToFront();
        }

        void ComeToFront()
        {
            Native.Activate(Hwnd);
            if (Native.GetForegroundWindow() != Hwnd) SwitchToThisWindow(Hwnd, true);
        }

        [DllImport("user32.dll")] static extern void SwitchToThisWindow(IntPtr h, bool altTab);
    }
}
