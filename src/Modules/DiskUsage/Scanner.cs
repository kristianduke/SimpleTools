using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

using SimpleTools.Ui;

namespace SimpleTools.DiskUsage
{
    enum NodeKind { Root, Folder, Link, File }

    /// <summary>
    /// A folder or file in the tree. Scan workers fill in the Own* fields of a folder and then publish its
    /// subfolders once; the UI thread computes the totals from those and owns everything else.
    /// </summary>
    sealed class Node
    {
        public string Name;
        public Node Parent;
        public NodeKind Kind;

        // Written by the scan worker before Subfolders is published.
        public long OwnSize, OwnAlloc, OwnWrite;
        public int OwnFiles;
        public bool Error;
        Node[] subfolders;

        // Totals, computed on the UI thread by Tree.Aggregate. For files these are the file's own values.
        public long Size, Alloc, Files, Folders, LastWrite, Errors;
        public bool Incomplete;

        // UI state.
        public bool Expanded;
        public Node[] FileList; // loaded when the folder is first expanded

        public Node(string name, Node parent, NodeKind kind)
        {
            Name = name;
            Parent = parent;
            Kind = kind;
        }

        /// <summary>Null until the folder has been read.</summary>
        public Node[] Subfolders
        {
            get { return Volatile.Read(ref subfolders); }
            set { Volatile.Write(ref subfolders, value); }
        }

        public bool IsFolder { get { return Kind != NodeKind.File; } }
        public bool Scanned { get { return Subfolders != null; } }

        public string FullPath
        {
            get
            {
                if (Parent == null) return Name;
                string parent = Parent.FullPath;
                return parent.EndsWith("\\", StringComparison.Ordinal) ? parent + Name : parent + "\\" + Name;
            }
        }

        public int Depth
        {
            get
            {
                int d = 0;
                for (Node n = Parent; n != null; n = n.Parent) d++;
                return d;
            }
        }

        public bool IsUnder(Node ancestor)
        {
            for (Node n = this; n != null; n = n.Parent) if (n == ancestor) return true;
            return false;
        }

        public override string ToString() { return Name; } // what screen readers announce
    }

    /// <summary>
    /// Reads a directory with NtQueryDirectoryFile into a large reusable buffer. This returns size, allocated
    /// size and dates for hundreds of entries per call, without the per-file work of FindNextFile.
    /// </summary>
    sealed class DirReader : IDisposable
    {
        const int BufferSize = 256 * 1024, FileDirectoryInformation = 1;
        readonly IntPtr buffer = Marshal.AllocHGlobal(BufferSize);
        SafeFileHandle handle;
        IntPtr entry;
        bool more;

        public long Size, Alloc, WriteTime;
        public int Attributes;

        public bool IsDirectory { get { return (Attributes & Native.FILE_ATTRIBUTE_DIRECTORY) != 0; } }
        public bool IsReparse { get { return (Attributes & Native.FILE_ATTRIBUTE_REPARSE_POINT) != 0; } }

        /// <summary>Returns false if the folder cannot be opened, usually because access is denied.</summary>
        public bool Open(string path)
        {
            Close();
            handle = Native.OpenDirectory(path);
            if (handle.IsInvalid) { Close(); return false; }
            entry = IntPtr.Zero;
            more = Fill();
            return true;
        }

        bool Fill()
        {
            Native.IO_STATUS_BLOCK io;
            int status = Native.NtQueryDirectoryFile(handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out io,
                buffer, BufferSize, FileDirectoryInformation, false, IntPtr.Zero, false);
            if (status < 0) return false; // STATUS_NO_MORE_FILES or an error
            entry = buffer;
            return true;
        }

        /// <summary>Moves to the next entry other than . and ..</summary>
        public bool Next()
        {
            while (more)
            {
                if (entry == IntPtr.Zero) { more = Fill(); continue; }
                IntPtr e = entry;
                int next = Marshal.ReadInt32(e);
                entry = next == 0 ? IntPtr.Zero : e + next;
                Current = e;
                WriteTime = Marshal.ReadInt64(e, 24);
                Size = Marshal.ReadInt64(e, 40);
                Alloc = Marshal.ReadInt64(e, 48);
                Attributes = Marshal.ReadInt32(e, 56);
                if (IsDirectory && IsDots(e)) continue;
                return true;
            }
            return false;
        }

