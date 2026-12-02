using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace BlockIT.Core
{
    /// <summary>Ejecuta herramientas del sistema (auditpol, schtasks) en oculto.</summary>
    public static class Shell
    {
        public static string SystemTool(string exe) =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), exe);

        private static Encoding OemEncoding()
        {
            try { return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
            catch { return Encoding.Default; }
        }

        public static int Run(string exe, string arguments, out string output, int timeoutMs = 30000)
        {
            output = "";
            try
            {
                var psi = new ProcessStartInfo(exe, arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    // Las herramientas de consola escriben en la página de códigos OEM (850 en español)
                    StandardOutputEncoding = OemEncoding(),
                    StandardErrorEncoding = OemEncoding()
                };
                using (var p = Process.Start(psi))
                {
                    var sb = new StringBuilder();
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        output = "Tiempo de espera agotado";
                        return -1;
                    }
                    p.WaitForExit();
                    lock (sb) output = sb.ToString().Trim();
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                output = ex.Message;
                Log.Error("Shell " + exe, ex);
                return -1;
            }
        }
    }
}
