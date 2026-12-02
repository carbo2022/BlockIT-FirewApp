using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace BlockIT.Core
{
    /// <summary>
    /// Conversión de rutas de dispositivo (\device\harddiskvolume3\...) a rutas normales (C:\...)
    /// y obtención de la ruta del ejecutable de un proceso por su PID.
    /// </summary>
    public static class NativePaths
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint QueryDosDevice(string lpDeviceName, StringBuilder lpTargetPath, int ucchMax);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr h);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageName(IntPtr hProcess, int flags, StringBuilder exeName, ref int size);

        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        private static Dictionary<string, string> _deviceMap;
        private static DateTime _deviceMapTime;
        private static readonly object Sync = new object();

        private static Dictionary<string, string> DeviceMap()
        {
            lock (Sync)
            {
                if (_deviceMap != null && (DateTime.Now - _deviceMapTime).TotalMinutes < 5) return _deviceMap;
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var drive in DriveInfo.GetDrives())
                {
                    try
                    {
                        string letter = drive.Name.Substring(0, 2); // "C:"
                        var sb = new StringBuilder(512);
                        if (QueryDosDevice(letter, sb, sb.Capacity) > 0)
                        {
                            string dev = sb.ToString();
                            if (!map.ContainsKey(dev)) map[dev] = letter;
                        }
                    }
                    catch { }
                }
                _deviceMap = map;
                _deviceMapTime = DateTime.Now;
                return map;
            }
        }

        public static string DeviceToDos(string devicePath)
        {
            if (string.IsNullOrEmpty(devicePath)) return devicePath;
            if (!devicePath.StartsWith(@"\device\", StringComparison.OrdinalIgnoreCase)) return devicePath;
            foreach (var kv in DeviceMap())
            {
                string dev = kv.Key.TrimEnd('\\');
                if (devicePath.StartsWith(dev + @"\", StringComparison.OrdinalIgnoreCase))
                    return FixCase(kv.Value + devicePath.Substring(dev.Length));
            }
            return devicePath;
        }

        private static readonly ConcurrentDictionary<string, string> CaseCache =
            new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>El registro de Windows da las rutas en minúsculas; intentamos recuperar las mayúsculas reales.</summary>
        public static string FixCase(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            return CaseCache.GetOrAdd(path, p =>
            {
                try
                {
                    if (!File.Exists(p)) return p;
                    var parts = p.Split('\\');
                    string current = parts[0].ToUpperInvariant() + "\\";
                    for (int i = 1; i < parts.Length; i++)
                    {
                        if (parts[i].Length == 0) continue;
                        var found = Directory.GetFileSystemEntries(current, parts[i]);
                        current = found.Length > 0 ? found[0] : Path.Combine(current, parts[i]);
                    }
                    return current;
                }
                catch { return p; }
            });
        }

        public static string ProcessPath(int pid)
        {
            if (pid == 0) return "Inactivo del sistema";
            if (pid == 4) return "System";
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
            }
            finally
            {
                CloseHandle(h);
            }
        }
    }
}
