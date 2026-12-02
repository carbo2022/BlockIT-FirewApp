using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;

namespace BlockIT.Core
{
    /// <summary>Busca ejecutables en archivos y carpetas (con subcarpetas).</summary>
    public static class ExeScanner
    {
        public static List<string> Scan(IEnumerable<string> items, bool recursive, string exclusions, out int skippedFolders)
        {
            skippedFolders = 0;
            var excl = (exclusions ?? "")
                .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim())
                .Where(x => x.Length > 0)
                .ToList();

            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in items)
            {
                if (File.Exists(item))
                {
                    if (IsExe(item) && seen.Add(item)) result.Add(item);
                    continue;
                }
                if (!Directory.Exists(item)) continue;

                var stack = new Stack<string>();
                stack.Push(item);
                while (stack.Count > 0)
                {
                    string dir = stack.Pop();
                    try
                    {
                        foreach (var f in Directory.GetFiles(dir, "*.exe"))
                            if (!IsExcluded(f, excl) && seen.Add(f)) result.Add(f);

                        if (recursive)
                            foreach (var d in Directory.GetDirectories(dir))
                            {
                                // No seguimos enlaces/uniones para evitar bucles
                                try
                                {
                                    if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue;
                                }
                                catch { continue; }
                                if (!IsExcluded(d, excl)) stack.Push(d);
                            }
                    }
                    catch
                    {
                        skippedFolders++;
                    }
                }
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        private static bool IsExe(string f) => string.Equals(Path.GetExtension(f), ".exe", StringComparison.OrdinalIgnoreCase);

        private static bool IsExcluded(string path, List<string> excl) =>
            excl.Any(x => path.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    /// <summary>Información de la firma digital de un ejecutable (quién lo firma).</summary>
    public static class SignatureInfo
    {
        private static readonly ConcurrentDictionary<string, string> Cache =
            new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static bool TryGetCached(string path, out string signer) => Cache.TryGetValue(path ?? "", out signer);

        public static string GetSigner(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            return Cache.GetOrAdd(path, p =>
            {
                if (p == "System") return "Microsoft Windows";
                if (!File.Exists(p)) return "(no existe)";
                try
                {
                    var cert = X509Certificate.CreateFromSignedFile(p);
                    string subject = cert.Subject ?? "";
                    foreach (var part in subject.Split(','))
                    {
                        var t = part.Trim();
                        if (t.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
                            return t.Substring(3).Trim('"');
                    }
                    return subject;
                }
                catch
                {
                    return "Sin firma";
                }
            });
        }
    }

    public static class Icons
    {
        private static readonly Dictionary<string, Icon> Loaded = new Dictionary<string, Icon>();

        public static Icon Get(string name)
        {
            lock (Loaded)
            {
                if (Loaded.TryGetValue(name, out var ic)) return ic;
                try
                {
                    using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("BlockIT." + name + ".ico"))
                    {
                        ic = s != null ? new Icon(s) : SystemIcons.Shield;
                    }
                }
                catch
                {
                    ic = SystemIcons.Shield;
                }
                Loaded[name] = ic;
                return ic;
            }
        }

        public static Icon Normal => Get("blockit");
        public static Icon Panic => Get("blockit_panic");
        public static Icon Warn => Get("blockit_warn");
    }

    /// <summary>Arranque con Windows mediante una tarea programada con privilegios máximos (sin aviso UAC).</summary>
    public static class StartupManager
    {
        private const string TaskName = "BlockIT FirewApp";

        public static bool IsEnabled()
        {
            string output;
            return Shell.Run(Shell.SystemTool("schtasks.exe"), "/Query /TN \"" + TaskName + "\"", out output) == 0;
        }

        public static bool Enable(string exePath, out string output)
        {
            string tr = "\\\"" + exePath + "\\\" --minimized";
            int code = Shell.Run(Shell.SystemTool("schtasks.exe"),
                "/Create /F /TN \"" + TaskName + "\" /TR \"" + tr + "\" /SC ONLOGON /RL HIGHEST /DELAY 0000:15", out output);
            return code == 0;
        }

        public static bool Disable(out string output)
        {
            int code = Shell.Run(Shell.SystemTool("schtasks.exe"), "/Delete /F /TN \"" + TaskName + "\"", out output);
            return code == 0;
        }
    }
}
