using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace BlockIT.Core
{
    /// <summary>Ejecuta comandos del sistema (auditpol, schtasks, PowerShell) en oculto.</summary>
    public static class Shell
    {
        public static string SystemTool(string exe) =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), exe);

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
                    WindowStyle = ProcessWindowStyle.Hidden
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

        public static int PowerShell(string command, out string output, int timeoutMs = 60000)
        {
            // Pasamos el comando codificado en Base64 para evitar problemas de comillas.
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
            string ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
            if (!File.Exists(ps)) ps = "powershell.exe";
            return Run(ps, "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded, out output, timeoutMs);
        }
    }
}
