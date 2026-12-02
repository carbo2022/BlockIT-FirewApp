using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace BlockIT.Core
{
    public enum AppMode
    {
        Desactivado = 0,
        Aprendizaje = 1,
        SoloAvisar = 2,
        Protegido = 3
    }

    public class LearnedApp
    {
        public string Path { get; set; }
        public int Count { get; set; }
        public string LastDestination { get; set; }
        public DateTime FirstSeen { get; set; }
        public DateTime LastSeen { get; set; }
    }

    public class TempRule
    {
        public string Name { get; set; }
        public DateTime Expires { get; set; }
    }

    public class AppConfig
    {
        public AppMode Mode { get; set; } = AppMode.Desactivado;
        public bool StartWithWindows { get; set; }
        public bool StartMinimized { get; set; } = true;
        public bool MinimizeToTray { get; set; } = false;
        public bool AutoUpdate { get; set; } = true;
        public string UpdateUrl { get; set; } = "https://api.github.com/repos/carbo2022/BlockIT-FirewApp/releases/latest";
        public DateTime LastUpdateCheck { get; set; }

        public bool ResolveDns { get; set; } = true;
        public bool OnlyExternalConnections { get; set; } = true;
        public bool ScanSubfolders { get; set; } = true;
        public string ScanExclusions { get; set; } = "";
        public int DefaultDirection { get; set; } = (int)RuleDirectionChoice.Ambas;
        public int DefaultAction { get; set; } = (int)FwAction.Bloquear;
        public int PromptSeconds { get; set; } = 30;

        /// <summary>Valores originales de DefaultOutboundAction (Domain, Private, Public) antes del modo Protegido.</summary>
        public List<string> OriginalOutbound { get; set; } = new List<string>();

        /// <summary>Programas vistos en modo Aprendizaje.</summary>
        public List<LearnedApp> Learned { get; set; } = new List<LearnedApp>();

        /// <summary>Programas que el usuario ya ha revisado en "Solo avisar" (no volver a avisar).</summary>
        public List<string> KnownApps { get; set; } = new List<string>();

        public List<TempRule> TempRules { get; set; } = new List<TempRule>();

        public bool TrayHintShown { get; set; }

        /// <summary>Versión del formato de configuración (para aplicar cambios de valores por defecto una vez).</summary>
        public int ConfigVersion { get; set; } = 2;
    }

    public static class ConfigStore
    {
        private static string _dataFolder;

        /// <summary>
        /// Carpeta de datos: junto al .exe (portable). Si no se puede escribir ahí, %APPDATA%\BlockIT.
        /// </summary>
        public static string DataFolder
        {
            get
            {
                if (_dataFolder != null) return _dataFolder;
                string exeDir = AppDomain.CurrentDomain.BaseDirectory;
                try
                {
                    string test = Path.Combine(exeDir, ".blockit_write_test");
                    File.WriteAllText(test, "ok");
                    File.Delete(test);
                    _dataFolder = exeDir;
                }
                catch
                {
                    _dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BlockIT");
                    Directory.CreateDirectory(_dataFolder);
                }
                return _dataFolder;
            }
        }

        public static string FilePath => Path.Combine(DataFolder, "BlockIT.json");

        private static readonly object Sync = new object();

        public static AppConfig Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var cfg = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<AppConfig>(File.ReadAllText(FilePath));
                    if (cfg != null)
                    {
                        if (cfg.OriginalOutbound == null) cfg.OriginalOutbound = new List<string>();
                        if (cfg.Learned == null) cfg.Learned = new List<LearnedApp>();
                        if (cfg.KnownApps == null) cfg.KnownApps = new List<string>();
                        if (cfg.TempRules == null) cfg.TempRules = new List<TempRule>();
                        if (string.IsNullOrWhiteSpace(cfg.UpdateUrl)) cfg.UpdateUrl = new AppConfig().UpdateUrl;
                        if (cfg.PromptSeconds < 5) cfg.PromptSeconds = 30;
                        if (cfg.ConfigVersion < 2)
                        {
                            // 1.0.1: "seguir en la bandeja al cerrar" pasa a estar desactivado por defecto
                            cfg.MinimizeToTray = false;
                            cfg.ConfigVersion = 2;
                        }
                        // JavaScriptSerializer devuelve las fechas en UTC: las pasamos a hora local
                        cfg.LastUpdateCheck = ToLocal(cfg.LastUpdateCheck);
                        foreach (var l in cfg.Learned)
                        {
                            l.FirstSeen = ToLocal(l.FirstSeen);
                            l.LastSeen = ToLocal(l.LastSeen);
                        }
                        foreach (var t in cfg.TempRules) t.Expires = ToLocal(t.Expires);
                        return cfg;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("Cargar configuración", ex);
                try { File.Copy(FilePath, FilePath + ".corrupto", true); } catch { }
            }
            return new AppConfig();
        }

        private static DateTime ToLocal(DateTime d) =>
            d.Kind == DateTimeKind.Utc && d > DateTime.MinValue.AddDays(2) ? d.ToLocalTime() : d;

        public static void Save(AppConfig cfg)
        {
            try
            {
                lock (Sync)
                {
                    string json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(cfg);
                    string tmp = FilePath + ".tmp";
                    File.WriteAllText(tmp, json);
                    if (File.Exists(FilePath)) File.Delete(FilePath);
                    File.Move(tmp, FilePath);
                }
            }
            catch (Exception ex)
            {
                Log.Error("Guardar configuración", ex);
            }
        }
    }
}
