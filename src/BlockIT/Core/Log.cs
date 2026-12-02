using System;
using System.IO;

namespace BlockIT.Core
{
    /// <summary>Registro sencillo en BlockIT.log junto a la configuración (rota a 1 MB).</summary>
    public static class Log
    {
        private static readonly object Sync = new object();

        private static string FilePath => Path.Combine(ConfigStore.DataFolder, "BlockIT.log");

        public static void Info(string msg) => Write("INFO", msg);

        public static void Error(string where, Exception ex) =>
            Write("ERROR", where + ": " + (ex == null ? "(desconocido)" : ex.ToString()));

        public static void Write(string level, string msg)
        {
            try
            {
                lock (Sync)
                {
                    var fi = new FileInfo(FilePath);
                    if (fi.Exists && fi.Length > 1024 * 1024)
                    {
                        string old = FilePath + ".1";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(FilePath, old);
                    }
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + level + "] " + msg + Environment.NewLine);
                }
            }
            catch { }
        }
    }
}
