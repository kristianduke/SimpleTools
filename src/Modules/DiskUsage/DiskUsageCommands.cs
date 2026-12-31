using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

using SimpleTools.Ui;

namespace SimpleTools.DiskUsage
{
    /// <summary>Commands: the command bar, menus, keyboard shortcuts and file operations.</summary>
    partial class DiskUsageForm
    {
        const int CmdToggle = 1, CmdShowInExplorer = 2, CmdRescanFolder = 3, CmdCopyPath = 4, CmdNewFolder = 5;

        void WireUp()
        {
            timer.Tick += delegate { Tick(); };
            grid.FileLoader = LoadFiles;
            grid.SelectionChanged += delegate { UpdateCommands(); statusRight.Text = SelectionSummary(); LayoutStatus(); };
            grid.Activated += n => ShellOps.Open(this, n.FullPath);
            grid.MenuRequested += ShowContextMenu;
            grid.RenameCommitted += RenameNode;
            grid.DragStarted += DragOut;
            grid.FilesDropped += (target, paths, effect) => Transfer(paths, target, effect == DragDropEffects.Move);

            select.Click += delegate { ShowSelectMenu(); };
            rescan.Click += delegate { if (root != null) Rescan(root.FullPath, true); };
            stop.Click += delegate { StopScan(); };
            newFolder.Click += delegate { NewFolder(); };
            cut.Click += delegate { ToClipboard(true); };
            copy.Click += delegate { ToClipboard(false); };
            paste.Click += delegate { Paste(); };
            rename.Click += delegate { grid.BeginRename(grid.FocusedNode); };
            delete.Click += delegate { Delete((ModifierKeys & Keys.Shift) != 0); };
            units.Click += delegate { ShowUnitsMenu(); };
            expand.Click += delegate { ShowExpandMenu(); };
            for (int i = 0; i < basisButtons.Length; i++)
            {
                Basis b = (Basis)i;
                basisButtons[i].Click += delegate { SetBasis(b); };
            }
            adminLink.LinkClicked += delegate { if (!Elevated) module.RestartElevated(root == null ? null : root.FullPath); };
        }

        void UpdateCommands()
        {
            bool scanning = job != null;
            List<Node> sel = grid.Visible ? grid.Selection : new List<Node>();
            bool items = sel.Count > 0 && sel.All(n => n.Kind != NodeKind.Root);
            Node f = grid.FocusedNode;
            rescan.Enabled = root != null;
            stop.Enabled = scanning;
            cut.Enabled = copy.Enabled = delete.Enabled = items;
            rename.Enabled = items && sel.Count == 1;
            newFolder.Enabled = paste.Enabled = root != null && f != null;
            expand.Enabled = root != null;
        }

        void StopScan()
        {
            if (job == null) return;
            job.Cancel();
        }

        void SetBasis(Basis b)
        {
            for (int i = 0; i < basisButtons.Length; i++) basisButtons[i].Checked = i == (int)b;
            grid.Basis = b;
        }

        List<string> SelectedPaths(bool allowRoot)
        {
            return grid.Selection.Where(n => allowRoot || n.Kind != NodeKind.Root).Select(n => n.FullPath).ToList();
        }

        /// <summary>The folder that new or pasted items go into: the focused folder, or the folder of the focused file.</summary>
        Node TargetFolder()
        {
            Node f = grid.FocusedNode;
            if (f == null) return root;
            return f.IsFolder && f.Kind != NodeKind.Link ? f : f.Parent;
        }

        // ---- Menus ----

        ContextMenuStrip NewMenu()
        {
            ContextMenuStrip menu = Theme.Current.CreateMenu();
            menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
            return menu;
        }

        static ToolStripMenuItem Item(ContextMenuStrip menu, string text, bool isChecked, Action click)
        {
            var item = new ToolStripMenuItem(text) { Checked = isChecked };
            item.Click += delegate { click(); };
            menu.Items.Add(item);
            return item;
        }

        void ShowBelow(ContextMenuStrip menu, Control button)
        {
            menu.Show(button, new Point(0, button.Height + Px(2)));
        }