        IntPtr Current;

        static bool IsDots(IntPtr e)
        {
            int length = Marshal.ReadInt32(e, 60);
            if (length != 2 && length != 4) return false;
            if (Marshal.ReadInt16(e, 64) != '.') return false;
            return length == 2 || Marshal.ReadInt16(e, 66) == '.';
        }

        /// <summary>Only built when asked for: files are counted without ever creating a string.</summary>
        public string Name
        {
            get { return Marshal.PtrToStringUni(Current + 64, Marshal.ReadInt32(Current, 60) / 2); }
        }

        public void Close()
        {
            if (handle != null) handle.Dispose();
            handle = null;
            more = false;
        }

        public void Dispose()
        {
            Close();
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>
    /// Reads folder trees on several threads at once. Folders are handed out last-in-first-out, so each
    /// thread mostly goes depth first, which keeps the queue small and the disk access local.
    /// </summary>
    sealed class ScanJob
    {
        struct Item
        {
            public Node Node;
            public string Path;
        }

        readonly BlockingCollection<Item> queue = new BlockingCollection<Item>(new ConcurrentStack<Item>());
        readonly int threads;
        int pending, running;
        volatile bool cancelled;

        public long FilesSeen, FoldersSeen, BytesSeen;
        public int Errors;
        public readonly DateTime Started = DateTime.Now;

        /// <summary>Raised once on a worker thread when every folder has been read or the job was cancelled.</summary>
        public event Action Finished;

        public ScanJob(int threads)
        {
            // Threads mostly wait for the disk, so more of them than cores keeps an SSD's queue full.
            this.threads = threads > 0 ? threads : Math.Max(8, Math.Min(Environment.ProcessorCount * 2, 32));
        }

        public bool Cancelled { get { return cancelled; } }
        public void Cancel() { cancelled = true; }

        public void Start(IList<Node> roots)
        {
            pending = roots.Count;
            foreach (Node root in roots) queue.Add(new Item { Node = root, Path = root.FullPath });
            if (pending == 0) queue.CompleteAdding();
            running = threads;
            for (int i = 0; i < threads; i++)
                new Thread(Work) { IsBackground = true, Name = "Disk usage scan", Priority = ThreadPriority.BelowNormal }.Start();
        }

        void Work()
        {
            using (var reader = new DirReader())
            {
                var folders = new List<Node>();
                foreach (Item item in queue.GetConsumingEnumerable())
                {
                    if (!cancelled)
                    {
                        try { Read(item, reader, folders); }
                        catch (Exception) { item.Node.Error = true; item.Node.Subfolders = new Node[0]; }
                    }
                    if (Interlocked.Decrement(ref pending) == 0) queue.CompleteAdding();
                }
            }
            if (Interlocked.Decrement(ref running) == 0 && Finished != null) Finished();
        }

        void Read(Item item, DirReader reader, List<Node> folders)
        {
            Node node = item.Node;
            if (!reader.Open(item.Path))
            {
                node.Error = true;
                Interlocked.Increment(ref Errors);
                node.Subfolders = new Node[0];
                return;
            }
            long size = 0, alloc = 0, newest = 0;
            int files = 0;
            folders.Clear();
            while (reader.Next())
            {
                if (reader.IsDirectory)
                {
                    // Junctions and symbolic links point elsewhere: list them, but never count their target twice.
                    var child = new Node(reader.Name, node, reader.IsReparse ? NodeKind.Link : NodeKind.Folder);
                    child.OwnWrite = reader.WriteTime;
                    if (child.Kind == NodeKind.Link) child.Subfolders = new Node[0];
                    folders.Add(child);
                }
                else
                {
                    size += reader.Size;
                    alloc += reader.Alloc;
                    if (reader.WriteTime > newest) newest = reader.WriteTime;
                    files++;
                }
            }
            reader.Close();
            node.OwnSize = size;
            node.OwnAlloc = alloc;
            node.OwnFiles = files;
            if (newest > node.OwnWrite) node.OwnWrite = newest;
            Node[] list = folders.ToArray();
            node.Subfolders = list;

            Interlocked.Add(ref FilesSeen, files);
            Interlocked.Add(ref FoldersSeen, list.Length);
            Interlocked.Add(ref BytesSeen, size);
            if (cancelled) return;
            int toRead = 0;
            foreach (Node child in list) if (child.Kind == NodeKind.Folder) toRead++;
            if (toRead == 0) return;
            Interlocked.Add(ref pending, toRead);
            string prefix = item.Path.EndsWith("\\", StringComparison.Ordinal) ? item.Path : item.Path + "\\";
            foreach (Node child in list)
                if (child.Kind == NodeKind.Folder) queue.Add(new Item { Node = child, Path = prefix + child.Name });
        }
    }

    static class Tree
    {
        /// <summary>
        /// Recomputes every folder's totals from its own files and its subfolders, without recursion,
        /// so very deep trees cannot overflow the stack. Safe to run while a scan is still filling the tree.
        /// </summary>
        public static void Aggregate(Node root)
        {
            var stack = new Stack<KeyValuePair<Node, bool>>();
            stack.Push(new KeyValuePair<Node, bool>(root, false));
            while (stack.Count > 0)
            {
                var top = stack.Pop();
                Node n = top.Key;
                Node[] subs = n.Subfolders;
                if (!top.Value)
                {
                    stack.Push(new KeyValuePair<Node, bool>(n, true));
                    if (subs != null) foreach (Node s in subs) stack.Push(new KeyValuePair<Node, bool>(s, false));
                    continue;
                }
                long size = n.OwnSize, alloc = n.OwnAlloc, files = n.OwnFiles, folders = 0, write = n.OwnWrite, errors = n.Error ? 1 : 0;
                bool incomplete = subs == null;
                if (subs != null)
                {
                    foreach (Node s in subs)
                    {
                        size += s.Size;
                        alloc += s.Alloc;
                        files += s.Files;
                        folders += s.Folders + 1;
                        if (s.LastWrite > write) write = s.LastWrite;
                        errors += s.Errors;
                        incomplete |= s.Incomplete;
                    }
                }
                n.Size = size;
                n.Alloc = alloc;
                n.Files = files;
                n.Folders = folders;
                n.LastWrite = write;
                n.Errors = errors;
                n.Incomplete = incomplete;
            }
        }

        /// <summary>Reads the files directly inside a folder, for showing them when it is expanded.</summary>
        public static Node[] ReadFiles(Node folder, DirReader reader)
        {
            var list = new List<Node>();
            Dictionary<string, Node> old = null;
            if (folder.FileList != null)
            {
                old = new Dictionary<string, Node>(StringComparer.OrdinalIgnoreCase);
                foreach (Node f in folder.FileList) old[f.Name] = f;
            }
            if (reader.Open(folder.FullPath))
            {
                while (reader.Next())
                {
                    if (reader.IsDirectory) continue;
                    string name = reader.Name;
                    Node file;
                    if (old == null || !old.TryGetValue(name, out file)) file = new Node(name, folder, NodeKind.File);
                    file.Size = reader.Size;
                    file.Alloc = reader.Alloc;
                    file.LastWrite = reader.WriteTime;
                    file.Files = 1;
                    list.Add(file);
                }
                reader.Close();
            }
            return list.ToArray();
        }

        /// <summary>Finds the node for a path inside the tree, or null.</summary>
        public static Node Find(Node root, string path)
        {
            string rootPath = root.FullPath.TrimEnd('\\');
            path = path.TrimEnd('\\');
            if (string.Equals(path, rootPath, StringComparison.OrdinalIgnoreCase)) return root;
            if (!path.StartsWith(rootPath + "\\", StringComparison.OrdinalIgnoreCase)) return null;
            Node n = root;
            foreach (string part in path.Substring(rootPath.Length + 1).Split('\\'))
            {
                Node next = null;
                Node[] subs = n.Subfolders;
                if (subs != null)
                    foreach (Node s in subs)
                        if (string.Equals(s.Name, part, StringComparison.OrdinalIgnoreCase)) { next = s; break; }
                if (next == null && n.FileList != null)
                    foreach (Node f in n.FileList)
                        if (string.Equals(f.Name, part, StringComparison.OrdinalIgnoreCase)) { next = f; break; }
                if (next == null) return null;
                n = next;
            }
            return n;
        }

        public static bool Exists(string path)
        {
            return Directory.Exists(Native.LongPath(path)) || File.Exists(Native.LongPath(path));
        }
    }
}
