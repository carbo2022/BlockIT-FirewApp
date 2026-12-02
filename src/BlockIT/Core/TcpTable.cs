using System;
using System.Collections.Generic;
using System.Net;
using System.Runtime.InteropServices;

namespace BlockIT.Core
{
    public class TcpConnection
    {
        public int Pid { get; set; }
        public IPAddress LocalAddress { get; set; }
        public int LocalPort { get; set; }
        public IPAddress RemoteAddress { get; set; }
        public int RemotePort { get; set; }
        public int State { get; set; }

        public string StateText
        {
            get
            {
                switch (State)
                {
                    case 1: return "Cerrada";
                    case 2: return "Escuchando";
                    case 3: return "Conectando";
                    case 4: return "Conectando";
                    case 5: return "Establecida";
                    case 6:
                    case 7: return "Cerrando";
                    case 8: return "Esperando cierre";
                    case 9: return "Cerrando";
                    case 10: return "Último ACK";
                    case 11: return "Espera (TIME_WAIT)";
                    case 12: return "Eliminando";
                    default: return State.ToString();
                }
            }
        }

        public bool IsExternal
        {
            get
            {
                if (State == 2) return false;
                if (RemoteAddress == null) return false;
                if (IPAddress.IsLoopback(RemoteAddress)) return false;
                if (RemoteAddress.Equals(IPAddress.Any) || RemoteAddress.Equals(IPAddress.IPv6Any)) return false;
                return true;
            }
        }

        public string Key => Pid + "|" + LocalAddress + ":" + LocalPort + "|" + RemoteAddress + ":" + RemotePort;
    }

    /// <summary>Lista de conexiones TCP con el PID propietario (equivalente a netstat -ano).</summary>
    public static class TcpTable
    {
        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int pdwSize, bool bOrder, int ulAf,
            int tableClass, uint reserved);

        private const int AF_INET = 2;
        private const int AF_INET6 = 23;
        private const int TCP_TABLE_OWNER_PID_ALL = 5;
        private const uint ERROR_INSUFFICIENT_BUFFER = 122;

        public static List<TcpConnection> GetAll()
        {
            var list = new List<TcpConnection>();
            try { Read(AF_INET, list); } catch (Exception ex) { Log.Error("TCP IPv4", ex); }
            try { Read(AF_INET6, list); } catch (Exception ex) { Log.Error("TCP IPv6", ex); }
            return list;
        }

        private static int Port(uint raw) => (int)(((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF));

        private static void Read(int af, List<TcpConnection> list)
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, af, TCP_TABLE_OWNER_PID_ALL, 0);
            for (int attempt = 0; attempt < 5; attempt++)
            {
                size += 4096;
                IntPtr buf = Marshal.AllocHGlobal(size);
                try
                {
                    uint res = GetExtendedTcpTable(buf, ref size, false, af, TCP_TABLE_OWNER_PID_ALL, 0);
                    if (res == ERROR_INSUFFICIENT_BUFFER) continue;
                    if (res != 0) return;

                    int count = Marshal.ReadInt32(buf);
                    IntPtr row = IntPtr.Add(buf, 4);
                    if (af == AF_INET)
                    {
                        // MIB_TCPROW_OWNER_PID: state, localAddr, localPort, remoteAddr, remotePort, pid (6 x DWORD)
                        for (int i = 0; i < count; i++)
                        {
                            IntPtr r = IntPtr.Add(row, i * 24);
                            list.Add(new TcpConnection
                            {
                                State = Marshal.ReadInt32(r, 0),
                                LocalAddress = new IPAddress((uint)Marshal.ReadInt32(r, 4)),
                                LocalPort = Port((uint)Marshal.ReadInt32(r, 8)),
                                RemoteAddress = new IPAddress((uint)Marshal.ReadInt32(r, 12)),
                                RemotePort = Port((uint)Marshal.ReadInt32(r, 16)),
                                Pid = Marshal.ReadInt32(r, 20)
                            });
                        }
                    }
                    else
                    {
                        // MIB_TCP6ROW_OWNER_PID: localAddr[16], localScope, localPort, remoteAddr[16], remoteScope, remotePort, state, pid = 56 bytes
                        for (int i = 0; i < count; i++)
                        {
                            IntPtr r = IntPtr.Add(row, i * 56);
                            var local = new byte[16];
                            var remote = new byte[16];
                            Marshal.Copy(r, local, 0, 16);
                            Marshal.Copy(IntPtr.Add(r, 24), remote, 0, 16);
                            list.Add(new TcpConnection
                            {
                                LocalAddress = new IPAddress(local),
                                LocalPort = Port((uint)Marshal.ReadInt32(r, 20)),
                                RemoteAddress = new IPAddress(remote),
                                RemotePort = Port((uint)Marshal.ReadInt32(r, 44)),
                                State = Marshal.ReadInt32(r, 48),
                                Pid = Marshal.ReadInt32(r, 52)
                            });
                        }
                    }
                    return;
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }
        }
    }
}
