using System;
using System.IO;
using System.Threading;
using System.Windows;

[assembly: System.Reflection.AssemblyVersion("1.2.0.0")]

namespace MacWin.Juegos
{
    public class App : Application
    {
        static Mutex mutex;
        public static bool ShotMode;
        /// <summary>--demo: the picture is of made-up games.</summary>
        public static bool Demo;
        /// <summary>--consola: the picture is of console mode, after these steps (see ShotSteps).</summary>
        public static string ShotConsole;

        [STAThread]
        public static int Main(string[] args)
        {
            // --shot file.png [game] or --shot file.png --consola "Next,Right,Perf": renders the window to a picture and exits (for checking the design)
            int shot = Array.IndexOf(args, "--shot");
            ShotMode = shot >= 0 && args.Length > shot + 1;
            Demo = ShotMode && Array.IndexOf(args, "--demo") >= 0;
            if (ShotMode && args.Length > shot + 2 && args[shot + 2] == "--consola") ShotConsole = args.Length > shot + 3 ? args[shot + 3] : "";
            if (!ShotMode)
            {
                mutex = new Mutex(true, "MacJuegos.Instance." + Environment.UserName, out bool first);
                if (!first)
                {
                    // already open: bring it to the front
                    var h = Native.FindWindow(null, "Juegos");
                    if (h != IntPtr.Zero) Native.Activate(h);
                    return 0;
                }
            }

            var app = new App { ShutdownMode = ShutdownMode.OnMainWindowClose };
            Theme.Install(app);
            app.Startup += (s, e) =>
            {
                var w = new JuegosWindow { ShowActivated = !ShotMode };   // a picture must not take the keyboard from whoever is working
                app.MainWindow = w;
                w.Show();
                if (ShotMode) w.Shot(args[shot + 1], ShotConsole == null && !Demo && args.Length > shot + 2 ? args[shot + 2] : null);
            };
            app.DispatcherUnhandledException += (s, e) =>
            {
                Scanner.Log(e.Exception);
                e.Handled = true;
                if (ShotMode) app.Shutdown(1);
            };
            if (ShotMode) return app.Run();
            Actualizador.Start("danieldiaz06/juegos", "Juegos", whenIdle: false);
            int code = app.Run();
            Actualizador.OnExit();
            return code;
        }
    }
}
