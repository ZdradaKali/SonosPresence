using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Microsoft.Win32;

[assembly: AssemblyTitle("Sonos Presence")]
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: AssemblyFileVersion("1.3.0.0")]

namespace SonosPresence
{
    public static class Program
    {
        public const string Version = "1.3";
        [STAThread]
        public static void Main(string[] args)
        {
            bool created;
            using (var mutex = new Mutex(true, "Local\\SonosPresence", out created))
            {
                if (!created) { MessageBox.Show("Sonos Presence est déjà ouvert. Double-clique sur son icône près de l’horloge."); return; }
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                Settings settings = new Settings();
                try { if (File.Exists(Bridge.ConfigPath)) settings = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(Bridge.ConfigPath)) ?? settings; } catch { }
                if (settings.ExcludedRooms == null) settings.ExcludedRooms = new List<string>();
                using (var bridge = new Bridge(settings))
                using (var form = new MainForm(bridge))
                {
                    bool tray = Array.IndexOf(args, "--tray") >= 0;
                    if (tray) form.Shown += delegate { form.Hide(); };
                    Application.Run(form);
                }
            }
        }
    }
}

