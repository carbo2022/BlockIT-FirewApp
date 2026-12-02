using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace BlockIT.Core
{
    public enum FwDirection { Entrada = 1, Salida = 2 }

    public enum FwAction { Bloquear = 0, Permitir = 1 }

    public enum RuleDirectionChoice { Salida = 0, Entrada = 1, Ambas = 2 }

    public class FwRuleInfo
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public FwDirection Direction { get; set; }
        public FwAction Action { get; set; }
        public bool Enabled { get; set; }
        public string Group { get; set; }
        public bool IsTemporary => Name != null && Name.StartsWith(FirewallManager.Prefix + "Temporal");
        public bool IsSystem => Group == FirewallManager.SystemGroup;
        public bool IsPanic => Name == FirewallManager.PanicRuleName;
    }

    /// <summary>
    /// Acceso al Firewall de Windows mediante su API COM (HNetCfg.FwPolicy2).
    /// Todas las reglas de BlockIT llevan el grupo "BlockIT" (o "BlockIT Sistema")
    /// y el prefijo "BlockIT - " en el nombre (el firewall no admite "|" en los nombres), así nunca tocamos reglas ajenas.
    /// </summary>
    public static class FirewallManager
    {
        public const string Group = "BlockIT";
        public const string SystemGroup = "BlockIT Sistema";
        public const string Prefix = "BlockIT - ";
        public const string PanicRuleName = "BlockIT - PANICO - Salida - Todo el trafico";

        private const int ProfilesAll = 0x7FFFFFFF;
        private const int ProtocolAny = 256;

        private static readonly object Sync = new object();

        private static dynamic Policy()
        {
            Type t = Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true);
            return Activator.CreateInstance(t);
        }

        public static string RuleName(string path, FwDirection dir, FwAction action, bool temporary = false)
        {
            string act = temporary ? "Temporal" : (action == FwAction.Bloquear ? "Bloquear" : "Permitir");
            return Prefix + act + " - " + dir + " - " + path;
        }

        public static bool IsAvailable(out string error)
        {
            error = null;
            try
            {
                dynamic p = Policy();
                int profiles = p.CurrentProfileTypes;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>Devuelve las reglas creadas por BlockIT.</summary>
        public static List<FwRuleInfo> GetRules(bool includeSystem = true)
        {
            var list = new List<FwRuleInfo>();
            lock (Sync)
            {
                dynamic p = Policy();
                foreach (dynamic r in (IEnumerable)p.Rules)
                {
                    try
                    {
                        string g = r.Grouping;
                        if (g == null) continue;
                        bool ours = g == Group || (includeSystem && g == SystemGroup);
                        if (!ours) continue;
                        string name = r.Name;
                        if (name == null || !name.StartsWith(Prefix)) continue;
                        list.Add(new FwRuleInfo
                        {
                            Name = name,
                            Path = (string)r.ApplicationName ?? "",
                            Direction = (FwDirection)(int)r.Direction,
                            Action = (FwAction)(int)r.Action,
                            Enabled = (bool)r.Enabled,
                            Group = g
                        });
                    }
                    catch (Exception ex)
                    {
                        Log.Error("Leer regla", ex);
                    }
                }
            }
            return list;
        }

        private static bool Exists(dynamic p, string name)
        {
            try
            {
                dynamic r = p.Rules.Item(name);
                return r != null;
            }
            catch { return false; }
        }

        public static void RemoveByName(string name)
        {
            lock (Sync)
            {
                dynamic p = Policy();
                // Si hubiese varias reglas con el mismo nombre, las quitamos todas.
                for (int i = 0; i < 50 && Exists(p, name); i++)
                    p.Rules.Remove(name);
            }
        }

        /// <summary>Quita cualquier regla de BlockIT para ese programa y dirección (sea de bloquear, permitir o temporal).</summary>
        public static void RemoveForApp(string path, FwDirection dir)
        {
            RemoveByName(RuleName(path, dir, FwAction.Bloquear));
            RemoveByName(RuleName(path, dir, FwAction.Permitir));
            RemoveByName(RuleName(path, dir, FwAction.Permitir, temporary: true));
        }

        public static string AddRule(string path, FwDirection dir, FwAction action, bool enabled = true,
            string group = Group, bool temporary = false)
        {
            RemoveForApp(path, dir);
            string name = RuleName(path, dir, action, temporary);
            lock (Sync)
            {
                dynamic p = Policy();
                Type t = Type.GetTypeFromProgID("HNetCfg.FWRule", true);
                dynamic rule = Activator.CreateInstance(t);
                rule.Name = name;
                rule.Description = "Creada por BlockIT FirewApp el " + DateTime.Now.ToString("dd/MM/yyyy HH:mm");
                rule.ApplicationName = path;
                rule.Protocol = ProtocolAny;
                rule.Direction = (int)dir;
                rule.Action = (int)action;
                rule.InterfaceTypes = "All";
                rule.Profiles = ProfilesAll;
                rule.Grouping = group;
                rule.Enabled = enabled;
                p.Rules.Add(rule);
            }
            return name;
        }

        public static void AddRules(string path, RuleDirectionChoice dir, FwAction action)
        {
            if (dir == RuleDirectionChoice.Salida || dir == RuleDirectionChoice.Ambas)
                AddRule(path, FwDirection.Salida, action);
            if (dir == RuleDirectionChoice.Entrada || dir == RuleDirectionChoice.Ambas)
                AddRule(path, FwDirection.Entrada, action);
        }

        public static void SetEnabled(string name, bool enabled)
        {
            lock (Sync)
            {
                dynamic p = Policy();
                dynamic r = p.Rules.Item(name);
                r.Enabled = enabled;
            }
        }

        /// <summary>Cambia una regla de Bloquear a Permitir o al revés (se recrea con el nombre correcto).</summary>
        public static void ToggleAction(FwRuleInfo rule)
        {
            var newAction = rule.Action == FwAction.Bloquear ? FwAction.Permitir : FwAction.Bloquear;
            AddRule(rule.Path, rule.Direction, newAction, rule.Enabled, rule.Group);
        }

        public static int RemoveAll(bool includeSystem)
        {
            int n = 0;
            foreach (var r in GetRules(includeSystem))
            {
                RemoveByName(r.Name);
                n++;
            }
            return n;
        }

        // ---------------- Botón de pánico ----------------

        public static bool IsPanicActive()
        {
            lock (Sync)
            {
                return Exists(Policy(), PanicRuleName);
            }
        }

        /// <summary>
        /// Pánico: una regla de bloqueo de salida sin programa bloquea TODO el tráfico saliente
        /// (en Windows las reglas de bloqueo tienen prioridad sobre las de permitir).
        /// </summary>
        public static void SetPanic(bool on)
        {
            if (!on)
            {
                RemoveByName(PanicRuleName);
                return;
            }
            lock (Sync)
            {
                dynamic p = Policy();
                if (Exists(p, PanicRuleName)) return;
                Type t = Type.GetTypeFromProgID("HNetCfg.FWRule", true);
                dynamic rule = Activator.CreateInstance(t);
                rule.Name = PanicRuleName;
                rule.Description = "Bloqueo total de salida activado desde BlockIT FirewApp";
                rule.Protocol = ProtocolAny;
                rule.Direction = (int)FwDirection.Salida;
                rule.Action = (int)FwAction.Bloquear;
                rule.InterfaceTypes = "All";
                rule.Profiles = ProfilesAll;
                rule.Grouping = Group;
                rule.Enabled = true;
                p.Rules.Add(rule);
            }
        }

        // ---------------- Política de salida por defecto ----------------

        // Perfiles del firewall: Dominio = 1, Privado = 2, Público = 4
        private static readonly int[] ProfileIds = { 1, 2, 4 };

        // NET_FW_ACTION: 0 = Bloquear, 1 = Permitir
        private const int NetFwActionBlock = 0;
        private const int NetFwActionAllow = 1;

        /// <summary>
        /// Lee DefaultOutboundAction de los 3 perfiles ("Allow" / "Block") directamente con la API COM del firewall.
        /// (DefaultOutboundAction es una propiedad con índice, por eso se usa InvokeMember.)
        /// </summary>
        public static List<string> GetDefaultOutbound()
        {
            var result = new List<string>();
            lock (Sync)
            {
                object p = Policy();
                Type t = p.GetType();
                foreach (int profile in ProfileIds)
                {
                    try
                    {
                        object v = t.InvokeMember("DefaultOutboundAction", BindingFlags.GetProperty, null, p, new object[] { profile });
                        result.Add(Convert.ToInt32(v) == NetFwActionBlock ? "Block" : "Allow");
                    }
                    catch (Exception ex)
                    {
                        Log.Error("Leer política de salida", ex);
                        result.Add("Allow");
                    }
                }
            }
            return result;
        }

        /// <summary>Establece DefaultOutboundAction en los 3 perfiles (valores "Allow", "Block" o "NotConfigured" = Allow).</summary>
        public static bool SetDefaultOutbound(IList<string> values, out string error)
        {
            error = null;
            lock (Sync)
            {
                object p = Policy();
                Type t = p.GetType();
                for (int i = 0; i < ProfileIds.Length; i++)
                {
                    string v = values != null && i < values.Count ? values[i] : "Allow";
                    int action = string.Equals(v, "Block", StringComparison.OrdinalIgnoreCase) ? NetFwActionBlock : NetFwActionAllow;
                    try
                    {
                        t.InvokeMember("DefaultOutboundAction", BindingFlags.SetProperty, null, p, new object[] { ProfileIds[i], action });
                    }
                    catch (Exception ex)
                    {
                        var inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                        Log.Error("Cambiar política de salida (perfil " + ProfileIds[i] + ")", inner);
                        error = (error == null ? "" : error + "\n") + inner.Message;
                    }
                }
            }
            return error == null;
        }

        public static bool SetDefaultOutboundAll(string value, out string error) =>
            SetDefaultOutbound(new List<string> { value, value, value }, out error);

        /// <summary>Reglas de permitir mínimas para que Windows siga funcionando en modo Protegido.</summary>
        public static void EnsureSystemRules(string ownExe)
        {
            string sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var paths = new List<string>
            {
                "System",
                Path.Combine(sys, "svchost.exe"),
                Path.Combine(sys, "lsass.exe"),
                Path.Combine(sys, "services.exe"),
                Path.Combine(sys, "wininit.exe"),
                Path.Combine(sys, "smss.exe"),
                Path.Combine(sys, "SearchHost.exe"),
                Path.Combine(sys, "backgroundTaskHost.exe"),
                Path.Combine(sys, "SecurityHealthService.exe"),
                Path.Combine(sys, "MpDefenderCoreService.exe"),
            };
            // Microsoft Defender (la ruta incluye la versión de la plataforma)
            try
            {
                string platform = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    @"Microsoft\Windows Defender\Platform");
                if (Directory.Exists(platform))
                {
                    var latest = Directory.GetDirectories(platform).OrderByDescending(d => d).FirstOrDefault();
                    if (latest != null)
                    {
                        paths.Add(Path.Combine(latest, "MsMpEng.exe"));
                        paths.Add(Path.Combine(latest, "MpCmdRun.exe"));
                        paths.Add(Path.Combine(latest, "MpDefenderCoreService.exe"));
                    }
                }
            }
            catch { }

            if (!string.IsNullOrEmpty(ownExe)) paths.Add(ownExe);

            var existing = GetRules(true);
            foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (path != "System" && !File.Exists(path)) continue;
                bool has = existing.Any(r => r.Direction == FwDirection.Salida &&
                                             string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
                if (has) continue;
                try { AddRule(path, FwDirection.Salida, FwAction.Permitir, true, SystemGroup); }
                catch (Exception ex) { Log.Error("Regla de sistema " + path, ex); }
            }
        }
    }
}
