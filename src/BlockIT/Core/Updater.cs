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
        /// Descarga la nueva versión junto al .exe actual, renombra el .exe en uso a BlockIT.exe.old
        /// (Windows permite renombrar un ejecutable que está en marcha), coloca el nuevo en su sitio
        /// y lo arranca. La nueva instancia espera a que esta se cierre. Sin scripts ni archivos en %TEMP%.
        /// Después de llamar a esto hay que cerrar la aplicación.
        /// </summary>
        public static bool DownloadAndApply(UpdateInfo info, bool restartMinimized, out string error)
        {
            error = null;
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            string newExe = exe + ".new";
            string oldExe = exe + ".old";
            bool swapped = false;
            try
            {
                TryDelete(newExe);
                using (var wc = NewClient()) wc.DownloadFile(info.DownloadUrl, newExe);

                // Comprobación básica: tamaño razonable, cabecera "MZ" y que sea la versión anunciada
                var fi = new FileInfo(newExe);
                if (!fi.Exists || fi.Length < 20 * 1024) { error = "Descarga incompleta"; TryDelete(newExe); return false; }
                using (var fs = File.OpenRead(newExe))
                {
                    if (fs.ReadByte() != 'M' || fs.ReadByte() != 'Z') { error = "El archivo descargado no es un ejecutable"; TryDelete(newExe); return false; }
                }
                var vi = FileVersionInfo.GetVersionInfo(newExe);
                Version fileVersion;
                if (!Version.TryParse(vi.FileVersion ?? "", out fileVersion) || Normalize(fileVersion) != info.Version)
                {
                    error = "La versión del archivo descargado (" + vi.FileVersion + ") no coincide con " + info.Version;
                    TryDelete(newExe);
                    return false;
                }

                TryDelete(oldExe);
                File.Move(exe, oldExe);
                swapped = true;
                File.Move(newExe, exe);

                Process.Start(new ProcessStartInfo(exe, restartMinimized ? "--updated --minimized" : "--updated")
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(exe)
                });
                Log.Info("Actualización a v" + info.Version + " aplicada");
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Actualizar", ex);
                error = ex.Message;
                // Si algo ha fallado a medias, dejamos el .exe original en su sitio
                if (swapped)
                {
                    try
                    {
                        if (!File.Exists(exe) && File.Exists(oldExe)) File.Move(oldExe, exe);
                    }
                    catch (Exception ex2) { Log.Error("Deshacer actualización", ex2); }
                }
                TryDelete(newExe);
                return false;
            }
        }

        /// <summary>Al arrancar, borra los restos de una actualización anterior.</summary>
        public static void CleanupLeftovers()
        {
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                TryDelete(exe + ".old");
                TryDelete(exe + ".new");
            }
            catch { }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
