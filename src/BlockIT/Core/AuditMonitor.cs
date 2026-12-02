using System;
using System.Diagnostics.Eventing.Reader;
using System.Linq;
using System.Xml.Linq;

namespace BlockIT.Core
{
    public class ConnEvent
    {
        public DateTime Time { get; set; }
        public bool Blocked { get; set; }
        public bool Outbound { get; set; }
        public int Pid { get; set; }
        public string App { get; set; }
        public string Destination { get; set; }
        public int Port { get; set; }
        public string Protocol { get; set; }

        public string DestinationText => Destination + (Port > 0 ? ":" + Port : "");
    }

    /// <summary>
    /// Vigila el registro de Seguridad de Windows: eventos 5156 (conexión permitida)
    /// y 5157 (conexión bloqueada) de la Plataforma de filtrado de Windows.
    /// Para que Windows genere esos eventos hay que activar la auditoría "Conexión de Plataforma de filtrado".
    /// </summary>
    public sealed class AuditMonitor : IDisposable
    {
        // Subcategoría "Filtering Platform Connection" por GUID (funciona con Windows en cualquier idioma)
        private const string FilteringConnectionGuid = "{0CCE9226-69AE-11D9-BED3-505054503030}";

        private EventLogWatcher _watcher;

        public event Action<ConnEvent> ConnectionEvent;

        public bool Running => _watcher != null;

        public static bool SetAuditing(bool success, bool failure, out string output)
        {
            int code = Shell.Run(Shell.SystemTool("auditpol.exe"),
                "/set /subcategory:\"" + FilteringConnectionGuid + "\" /success:" + (success ? "enable" : "disable") +
                " /failure:" + (failure ? "enable" : "disable"), out output);
            if (code != 0)
            {
                Log.Write("ERROR", "auditpol: " + output);
                // Solo las últimas líneas (el mensaje de error), no toda la ayuda de auditpol
                var lines = (output ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                output = string.Join(" ", lines.Skip(Math.Max(0, lines.Length - 2)).Select(l => l.Trim()));
            }
            return code == 0;
        }

        public bool Start(bool success, bool failure, out string error)
        {
            Stop();
            error = null;
            string output;
            if (!SetAuditing(success, failure, out output))
            {
                error = "No se pudo activar la auditoría de conexiones: " + output;
                return false;
            }

            string ids = success && failure ? "EventID=5156 or EventID=5157" : success ? "EventID=5156" : "EventID=5157";
            try
            {
                var query = new EventLogQuery("Security", PathType.LogName, "*[System[(" + ids + ")]]");
                _watcher = new EventLogWatcher(query);
                _watcher.EventRecordWritten += OnRecord;
                _watcher.Enabled = true;
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Iniciar monitor", ex);
                error = ex.Message;
                Stop();
                return false;
            }
        }

        public void Stop()
        {
            if (_watcher == null) return;
            try
            {
                _watcher.Enabled = false;
                _watcher.EventRecordWritten -= OnRecord;
                _watcher.Dispose();
            }
            catch { }
            _watcher = null;
        }

        private static readonly XNamespace Ns = "http://schemas.microsoft.com/win/2004/08/events/event";

        private void OnRecord(object sender, EventRecordWrittenEventArgs e)
        {
            if (e.EventRecord == null) return;
            try
            {
                using (var rec = e.EventRecord)
                {
                    var xml = XDocument.Parse(rec.ToXml());
                    var data = xml.Descendants(Ns + "Data")
                        .Where(d => d.Attribute("Name") != null)
                        .GroupBy(d => (string)d.Attribute("Name"))
                        .ToDictionary(g => g.Key, g => g.First().Value);

                    string Get(string k) => data.TryGetValue(k, out var v) ? v : "";

                    // %%14593 = saliente, %%14592 = entrante
                    bool outbound = Get("Direction").Contains("14593");
                    string dest = Get("DestAddress");
                    if (dest == "127.0.0.1" || dest == "::1" || dest.StartsWith("127.")) return;

                    int pid, port, proto;
                    int.TryParse(Get("ProcessID"), out pid);
                    int.TryParse(Get("DestPort"), out port);
                    int.TryParse(Get("Protocol"), out proto);

                    string app = Get("Application");
                    if (string.IsNullOrEmpty(app)) return;
                    app = NativePaths.DeviceToDos(app);

                    var ev = new ConnEvent
                    {
                        Time = rec.TimeCreated ?? DateTime.Now,
                        Blocked = rec.Id == 5157,
                        Outbound = outbound,
                        Pid = pid,
                        App = app,
                        Destination = dest,
                        Port = port,
                        Protocol = proto == 6 ? "TCP" : proto == 17 ? "UDP" : proto == 1 ? "ICMP" : proto == 58 ? "ICMPv6" : proto.ToString()
                    };
                    ConnectionEvent?.Invoke(ev);
                }
            }
            catch (Exception ex)
            {
                Log.Error("Evento de conexión", ex);
            }
        }

        public void Dispose() => Stop();
    }
}