        void ShowSelectMenu()
        {
            ContextMenuStrip menu = NewMenu();
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady || drive.DriveType == DriveType.CDRom) continue;
                    string path = drive.RootDirectory.FullName;
                    string label = drive.VolumeLabel.Length > 0 ? drive.VolumeLabel : "Local Disk";
                    Item(menu, label + " (" + path.TrimEnd('\\') + ")    " + Format.Size(drive.TotalFreeSpace, SizeUnit.Auto) + " free",
                         root != null && ShellOps.SamePath(root.FullPath, path), () => StartScan(path));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            menu.Items.Add(new ToolStripSeparator());
            Item(menu, "Choose a folder...", false, PickFolder);
            if (root != null)
            {
                Node f = grid.FocusedNode;
                if (f != null && f != root && f.IsFolder && f.Kind != NodeKind.Link)
                    Item(menu, "Analyse \"" + f.Name + "\" on its own", false, () => StartScan(f.FullPath));
                if (root.Parent == null && root.FullPath.Length > 3)
                {
                    string up = Path.GetDirectoryName(root.FullPath);
                    if (up != null) Item(menu, "Analyse the folder above", false, () => StartScan(up));
                }
                menu.Items.Add(new ToolStripSeparator());
                Item(menu, "Start page", false, ShowStartPage);
            }
            ShowBelow(menu, select);
        }

        void ShowUnitsMenu()
        {
            ContextMenuStrip menu = NewMenu();
            string[] names = { "Automatic", "Bytes", "KB", "MB", "GB", "TB" };
            for (int i = 0; i < names.Length; i++)
            {
                SizeUnit u = (SizeUnit)i;
                Item(menu, names[i], grid.Unit == u, () => { grid.Unit = u; UpdateHeader(); UpdateStatus(job); });
            }
            ShowBelow(menu, units);
        }

        void ShowExpandMenu()
        {
            if (root == null) return;
            ContextMenuStrip menu = NewMenu();
            Item(menu, "Collapse all", false, () => grid.ExpandLevels(root, 1));
            menu.Items.Add(new ToolStripSeparator());
            Item(menu, "1 level", false, () => grid.ExpandLevels(root, 1));
            Item(menu, "2 levels", false, () => grid.ExpandLevels(root, 2));
            Item(menu, "3 levels", false, () => grid.ExpandLevels(root, 3));
            Item(menu, "4 levels", false, () => grid.ExpandLevels(root, 4));
            Node f = grid.FocusedNode;
            if (f != null && f.IsFolder && f != root)
            {
                menu.Items.Add(new ToolStripSeparator());
                Item(menu, "Everything inside \"" + f.Name + "\"", false, () => grid.ExpandLevels(f, 64));
            }
            ShowBelow(menu, expand);
        }

        void ShowContextMenu(Point screen)
        {
            List<Node> sel = grid.Selection;
            if (sel.Count == 0) return;
            Node first = sel[0];
            bool single = sel.Count == 1;
            var items = new List<ShellMenu.Item>();
            if (single && first.IsFolder && first.Kind != NodeKind.Link && first != root)
                items.Add(new ShellMenu.Item { Id = CmdToggle, Text = first.Expanded ? "Collapse" : "Expand", Default = true });
            items.Add(new ShellMenu.Item { Id = CmdShowInExplorer, Text = "Show in File Explorer" });
            if (single && first.IsFolder && first.Kind != NodeKind.Link)
            {
                items.Add(new ShellMenu.Item { Id = CmdRescanFolder, Text = "Rescan this folder\tF5", Enabled = job == null || first == root });
                items.Add(new ShellMenu.Item { Id = CmdNewFolder, Text = "New folder here\tCtrl+Shift+N" });
            }
            items.Add(new ShellMenu.Item { Id = CmdCopyPath, Text = sel.Count > 1 ? "Copy paths" : "Copy path" });
            items.Add(ShellMenu.Item.Separator);

            List<string> paths = SelectedPaths(true);
            string result = ShellMenu.Show(this, paths, screen, items, ShellOps.CanPaste());
            if (result == null) return;
            switch (result)
            {
                case "own:1": grid.SetExpanded(first, !first.Expanded); break;
                case "own:2": ShellOps.ShowInExplorer(first.FullPath); break;
                case "own:3": Rescan(first); break;
                case "own:4": try { Clipboard.SetText(string.Join(Environment.NewLine, paths)); } catch (Exception) { } break;
                case "own:5": NewFolder(); break;
                case "open": ShellOps.Open(this, first.FullPath); break;
                case "cut": ToClipboard(true); break;
                case "copy": ToClipboard(false); break;
                case "paste": Paste(); break;
                case "delete": Delete((ModifierKeys & Keys.Shift) != 0); break;
                case "rename": grid.BeginRename(first); break;
                case "properties": ShellOps.Properties(this, first.FullPath); break;
                default:
                    // Commands such as "Create shortcut", "Extract here" or "Restore" can change the folder.
                    if (result.StartsWith("shell:", StringComparison.Ordinal) && !IsHarmless(result.Substring(6)))
                        foreach (Node parent in sel.Select(n => n.Parent ?? n).Distinct()) RefreshFolder(parent);
                    break;
            }
        }

