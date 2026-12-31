using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

using SimpleTools.Ui;

namespace SimpleTools.DiskUsage
{
    /// <summary>File operations done the way Explorer does them: progress, conflicts, Recycle Bin and undo included.</summary>
    static class ShellOps
    {
        /// <summary>Returns false if the operation failed or the user cancelled part of it.</summary>
        static bool Run(IWin32Window owner, int func, IEnumerable<string> from, string to, short flags)
        {
            var op = new Native.SHFILEOPSTRUCT
            {
                hwnd = owner == null ? IntPtr.Zero : owner.Handle,
                wFunc = func,
                pFrom = string.Join("\0", from) + "\0", // the marshaller adds the second terminator
                pTo = to == null ? null : to + "\0",
                fFlags = flags
            };
            int result = Native.SHFileOperation(ref op);
            return result == 0 && !op.fAnyOperationsAborted;
        }

        public static bool Delete(IWin32Window owner, IList<string> paths, bool permanent)
        {
            short flags = Native.FOF_WANTNUKEWARNING;
            if (!permanent) flags |= Native.FOF_ALLOWUNDO;
            return Run(owner, Native.FO_DELETE, paths, null, flags);
        }

        public static bool Transfer(IWin32Window owner, IList<string> paths, string folder, bool move)
        {
            short flags = Native.FOF_ALLOWUNDO;
            // Pasting a copy into the folder it came from makes "name - Copy", as in Explorer.
            if (!move && paths.Any(p => SamePath(Path.GetDirectoryName(p.TrimEnd('\\')), folder))) flags |= Native.FOF_RENAMEONCOLLISION;
            return Run(owner, move ? Native.FO_MOVE : Native.FO_COPY, paths, folder, flags);
        }

