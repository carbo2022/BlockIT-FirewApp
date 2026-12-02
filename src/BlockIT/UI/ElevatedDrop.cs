using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using BlockIT.Core;

namespace BlockIT.UI
{
    /// <summary>
    /// Arrastrar y soltar desde el Explorador a una ventana que se ejecuta como administrador.
    ///
    /// Windows (UIPI) bloquea el arrastre normal (OLE) desde un proceso sin privilegios, como el Explorador,
    /// hacia uno con privilegios, como BlockIT. Para permitirlo se usa el mecanismo clásico WM_DROPFILES
    /// y se permite ese mensaje con ChangeWindowMessageFilterEx (igual que hace Firewall App Blocker).
    /// </summary>
    internal sealed class ElevatedDrop
    {
        [DllImport("shell32.dll")]
        private static extern void DragAcceptFiles(IntPtr hWnd, bool fAccept);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern uint DragQueryFile(IntPtr hDrop, uint iFile, StringBuilder lpszFile, uint cch);

        [DllImport("shell32.dll")]
        private static extern void DragFinish(IntPtr hDrop);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool ChangeWindowMessageFilterEx(IntPtr hWnd, uint msg, uint action, IntPtr pChangeFilterStruct);

        private const int WM_DROPFILES = 0x0233;
        private const uint WM_COPYDATA = 0x004A;
        private const uint WM_COPYGLOBALDATA = 0x0049;
        private const uint MSGFLT_ALLOW = 1;

        private readonly Action<string[]> _onDrop;
        private readonly Dictionary<Control, Hook> _hooks = new Dictionary<Control, Hook>();

        public ElevatedDrop(Action<string[]> onDrop)
        {
            _onDrop = onDrop;
        }

        /// <summary>Activa el soltar archivos en el control y en todos sus hijos (también los que se añadan después).</summary>
        public void AttachRecursive(Control c)
        {
            if (c == null) return;
            if (!_hooks.ContainsKey(c))
            {
                var hook = new Hook(this);
                _hooks[c] = hook;
                if (c.IsHandleCreated) hook.Attach(c.Handle);
                c.HandleCreated += (s, e) => hook.Attach(c.Handle);
                c.HandleDestroyed += (s, e) => hook.Detach();
                c.ControlAdded += (s, e) => AttachRecursive(e.Control);
            }
            foreach (Control child in c.Controls) AttachRecursive(child);
        }

        private void HandleDrop(IntPtr hDrop)
        {
            var files = new List<string>();
            try
            {
                uint count = DragQueryFile(hDrop, 0xFFFFFFFF, null, 0);
                for (uint i = 0; i < count; i++)
                {
                    uint len = DragQueryFile(hDrop, i, null, 0);
                    var sb = new StringBuilder((int)len + 1);
                    if (DragQueryFile(hDrop, i, sb, (uint)sb.Capacity) > 0) files.Add(sb.ToString());
                }
            }
            catch (Exception ex)
            {
                Log.Error("Soltar archivos", ex);
            }
            finally
            {
                DragFinish(hDrop);
            }
            if (files.Count > 0) _onDrop(files.ToArray());
        }

        private sealed class Hook : NativeWindow
        {
            private readonly ElevatedDrop _owner;

            public Hook(ElevatedDrop owner) { _owner = owner; }

            public void Attach(IntPtr hwnd)
            {
                try
                {
                    if (Handle != IntPtr.Zero) ReleaseHandle();
                    AssignHandle(hwnd);
                    ChangeWindowMessageFilterEx(hwnd, WM_DROPFILES, MSGFLT_ALLOW, IntPtr.Zero);
                    ChangeWindowMessageFilterEx(hwnd, WM_COPYDATA, MSGFLT_ALLOW, IntPtr.Zero);
                    ChangeWindowMessageFilterEx(hwnd, WM_COPYGLOBALDATA, MSGFLT_ALLOW, IntPtr.Zero);
                    DragAcceptFiles(hwnd, true);
                }
                catch (Exception ex)
                {
                    Log.Error("Activar soltar archivos", ex);
                }
            }

            public void Detach()
            {
                try { if (Handle != IntPtr.Zero) ReleaseHandle(); } catch { }
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_DROPFILES)
                {
                    _owner.HandleDrop(m.WParam);
                    m.Result = IntPtr.Zero;
                    return;
                }
                base.WndProc(ref m);
            }
        }
    }
}