        static bool IsHarmless(string verb)
        {
            switch (verb)
            {
                case "open": case "opennewwindow": case "explore": case "properties": case "copy": case "cut":
                case "find": case "runas": case "edit": case "print": case "copyaspath": case "openas": case "opencontaining":
                    return true;
            }
            return false;
        }

        // ---- Keyboard ----

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Only while the list has the focus, so typing in the rename box behaves normally.
            if (grid.Visible && msg.HWnd == grid.Handle && HandleShortcut(keyData)) return true;
            if (keyData == Keys.F5 && root != null) { Rescan(root.FullPath, true); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        bool HandleShortcut(Keys keys)
        {
            switch (keys)
            {
                case Keys.Control | Keys.C: ToClipboard(false); return true;
                case Keys.Control | Keys.X: ToClipboard(true); return true;
                case Keys.Control | Keys.V: Paste(); return true;
                case Keys.Delete: Delete(false); return true;
                case Keys.Shift | Keys.Delete: Delete(true); return true;
                case Keys.F2: grid.BeginRename(grid.FocusedNode); return true;
                case Keys.F5: Rescan(grid.FocusedNode); return true;
                case Keys.Control | Keys.Shift | Keys.N: NewFolder(); return true;
                case Keys.Alt | Keys.Enter:
                    if (grid.FocusedNode != null) ShellOps.Properties(this, grid.FocusedNode.FullPath);
                    return true;
                case Keys.Control | Keys.Shift | Keys.C:
                    try { Clipboard.SetText(string.Join(Environment.NewLine, SelectedPaths(true))); } catch (Exception) { }
                    return true;
                case Keys.Escape: if (job != null) { StopScan(); return true; } return false;
            }
            return false;
        }

        // ---- File operations ----

        void ToClipboard(bool cutting)
        {
            List<string> paths = SelectedPaths(false);
            if (paths.Count > 0) ShellOps.SetClipboard(paths, cutting);
        }

        void Paste()
        {
            Node target = TargetFolder();
            if (target == null) return;
            bool cutting;
            string[] paths = ShellOps.GetClipboard(out cutting);
            if (paths == null || paths.Length == 0) return;
            if (Transfer(paths, target, cutting) && cutting)
                try { Clipboard.Clear(); } catch (Exception) { }
        }

        bool Transfer(string[] paths, Node target, bool move)
        {
            bool ok = ShellOps.Transfer(this, paths, target.FullPath, move);
            RefreshFolder(target);
            if (move) RefreshParents(paths);
            return ok;
        }

        void RefreshParents(IEnumerable<string> paths)
        {
            if (root == null) return;
            foreach (string folder in paths.Select(p => Path.GetDirectoryName(p.TrimEnd('\\'))).Where(p => p != null)
                                           .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Node n = Tree.Find(root, folder);
                if (n != null) RefreshFolder(n);
            }
        }

        void Delete(bool permanent)
        {
            List<Node> sel = grid.Selection.Where(n => n.Kind != NodeKind.Root).ToList();
            if (sel.Count == 0) return;
            List<string> paths = sel.Select(n => n.FullPath).ToList();
            ShellOps.Delete(this, paths, permanent);
            foreach (Node parent in sel.Select(n => n.Parent).Distinct()) RefreshFolder(parent);
        }

        bool RenameNode(Node n, string newName)
        {
            if (!ShellOps.Rename(this, n.FullPath, newName)) return false;
            n.Name = newName;
            return true;
        }

        void NewFolder()
        {
            Node target = TargetFolder();
            if (target == null) return;
            string basePath = target.FullPath.TrimEnd('\\') + "\\";
            string name = "New folder";
            for (int i = 2; Tree.Exists(basePath + name); i++) name = "New folder (" + i + ")";
            try { Directory.CreateDirectory(Native.LongPath(basePath + name)); }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "New folder", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            bool busy = job != null;
            RefreshFolder(target);
            if (busy) return; // shown once the running scan has finished
            grid.SetExpanded(target, true);
            Node created = Tree.Find(root, basePath + name);
            if (created == null) return;
            grid.SelectOnly(created);
            grid.BeginRename(created);
        }

        void DragOut(List<Node> nodes)
        {
            string[] paths = nodes.Select(n => n.FullPath).ToArray();
            var data = new DataObject(DataFormats.FileDrop, paths);
            grid.DoDragDrop(data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
            // Explorer moves files itself and does not always say so; look at the source folders again.
            foreach (Node parent in nodes.Select(n => n.Parent).Where(p => p != null).Distinct()) RefreshFolder(parent);
        }
    }
}
