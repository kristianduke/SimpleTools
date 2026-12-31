using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Windows.Forms;

using SimpleTools.Ui;

namespace SimpleTools.DiskUsage
{
    partial class DiskUsageForm : Form
    {
        static readonly bool Elevated = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

        readonly DiskUsageModule module;
        readonly FlowLayoutPanel bar;
        readonly Panel header, body, status;
        readonly Label title, subtitle, statusLeft, statusRight;
        readonly LinkLabel adminLink;
        readonly UsageBar usage;
        readonly ProgressLine progress;
        readonly Card card;
        readonly TreeGrid grid;
        readonly FlowLayoutPanel startPage;
        readonly ToolTip tips = new ToolTip();
        readonly Timer timer = new Timer { Interval = 350 };
        readonly DirReader uiReader = new DirReader();
        readonly HashSet<Node> pendingRefresh = new HashSet<Node>();
        readonly FluentButton select, rescan, stop, newFolder, cut, copy, paste, rename, delete, units, expand;
        readonly FluentButton[] basisButtons;

        Node root;
        ScanJob job, mainJob;
        HashSet<string> restoreExpanded;
        TimeSpan lastScanTime;

        static int Px(float v) { return Theme.Px(v); }

        public DiskUsageForm(DiskUsageModule module)
        {
            this.module = module;
            if (Elevated) Native.EnableBackupPrivilege();
            Text = "Disk Usage";
            Icon = TrayApp.LoadIcon(new Size(32, 32));
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Px(1100), Px(700));
            MinimumSize = new Size(Px(720), Px(420));
            KeyPreview = false;

            // Command bar
            bar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = Px(48),
                Padding = new Padding(Px(8), Px(8), Px(8), 0),
                WrapContents = false,
                AutoScroll = false
            };
            select = Command("&Select", "\uE8B7", "Choose a drive or folder to analyse");
            select.Dropdown = true;
            select.Fit();
            rescan = Command("&Rescan", "\uE72C", "Scan everything again (F5 rescans the selected folder)");
            stop = Command("S&top", "\uE71A", "Stop scanning");
            bar.Controls.Add(new BarSeparator());
            newFolder = Command("", "\uE8F4", "New folder (Ctrl+Shift+N)");
            cut = Command("", "\uE8C6", "Cut (Ctrl+X)");
            copy = Command("", "\uE8C8", "Copy (Ctrl+C)");
            paste = Command("", "\uE77F", "Paste (Ctrl+V)");
            rename = Command("", "\uE8AC", "Rename (F2)");
            delete = Command("", "\uE74D", "Delete (Del); Shift+Del deletes permanently");
            bar.Controls.Add(new BarSeparator());
            basisButtons = new[]
            {
                Command("Size", null, "Sort and compare by size"),
                Command("Allocated", null, "Sort and compare by space used on disk"),
                Command("Files", null, "Sort and compare by number of files")
            };
            basisButtons[0].Checked = true;
            bar.Controls.Add(new BarSeparator());
            units = Command("Units", "\uE8EF", "Units for sizes");
            units.Dropdown = true;
            units.Fit();
            expand = Command("Expand", "\uE8FD", "Show more or fewer levels");
            expand.Dropdown = true;
            expand.Fit();

            // Title area
            header = new Panel { Dock = DockStyle.Top, Height = Px(76) };
            title = new Label { AutoSize = false, UseMnemonic = false, AutoEllipsis = true };
            subtitle = new Label { AutoSize = false, UseMnemonic = false, AutoEllipsis = true };
            usage = new UsageBar { Visible = false };
            header.Controls.AddRange(new Control[] { title, subtitle, usage });
            header.Resize += delegate { LayoutHeader(); };
            progress = new ProgressLine { Dock = DockStyle.Top, Visible = false };

