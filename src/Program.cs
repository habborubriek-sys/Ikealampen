using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("IKEA Lampen")]
[assembly: System.Reflection.AssemblyProduct("IKEA Lampen")]
[assembly: System.Reflection.AssemblyDescription("Bedien je IKEA DIRIGERA-lampen vanaf je pc")]
[assembly: System.Reflection.AssemblyVersion("1.3.1.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.0.0")]

namespace IkeaLampen
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        static Mutex instanceMutex;
        public static string[] Args = new string[0];

        // Voor een update: de "maar één keer draaien"-blokkade opheffen zodat de nieuwe versie kan starten.
        public static void ReleaseSingleInstance()
        {
            try { if (instanceMutex != null) { instanceMutex.ReleaseMutex(); instanceMutex.Dispose(); instanceMutex = null; } } catch { }
        }

        [STAThread]
        static void Main(string[] args)
        {
            // Maar één keer tegelijk draaien; een tweede start haalt het bestaande venster naar voren.
            Args = args;
            bool created = false;
            // Na een update kan de oude versie nog heel even draaien: dan kort wachten op de blokkade.
            instanceMutex = new Mutex(false, "IkeaLampen-SingleInstance");
            try { created = instanceMutex.WaitOne(args.Contains("--updated") ? 10000 : 0); }
            catch (AbandonedMutexException) { created = true; }
            using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, "IkeaLampen-Show"))
            {
                if (!created) { signal.Set(); return; }
                Updater.CleanupOld();

                try { SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var g = Graphics.FromHwnd(IntPtr.Zero)) Theme.ScaleFactor = Math.Max(1f, g.DpiX / 96f);

                bool demo = args.Contains("--demo");
                bool startHidden = args.Contains("--tray");
                var form = new MainForm(demo);

                var listener = new Thread(() =>
                {
                    while (true) { signal.WaitOne(); try { form.BringToFrontFromOtherInstance(); } catch { return; } }
                }) { IsBackground = true };
                listener.Start();

                if (startHidden)
                {
                    // Start in het systeemvak: handle aanmaken zonder het venster te tonen
                    var h = form.Handle;
                    Application.Run();
                }
                else Application.Run(form);
            }
        }
    }
}
