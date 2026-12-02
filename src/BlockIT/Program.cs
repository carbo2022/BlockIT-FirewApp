using System;
using System.Net;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using BlockIT.Core;
using BlockIT.UI;

namespace BlockIT
{
    internal static class Program
    {
        public const string AppName = "BlockIT FirewApp";
        public const string MutexName = @"Global\BlockIT_FirewApp_Mutex";
        public const string ShowEventName = @"Global\BlockIT_FirewApp_Show";

        [STAThread]
        private static void Main(string[] args)
        {
            bool minimized = false;
            foreach (var a in args)
                if (string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase)) minimized = true;

            bool updated = Array.Exists(args, a => string.Equals(a, "--updated", StringComparison.OrdinalIgnoreCase));

            using (var mutex = new Mutex(false, MutexName))
            {
                bool owned;
                try
                {
                    // Tras una actualización, la versión anterior todavía se está cerrando: esperamos hasta 30 s.
                    owned = mutex.WaitOne(updated ? 30000 : 0);
                }
                catch (AbandonedMutexException)
                {
                    owned = true;
                }

                if (!owned)
                {
                    // Ya hay una instancia abierta: le pedimos que se muestre y salimos.
                    try
                    {
                        using (var ev = EventWaitHandle.OpenExisting(ShowEventName)) ev.Set();
                    }
                    catch { }
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                if (!IsAdministrator())
                {
                    MessageBox.Show("BlockIT necesita ejecutarse como administrador para gestionar el Firewall de Windows.",
                        AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }

                Application.ThreadException += (s, e) => { Log.Error("UI", e.Exception); };
                AppDomain.CurrentDomain.UnhandledException += (s, e) => { Log.Error("Dominio", e.ExceptionObject as Exception); };

                Log.Info("Inicio " + AppName + " v" + Updater.CurrentVersionText);
                Updater.CleanupLeftovers();
                Application.Run(new MainForm(minimized));
                Log.Info("Cierre");
                try { mutex.ReleaseMutex(); } catch { }
            }
        }

        private static bool IsAdministrator()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
    }
}
