using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

using SimpleTools.Ui;

namespace SimpleTools.DiskUsage
{
    enum SizeUnit { Auto, Bytes, KB, MB, GB, TB }

    /// <summary>What the percentages, bars and default sort are based on.</summary>
    enum Basis { Size, Allocated, Files }

    static class Format
    {
        /// <summary>Between the parts of a status line or subtitle.</summary>
        public const string Sep = "   |   ";

        static readonly string[] Names = { "", "bytes", "KB", "MB", "GB", "TB" };

        public static string Size(long bytes, SizeUnit unit)
        {
            if (unit == SizeUnit.Auto)
            {
                if (bytes < 1024) return bytes.ToString("N0") + (bytes == 1 ? " byte" : " bytes");
                double v = bytes;
                int i = 1;
                while (v >= 1024 && i < 5) { v /= 1024; i++; }
                return v.ToString("0.0") + " " + Names[i];
            }
            if (unit == SizeUnit.Bytes) return bytes.ToString("N0");
            double value = bytes / Math.Pow(1024, (int)unit - 1);
            return value.ToString(value >= 100 ? "N0" : "N1") + " " + Names[(int)unit];
        }

        public static string Count(long n) { return n.ToString("N0"); }

        public static string Date(long fileTime)
        {
            if (fileTime <= 0) return "";
            try { return DateTime.FromFileTime(fileTime).ToString("d", CultureInfo.CurrentCulture); }
            catch (ArgumentOutOfRangeException) { return ""; }
        }

        public static string Percent(double fraction)
        {
            return (fraction * 100).ToString(fraction >= 0.995 ? "0" : "0.0") + "%";
        }
    }

    /// <summary>Small shell icons, by file extension, so drawing a row never touches the disk.</summary>
    static class Icons
    {
        static readonly Dictionary<string, Bitmap> Cache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);

        public static Bitmap For(Node node)
        {
            switch (node.Kind)
            {
                case NodeKind.Root:
                    string path = node.FullPath;
                    if (path.Length <= 3) return Get("drive:" + path, path, 0, false);
                    return Get(node.Expanded ? "folder-open" : "folder", "folder", Native.FILE_ATTRIBUTE_DIRECTORY, node.Expanded);
                case NodeKind.Folder:
                case NodeKind.Link:
                    return Get(node.Expanded ? "folder-open" : "folder", "folder", Native.FILE_ATTRIBUTE_DIRECTORY, node.Expanded);
                default:
                    string ext = Path.GetExtension(node.Name);
                    if (string.IsNullOrEmpty(ext)) ext = ".";
                    return Get("ext:" + ext, "file" + ext, 0x80, false);
            }
        }

        static Bitmap Get(string key, string name, int attributes, bool open)
        {
            Bitmap bmp;
            if (Cache.TryGetValue(key, out bmp)) return bmp;
            var info = new Native.SHFILEINFO();
            uint flags = Native.SHGFI_ICON | Native.SHGFI_SMALLICON | (open ? Native.SHGFI_OPENICON : 0);
            if (!key.StartsWith("drive:", StringComparison.Ordinal)) flags |= Native.SHGFI_USEFILEATTRIBUTES;
            Native.SHGetFileInfo(name, attributes, ref info, Marshal.SizeOf(info), flags);
            if (info.hIcon != IntPtr.Zero)
            {
                try { using (Icon icon = Icon.FromHandle(info.hIcon)) bmp = icon.ToBitmap(); }
                finally { Native.DestroyIcon(info.hIcon); }
            }
            return Cache[key] = bmp;
        }
    }
}
