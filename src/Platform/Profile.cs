using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SimpleTools
{
    /// <summary>Where this instance keeps its data, and the names that keep instances apart.</summary>
    static class Profile
    {
        public static string Folder { get; private set; }
        public static string InstanceName { get; private set; }
        /// <summary>Command-line arguments needed to start this same profile again.</summary>
        public static string Arguments { get; private set; }

        public static void Init(string customFolder)
        {
            InstanceName = "SimpleTools";
            Arguments = "";
            if (customFolder == null)
            {
                Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimpleTools");
            }
            else
            {
                Folder = Path.GetFullPath(customFolder).TrimEnd('\\', '/');
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(Folder.ToUpperInvariant()));
                    InstanceName += "-" + BitConverter.ToString(hash, 0, 4).Replace("-", "");
                }
                Arguments = " --data \"" + Folder + "\"";
            }
            Directory.CreateDirectory(Folder);
        }
    }

    static class Log
    {
        const long MaxSize = 512 * 1024;
        static readonly object Gate = new object();

        public static string FilePath { get { return Path.Combine(Profile.Folder, "log.txt"); } }

        public static void Write(string message)
        {
            lock (Gate)
            {
                try
                {
                    var file = new FileInfo(FilePath);
                    if (file.Exists && file.Length > MaxSize) file.Delete();
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss  ") + message + Environment.NewLine);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