        public static bool Rename(IWin32Window owner, string path, string newName)
        {
            if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                MessageBox.Show(owner, "A file name can't contain any of the following characters:\n\\ / : * ? \" < > |",
                                "Rename", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            string target = Path.Combine(Path.GetDirectoryName(path.TrimEnd('\\')), newName);
            return Run(owner, Native.FO_RENAME, new[] { path }, target, Native.FOF_ALLOWUNDO) && Tree.Exists(target);
        }

        public static bool SamePath(string a, string b)
        {
            return a != null && b != null && string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        // ---- Clipboard, in the format Explorer reads and writes ----

        public static void SetClipboard(IList<string> paths, bool cut)
        {
            var list = new StringCollection();
            foreach (string p in paths) list.Add(p);
            var data = new DataObject();
            data.SetFileDropList(list);
            data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
            try { Clipboard.SetDataObject(data, true, 5, 50); }
            catch (ExternalException) { }
        }

        public static bool CanPaste()
        {
            try { return Clipboard.ContainsFileDropList(); }
            catch (ExternalException) { return false; }
        }

        public static string[] GetClipboard(out bool cut)
        {
            cut = false;
            try
            {
                if (!Clipboard.ContainsFileDropList()) return null;
                var effect = Clipboard.GetData("Preferred DropEffect") as MemoryStream;
                if (effect != null && effect.Length >= 4)
                {
                    var bytes = new byte[4];
                    effect.Read(bytes, 0, 4);
                    cut = (BitConverter.ToInt32(bytes, 0) & 2) != 0;
                }
                return Clipboard.GetFileDropList().Cast<string>().ToArray();
            }
            catch (ExternalException) { return null; }
        }

        // ---- Other shell actions ----

        public static void Properties(IWin32Window owner, string path)
        {
            Native.SHObjectProperties(owner.Handle, Native.SHOP_FILEPATH, path, null);
        }

        public static void ShowInExplorer(string path)
        {
            try
            {
                if (path.Length <= 3) Process.Start("explorer.exe", "\"" + path + "\"");
                else Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            catch (Win32Exception) { }
        }

        public static void Open(IWin32Window owner, string path)
        {
            try { using (Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })) { } }
            catch (Win32Exception ex)
            {
                if (ex.NativeErrorCode != 1223) // cancelled
                    MessageBox.Show(owner, ex.Message, "Open", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>The modern folder picker. Returns null if cancelled.</summary>
        public static string PickFolder(IWin32Window owner)
        {
            var dialog = (Native.IFileDialog)new Native.FileOpenDialog();
            try
            {
                uint options;
                dialog.GetOptions(out options);
                dialog.SetOptions(options | Native.FOS_PICKFOLDERS | Native.FOS_FORCEFILESYSTEM | Native.FOS_PATHMUSTEXIST);
                dialog.SetTitle("Choose a folder to analyse");
                if (dialog.Show(owner.Handle) != 0) return null;
                Native.IShellItem item;
                dialog.GetResult(out item);
                string path;
                item.GetDisplayName(Native.SIGDN_FILESYSPATH, out path);
                Marshal.ReleaseComObject(item);
                return path;
            }
            catch (COMException) { return null; }
            finally { Marshal.ReleaseComObject(dialog); }
        }
    }

    /// <summary>
    /// The real Explorer context menu for the selection, with this tool's own commands on top.
    /// Verbs that change the tree (delete, rename, paste) are handed back so the tree can be updated.
    /// </summary>
    static class ShellMenu
    {
        public const int FirstShellId = 1000;
        static Native.IContextMenu2 active2;
        static Native.IContextMenu3 active3;

        public sealed class Item
        {
            public int Id;
            public string Text;
            public bool Enabled = true, Default;
            public static readonly Item Separator = new Item();
        }

        /// <summary>
        /// Shows the menu and returns what was chosen: "own:id" for one of our items, a verb that
        /// the caller must perform (delete, rename, paste, cut, copy, properties, open), "shell:verb"
        /// after the shell carried out a command itself, or null.
        /// </summary>
        public static string Show(Form owner, IList<string> paths, Point screen, IList<Item> items, bool canPaste)
        {
            IntPtr menu = Native.CreatePopupMenu();
            var pidls = new List<IntPtr>();
            object handler = null;
            Native.IShellFolder parent = null;
            try
            {
                foreach (Item item in items) Append(menu, item);
                Native.IContextMenu context = null;
                if (paths.Count > 0 && SameParent(paths)) context = CreateContextMenu(owner, paths, pidls, out parent, out handler);
                if (context != null)
                {
                    bool shift = (Control.ModifierKeys & Keys.Shift) != 0;
                    context.QueryContextMenu(menu, (uint)Native.GetMenuItemCount(menu), FirstShellId, 0x7FFF,
                        Native.CMF_NORMAL | Native.CMF_CANRENAME | (shift ? Native.CMF_EXTENDEDVERBS : 0));
                    active2 = handler as Native.IContextMenu2;
                    active3 = handler as Native.IContextMenu3;
                }
                else if (paths.Count > 0)
                {
                    // Items from different folders have no shared shell menu; offer the basics.
                    AppendOwn(menu, 901, "&Open", paths.Count == 1);
                    Append(menu, Item.Separator);
                    AppendOwn(menu, 902, "Cu&t", true);
                    AppendOwn(menu, 903, "&Copy", true);
                    AppendOwn(menu, 904, "&Paste", canPaste && paths.Count == 1);
                    Append(menu, Item.Separator);
                    AppendOwn(menu, 905, "&Delete", true);
                    AppendOwn(menu, 906, "Rena&me", paths.Count == 1);
                    Append(menu, Item.Separator);
                    AppendOwn(menu, 907, "P&roperties", paths.Count == 1);
                }
                int cmd = Native.TrackPopupMenuEx(menu, Native.TPM_RETURNCMD | Native.TPM_RIGHTBUTTON, screen.X, screen.Y, owner.Handle, IntPtr.Zero);
                active2 = null;
                active3 = null;
                if (cmd <= 0) return null;
                if (cmd >= 901 && cmd <= 907)
                    return new[] { "open", "cut", "copy", "paste", "delete", "rename", "properties" }[cmd - 901];
                if (cmd < FirstShellId) return "own:" + cmd;
                if (context == null) return null;

                string verb = Verb(context, cmd - FirstShellId);
                switch (verb)
                {
                    case "delete": case "rename": case "paste": return verb;
                }
                var info = new Native.CMINVOKECOMMANDINFOEX
                {
                    cbSize = Marshal.SizeOf(typeof(Native.CMINVOKECOMMANDINFOEX)),
                    fMask = Native.CMIC_MASK_UNICODE | Native.CMIC_MASK_PTINVOKE |
                            ((Control.ModifierKeys & Keys.Control) != 0 ? Native.CMIC_MASK_CONTROL_DOWN : 0) |
                            ((Control.ModifierKeys & Keys.Shift) != 0 ? Native.CMIC_MASK_SHIFT_DOWN : 0),
                    hwnd = owner.Handle,
                    lpVerb = (IntPtr)(cmd - FirstShellId),
                    lpVerbW = (IntPtr)(cmd - FirstShellId),
                    lpDirectoryW = Path.GetDirectoryName(paths[0].TrimEnd('\\')),
                    nShow = 1,
                    ptInvoke = new Native.POINT { X = screen.X, Y = screen.Y }
                };
                context.InvokeCommand(ref info);
                return "shell:" + verb;
            }
            finally
            {
                active2 = null;
                active3 = null;
                Native.DestroyMenu(menu);
                if (handler != null) Marshal.ReleaseComObject(handler);
                if (parent != null) Marshal.ReleaseComObject(parent);
                foreach (IntPtr p in pidls) Native.ILFree(p);
            }
        }

        /// <summary>Lets the shell draw and fill its submenus, such as Open with and Send to.</summary>
        public static bool HandleMessage(ref Message m)
        {
            if (active2 == null && active3 == null) return false;
            if (m.Msg != Native.WM_INITMENUPOPUP && m.Msg != Native.WM_DRAWITEM &&
                m.Msg != Native.WM_MEASUREITEM && m.Msg != Native.WM_MENUCHAR) return false;
            try
            {
                if (active3 != null)
                {
                    IntPtr result;
                    if (active3.HandleMenuMsg2(m.Msg, m.WParam, m.LParam, out result) == 0) { m.Result = result; return true; }
                }
                else if (active2.HandleMenuMsg(m.Msg, m.WParam, m.LParam) == 0) { m.Result = IntPtr.Zero; return true; }
            }
            catch (Exception) { }
            return false;
        }

        static bool SameParent(IList<string> paths)
        {
            string first = Path.GetDirectoryName(paths[0].TrimEnd('\\'));
            return paths.All(p => ShellOps.SamePath(Path.GetDirectoryName(p.TrimEnd('\\')), first) ||
                                  (first == null && Path.GetDirectoryName(p.TrimEnd('\\')) == null));
        }

        static Native.IContextMenu CreateContextMenu(Form owner, IList<string> paths, List<IntPtr> pidls,
                                                     out Native.IShellFolder parent, out object handler)
        {
            parent = null;
            handler = null;
            foreach (string path in paths)
            {
                IntPtr pidl;
                uint attrs;
                string name = path.Length == 2 ? path + "\\" : path;
                if (Native.SHParseDisplayName(name, IntPtr.Zero, out pidl, 0, out attrs) != 0) return null;
                pidls.Add(pidl);
            }
            Guid folderId = typeof(Native.IShellFolder).GUID;
            IntPtr last;
            if (Native.SHBindToParent(pidls[0], ref folderId, out parent, out last) != 0 || parent == null) return null;
            IntPtr[] children = pidls.Select(Native.ILFindLastID).ToArray();
            Guid menuId = typeof(Native.IContextMenu).GUID;
            object result;
            if (parent.GetUIObjectOf(owner.Handle, (uint)children.Length, children, ref menuId, IntPtr.Zero, out result) != 0) return null;
            handler = result;
            return result as Native.IContextMenu;
        }

        static string Verb(Native.IContextMenu context, int offset)
        {
            var sb = new StringBuilder(256);
            try
            {
                if (context.GetCommandString((UIntPtr)(uint)offset, Native.GCS_VERBW, IntPtr.Zero, sb, sb.Capacity) == 0)
                    return sb.ToString().ToLowerInvariant();
            }
            catch (Exception) { }
            return "";
        }

        static void Append(IntPtr menu, Item item)
        {
            uint pos = (uint)Native.GetMenuItemCount(menu);
            if (item == Item.Separator) { Native.InsertMenu(menu, pos, Native.MF_BYPOSITION | Native.MF_SEPARATOR, UIntPtr.Zero, null); return; }
            Native.InsertMenu(menu, pos, Native.MF_BYPOSITION | Native.MF_STRING | (item.Enabled ? 0 : Native.MF_GRAYED),
                              (UIntPtr)(uint)item.Id, item.Text);
            if (item.Default) Native.SetMenuDefaultItem(menu, pos, 1);
        }

        static void AppendOwn(IntPtr menu, int id, string text, bool enabled)
        {
            Append(menu, new Item { Id = id, Text = text, Enabled = enabled });
        }
    }
}
