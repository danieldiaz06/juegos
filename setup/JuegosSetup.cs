using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace MacWin.Setup
{
    /// <summary>JuegosSetup.exe: installs the games library.</summary>
    public class JuegosInstaller : AppInstaller
    {
        [STAThread]
        public static int Main(string[] args) => SetupApp.Run(new JuegosInstaller(), args);

        public override string Name => "Juegos";
        public override string Tagline => "Todos tus juegos en un sitio: Epic, Steam, GOG, sueltos y PS4.";
        public override string Version => "1.2";
        public override string RegistryId => "MacJuegos";
        public override string Description => "Biblioteca de juegos";
        public override string UninstallQuestion => "Se quitará la app Juegos. Tus juegos no se tocan, y el tiempo jugado y los favoritos se conservan.";

        protected override void StopApp()
        {
            foreach (var p in Process.GetProcessesByName("Juegos"))
                // asked first, so it saves
                try { p.CloseMainWindow(); if (!p.WaitForExit(3000)) { p.Kill(); p.WaitForExit(3000); } } catch { }
        }

        protected override void BeforeUninstall() => SetRun("Juegos", null);

        /// <summary>/sinabrir: update without opening the app (over a game, for instance).</summary>
        protected override void AfterInstall(IDictionary<string, bool> options)
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "/sinabrir") < 0) Launch();
        }
    }
}
