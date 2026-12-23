using Microsoft.Win32;

namespace MacWin.Juegos
{
    /// <summary>Opening the app when Windows starts.</summary>
    static class Startup
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "Juegos";

        public static bool On
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(Key)) return k?.GetValue(Name) != null; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                    if (value) k.SetValue(Name, "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\""); else k.DeleteValue(Name, false);
            }
        }
    }
}