            // Content
            body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Px(12), Px(4), Px(12), 0) };
            card = new Card { Dock = DockStyle.Fill };
            grid = new TreeGrid { Dock = DockStyle.Fill, Visible = false };
            startPage = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(Px(24)), AutoScroll = true };
            card.Controls.Add(grid);
            card.Controls.Add(startPage);
            body.Controls.Add(card);
            card.Resize += delegate { InsetCard(); };

            // Status bar
            status = new Panel { Dock = DockStyle.Bottom, Height = Px(32), Padding = new Padding(Px(16), 0, Px(16), 0) };
            statusLeft = new Label { Dock = DockStyle.Left, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
            adminLink = new LinkLabel { Dock = DockStyle.Left, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, Visible = false,
                                        Padding = new Padding(Px(12), 0, 0, 0), LinkBehavior = LinkBehavior.HoverUnderline };
            statusRight = new Label { Dock = DockStyle.Right, AutoSize = true, TextAlign = ContentAlignment.MiddleRight, UseMnemonic = false };
            status.Controls.AddRange(new Control[] { adminLink, statusLeft, statusRight });
            status.Resize += delegate { LayoutStatus(); };

            Controls.Add(body);
            Controls.Add(progress);
            Controls.Add(header);
            Controls.Add(bar);
            Controls.Add(status);

            WireUp();
            ApplyTheme();
            Theme.Changed += OnThemeChanged;
            ShowStartPage();
            UpdateCommands();

            string resume = module.TakeResumePath();
            if (resume != null) Shown += delegate { StartScan(resume); };
        }

        FluentButton Command(string text, string glyph, string tip)
        {
            var b = new FluentButton(text, glyph);
            if (text.Length == 0) b.AccessibleName = tip.Split('(')[0].Trim();
            tips.SetToolTip(b, tip);
            bar.Controls.Add(b);
            return b;
        }

        // ---- Theme and layout ----

        void OnThemeChanged(object sender, EventArgs e) { ApplyTheme(); }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.Current.ApplyChrome(Handle);
        }

        void ApplyTheme()
        {
            Theme t = Theme.Current;
            if (IsHandleCreated) t.ApplyChrome(Handle);
            Font = t.Font;
            BackColor = bar.BackColor = header.BackColor = body.BackColor = status.BackColor = progress.BackColor = t.Window;
            card.BackColor = t.Window;
            startPage.BackColor = t.Surface;
            title.Font = t.Title;
            title.ForeColor = t.Text;
            subtitle.Font = t.Font;
            subtitle.ForeColor = statusLeft.ForeColor = statusRight.ForeColor = t.TextSecondary;
            statusLeft.Font = statusRight.Font = adminLink.Font = t.Font;
            adminLink.LinkColor = adminLink.ActiveLinkColor = t.AccentText;
            adminLink.VisitedLinkColor = t.AccentText;
            title.BackColor = subtitle.BackColor = t.Window;
            foreach (Control c in bar.Controls) { var b = c as FluentButton; if (b != null) b.Fit(); }
            foreach (Control c in startPage.Controls) c.ForeColor = t.Text;
            InsetCard();
            LayoutHeader();
            LayoutStatus();
            InvalidateAll(this);
        }

        static void InvalidateAll(Control c)
        {
            c.Invalidate();
            foreach (Control child in c.Controls) InvalidateAll(child);
        }

        /// <summary>Keeps the square grid inside the card's rounded corners and hairline border.</summary>
        void InsetCard()
        {
            int r = Theme.Current.Radius;
            card.Padding = new Padding(1, Math.Max(1, r / 2 + 1), 1, Math.Max(1, r / 2 + 1));
        }

        void LayoutHeader()
        {
            int left = Px(20), right = header.Width - Px(20);
            int barW = usage.Visible ? Math.Min(Px(320), (right - left) / 3) : 0;
            int textRight = usage.Visible ? right - barW - Px(24) : right;
            title.Bounds = new Rectangle(left, Px(10), Math.Max(0, textRight - left), Px(32));
            subtitle.Bounds = new Rectangle(left + Px(1), Px(44), Math.Max(0, textRight - left), Px(22));
            usage.Bounds = new Rectangle(right - barW, Px(52), barW, Px(6));
        }

        void LayoutStatus()
        {
            // The labels size themselves; only keep long text from pushing the selection summary away.
            statusLeft.MaximumSize = new Size(Math.Max(Px(100), status.Width - statusRight.Width - Px(60)), 0);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Theme.Changed -= OnThemeChanged;
                if (job != null) job.Cancel();
                timer.Dispose();
                tips.Dispose();
                uiReader.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void WndProc(ref Message m)
        {
            if (ShellMenu.HandleMessage(ref m)) return;
            base.WndProc(ref m);
        }

        // ---- Start page ----

        void ShowStartPage()
        {
            CancelJob();
            root = null;
            grid.Root = null;
            grid.Visible = false;
            startPage.SuspendLayout();
            while (startPage.Controls.Count > 0) startPage.Controls[0].Dispose();
            Theme t = Theme.Current;
            var heading = new Label
            {
                Text = "Choose what to analyse",
                Font = t.Title,
                ForeColor = t.Text,
                AutoSize = false,
                Size = new Size(Px(560), Px(36)),
                Margin = new Padding(0, 0, 0, Px(12))
            };
            startPage.Controls.Add(heading);
            startPage.SetFlowBreak(heading, true);
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady || (drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable &&
                                           drive.DriveType != DriveType.Network)) continue;
                    var tile = new DriveCard(drive);
                    tile.Click += delegate { StartScan(tile.Root); };
                    startPage.Controls.Add(tile);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (startPage.Controls.Count > 1) startPage.SetFlowBreak(startPage.Controls[startPage.Controls.Count - 1], true);
            var folder = new FluentButton("Choose a folder...", "\uE838") { Primary = true, Margin = new Padding(0, Px(8), 0, 0) };
            folder.Fit();
            folder.Click += delegate { PickFolder(); };
            startPage.Controls.Add(folder);
            startPage.ResumeLayout();
            startPage.Visible = true;
            title.Text = "Disk Usage";
            subtitle.Text = "Find out what is taking up space. Scanning reads folder listings only, never file contents.";
            usage.Visible = false;
            LayoutHeader();
            SetStatus("Ready", "");
            UpdateCommands();
        }

        void PickFolder()
        {
            string path = ShellOps.PickFolder(this);
            if (path != null) StartScan(path);
        }

        // ---- Scanning ----

        void StartScan(string path)
        {
            try
            {
                path = Path.GetFullPath(path.Length == 2 && path[1] == ':' ? path + "\\" : path);
                if (path.Length > 3) path = path.TrimEnd('\\');
            }
            catch (Exception) { }
            if (!Directory.Exists(path))
            {
                MessageBox.Show(this, path + " could not be found.", "Disk Usage", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            CancelJob();
            pendingRefresh.Clear();
            restoreExpanded = null;
            root = new Node(path, null, NodeKind.Root);
            root.FileList = Tree.ReadFiles(root, uiReader);
            startPage.Visible = false;
            grid.Visible = true;
            grid.Root = root;
            grid.Focus();
            lastScanTime = TimeSpan.Zero;
            RunJob(new[] { root });
            mainJob = job;
            UpdateHeader();
        }

        void RunJob(IList<Node> nodes)
        {
            var started = new ScanJob(module.Threads.Value);
            job = started;
            started.Finished += delegate
            {
                if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)delegate { JobFinished(started); });
            };
            started.Start(nodes);
            progress.Visible = true;
            timer.Start();
            UpdateCommands();
            Tick();
        }

        void CancelJob()
        {
            if (job != null) job.Cancel();
            job = null;
            timer.Stop();
            progress.Visible = false;
        }

        void JobFinished(ScanJob finished)
        {
            if (finished != job) return;
            job = null;
            timer.Stop();
            progress.Visible = false;
            if (root == null) return;
            if (finished == mainJob) lastScanTime = DateTime.Now - finished.Started;
            Tree.Aggregate(root);
            RestoreExpanded();
            grid.RefreshRows();
            UpdateHeader();
            UpdateStatus(null);
            UpdateCommands();
            // Changes made while a scan was running are applied now.
            List<Node> waiting = pendingRefresh.ToList();
            pendingRefresh.Clear();
            foreach (Node n in waiting) RefreshFolder(n);
        }

        void Tick()
        {
            if (root == null) return;
            Tree.Aggregate(root);
            RestoreExpanded();
            grid.RefreshRows();
            UpdateHeader();
            UpdateStatus(job);
        }

        Node[] LoadFiles(Node folder) { return Tree.ReadFiles(folder, uiReader); }

        /// <summary>Re-reads one folder's listing: removes what is gone, scans what is new, keeps the rest.</summary>
        void RefreshFolder(Node folder)
        {
            if (root == null || folder == null || !folder.IsUnder(root)) return;
            if (!folder.IsFolder) folder = folder.Parent;
            if (job != null) { pendingRefresh.Add(folder); return; }
            string path = folder.FullPath;
            if (folder != root && !Directory.Exists(Native.LongPath(path))) { RefreshFolder(folder.Parent); return; }

            var old = new Dictionary<string, Node>(StringComparer.OrdinalIgnoreCase);
            if (folder.Subfolders != null) foreach (Node s in folder.Subfolders) old[s.Name] = s;
            var list = new List<Node>();
            var added = new List<Node>();
            long size = 0, alloc = 0, newest = 0;
            int files = 0;
            folder.Error = !uiReader.Open(path);
            while (!folder.Error && uiReader.Next())
            {
                if (uiReader.IsDirectory)
                {
                    string name = uiReader.Name;
                    NodeKind kind = uiReader.IsReparse ? NodeKind.Link : NodeKind.Folder;
                    Node child;
                    if (old.TryGetValue(name, out child) && child.Kind == kind) { child.Name = name; list.Add(child); continue; }
                    child = new Node(name, folder, kind) { OwnWrite = uiReader.WriteTime };
                    if (kind == NodeKind.Link) child.Subfolders = new Node[0];
                    else added.Add(child);
                    list.Add(child);
                }
                else
                {
                    size += uiReader.Size;
                    alloc += uiReader.Alloc;
                    if (uiReader.WriteTime > newest) newest = uiReader.WriteTime;
                    files++;
                }
            }
            uiReader.Close();
            folder.OwnSize = size;
            folder.OwnAlloc = alloc;
            folder.OwnFiles = files;
            folder.OwnWrite = Math.Max(newest, folder.OwnWrite);
            folder.Subfolders = list.ToArray();
            if (folder.FileList != null) folder.FileList = LoadFiles(folder);
            if (added.Count > 0) RunJob(added);
            Tree.Aggregate(root);
            grid.RefreshRows();
            UpdateHeader();
            if (job == null) UpdateStatus(null);
        }

        /// <summary>Scans a folder and everything in it again, keeping what was expanded.</summary>
        void Rescan(Node folder)
        {
            if (root == null) return;
            if (folder == null || folder == root) { Rescan(root.FullPath, true); return; }
            if (!folder.IsFolder) folder = folder.Parent;
            if (job != null) { pendingRefresh.Add(folder); return; }
            restoreExpanded = ExpandedPaths(folder);
            folder.Subfolders = null;
            folder.OwnSize = folder.OwnAlloc = folder.OwnFiles = 0;
            folder.Error = false;
            if (folder.FileList != null) folder.FileList = LoadFiles(folder);
            RunJob(new[] { folder });
        }

        void Rescan(string path, bool keepExpanded)
        {
            HashSet<string> expanded = keepExpanded && root != null ? ExpandedPaths(root) : null;
            StartScan(path);
            restoreExpanded = expanded;
        }

        HashSet<string> ExpandedPaths(Node start)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var stack = new Stack<Node>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                Node n = stack.Pop();
                if (!n.Expanded) continue;
                set.Add(n.FullPath);
                Node[] subs = n.Subfolders;
                if (subs != null) foreach (Node s in subs) stack.Push(s);
            }
            return set;
        }

        /// <summary>Re-opens folders that were expanded before a rescan, as soon as they have been read.</summary>
        void RestoreExpanded()
        {
            if (restoreExpanded == null || root == null) return;
            var stack = new Stack<Node>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                Node n = stack.Pop();
                Node[] subs = n.Subfolders;
                if (subs == null) continue;
                foreach (Node s in subs)
                {
                    if (s.Expanded || !restoreExpanded.Contains(s.FullPath)) { if (s.Expanded) stack.Push(s); continue; }
                    s.Expanded = true;
                    if (s.FileList == null) s.FileList = LoadFiles(s);
                    stack.Push(s);
                }
            }
            if (job == null) restoreExpanded = null;
        }

        // ---- Header and status ----

        void UpdateHeader()
        {
            if (root == null) return;
            string path = root.FullPath;
            SizeUnit u = grid.Unit;
            usage.Visible = false;
            if (path.Length <= 3)
            {
                try
                {
                    var drive = new DriveInfo(path);
                    string label = drive.VolumeLabel.Length > 0 ? drive.VolumeLabel : "Local Disk";
                    title.Text = label + " (" + path.TrimEnd('\\') + ")";
                    long used = drive.TotalSize - drive.TotalFreeSpace;
                    subtitle.Text = Format.Size(used, u) + " used of " + Format.Size(drive.TotalSize, u) + "  \u00B7  " +
                                    Format.Size(drive.TotalFreeSpace, u) + " free  \u00B7  " + drive.DriveFormat;
                    usage.Fraction = drive.TotalSize > 0 ? (double)used / drive.TotalSize : 0;
                    usage.Visible = true;
                }
                catch (Exception) { title.Text = path; subtitle.Text = ""; }
            }
            else
            {
                title.Text = Path.GetFileName(path);
                subtitle.Text = path + "  \u00B7  " + Format.Size(root.Size, u) + " in " + Format.Count(root.Files) + " files";
            }
            LayoutHeader();
        }

        void UpdateStatus(ScanJob running)
        {
            if (root == null) return;
            string left;
            if (running != null)
            {
                double secs = (DateTime.Now - running.Started).TotalSeconds;
                left = "Scanning\u2026  " + Format.Count(root.Files) + " files  \u00B7  " + Format.Count(root.Folders) + " folders  \u00B7  " +
                       Format.Size(root.Size, SizeUnit.Auto) + "  \u00B7  " + secs.ToString("0") + " s";
            }
            else
            {
                left = Format.Count(root.Files) + " files  \u00B7  " + Format.Count(root.Folders) + " folders";
                if (lastScanTime > TimeSpan.Zero) left += "  \u00B7  scanned in " + lastScanTime.TotalSeconds.ToString("0.0") + " s";
                if (root.Incomplete) left += "  \u00B7  stopped before the end";
            }
            long errors = root.Errors;
            adminLink.Visible = errors > 0;
            if (errors > 0)
            {
                string text = Format.Count(errors) + (errors == 1 ? " folder" : " folders") + " could not be read";
                adminLink.Text = Elevated ? text : text + ". Restart as administrator";
                adminLink.LinkArea = Elevated ? new LinkArea(0, 0) : new LinkArea(text.Length + 2, adminLink.Text.Length - text.Length - 2);
            }
            SetStatus(left, SelectionSummary());
        }

        void SetStatus(string left, string right)
        {
            statusLeft.Text = left;
            statusRight.Text = right;
            LayoutStatus();
        }

        string SelectionSummary()
        {
            List<Node> sel = grid.Selection;
            if (sel.Count == 0) return "";
            // Leave out items inside another selected folder, so nothing is counted twice.
            var set = new HashSet<Node>(sel);
            long total = sel.Where(n => { for (Node p = n.Parent; p != null; p = p.Parent) if (set.Contains(p)) return false; return true; })
                            .Sum(n => n.Size);
            return (sel.Count == 1 ? sel[0].Name : sel.Count + " items selected") + "  \u00B7  " + Format.Size(total, grid.Unit);
        }
    }
}
