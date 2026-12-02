using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

namespace BlockIT.Core
{
    public class UpdateInfo
    {
        public Version Version { get; set; }
        public string DownloadUrl { get; set; }
        public string Notes { get; set; }
    }

    /// <summary>
    /// Actualización automática desde las "Releases" de GitHub (o cualquier URL que devuelva el mismo JSON).
    /// Formato esperado: { "tag_name": "v1.2.3", "body": "...", "assets": [ { "name": "BlockIT.exe", "browser_download_url": "..." } ] }
    /// </summary>
    public static class Updater
    {
        public const string AssetName = "BlockIT.exe";

        public static Version CurrentVersion => Normalize(Assembly.GetExecutingAssembly().GetName().Version);

        public static string CurrentVersionText => CurrentVersion.ToString(3);

        private static Version Normalize(Version v) =>
            v == null ? new Version(0, 0, 0) : new Version(v.Major, v.Minor, Math.Max(0, v.Build));

        private static WebClient NewClient()
        {
            var wc = new WebClient { Encoding = Encoding.UTF8 };
            wc.Headers.Add("User-Agent", "BlockIT-FirewApp/" + CurrentVersionText);
            wc.Headers.Add("Accept", "application/vnd.github+json");
            return wc;
        }

        /// <summary>Devuelve la información de la versión nueva, o null si no hay ninguna más reciente.</summary>
        public static UpdateInfo Check(string url, out string error)
        {
            error = null;
            try
            {
                string json;
                using (var wc = NewClient()) json = wc.DownloadString(url);

                var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                if (data == null || !data.ContainsKey("tag_name")) { error = "Respuesta no válida"; return null; }

                string tag = (data["tag_name"] as string ?? "").Trim().TrimStart('v', 'V');
                Version remote;
                if (!Version.TryParse(tag, out remote)) { error = "Versión no válida: " + tag; return null; }
                remote = Normalize(remote);

                string download = null;
                if (data.ContainsKey("assets") && data["assets"] is IEnumerable assets)
                {
                    foreach (var a in assets)
                    {
                        if (a is Dictionary<string, object> asset &&
                            string.Equals(asset.ContainsKey("name") ? asset["name"] as string : null, AssetName, StringComparison.OrdinalIgnoreCase))
                        {
                            download = asset.ContainsKey("browser_download_url") ? asset["browser_download_url"] as string : null;
                            break;
                        }
                    }
                }

                if (remote <= CurrentVersion) return null;
                if (string.IsNullOrEmpty(download)) { error = "La versión " + remote + " no incluye " + AssetName; return null; }

                return new UpdateInfo
                {
                    Version = remote,
                    DownloadUrl = download,
                    Notes = data.ContainsKey("body") ? data["body"] as string : ""
                };
            }
            catch (WebException wex) when ((wex.Response as HttpWebResponse)?.StatusCode == HttpStatusCode.NotFound)
            {
                error = "No hay versiones publicadas (o el repositorio es privado).";
                return null;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        /// <summary>
        /// Descarga la nueva versión y lanza un pequeño script que espera a que BlockIT se cierre,
        /// sustituye el .exe y lo vuelve a abrir. Después de llamar a esto hay que cerrar la aplicación.
        /// </summary>
        public static bool DownloadAndPrepare(UpdateInfo info, out string error)
        {
            error = null;
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                string dir = Path.GetDirectoryName(exe);
                string tmpExe = Path.Combine(Path.GetTempPath(), "BlockIT_update_" + info.Version + ".exe");

                using (var wc = NewClient()) wc.DownloadFile(info.DownloadUrl, tmpExe);

                // Comprobación básica: tamaño razonable y cabecera "MZ" de ejecutable de Windows
                var fi = new FileInfo(tmpExe);
                if (!fi.Exists || fi.Length < 20 * 1024) { error = "Descarga incompleta"; return false; }
                using (var fs = File.OpenRead(tmpExe))
                {
                    if (fs.ReadByte() != 'M' || fs.ReadByte() != 'Z') { error = "El archivo descargado no es un ejecutable"; return false; }
                }

                int pid = Process.GetCurrentProcess().Id;
                string cmd = Path.Combine(Path.GetTempPath(), "BlockIT_update.cmd");
                string backup = exe + ".old";
                var sb = new StringBuilder();
                sb.AppendLine("@echo off");
                sb.AppendLine("chcp 65001 >nul");
                sb.AppendLine("set n=0");
                sb.AppendLine(":wait");
                sb.AppendLine("tasklist /FI \"PID eq " + pid + "\" 2>nul | find \"" + pid + "\" >nul");
                sb.AppendLine("if errorlevel 1 goto go");
                sb.AppendLine("set /a n+=1");
                sb.AppendLine("if %n% GEQ 60 goto fail");
                sb.AppendLine("timeout /t 1 /nobreak >nul");
                sb.AppendLine("goto wait");
                sb.AppendLine(":go");
                sb.AppendLine("copy /y \"" + exe + "\" \"" + backup + "\" >nul");
                sb.AppendLine("copy /y \"" + tmpExe + "\" \"" + exe + "\" >nul");
                sb.AppendLine("if errorlevel 1 goto fail");
                sb.AppendLine("del /f /q \"" + tmpExe + "\" >nul 2>&1");
                sb.AppendLine("del /f /q \"" + backup + "\" >nul 2>&1");
                sb.AppendLine("start \"\" \"" + exe + "\" --updated --minimized");
                sb.AppendLine("goto end");
                sb.AppendLine(":fail");
                sb.AppendLine("start \"\" \"" + exe + "\"");
                sb.AppendLine(":end");
                sb.AppendLine("del \"%~f0\"");
                File.WriteAllText(cmd, sb.ToString(), new UTF8Encoding(false));

                var psi = new ProcessStartInfo(Shell.SystemTool("cmd.exe"), "/c \"" + cmd + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    WorkingDirectory = dir
                };
                Process.Start(psi);
                Log.Info("Actualización a v" + info.Version + " preparada");
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Actualizar", ex);
                error = ex.Message;
                return false;
            }
        }
    }
}
