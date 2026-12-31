using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SimpleTools
{
    /// <summary>
    /// Installs the latest GitHub release over the running program. Windows allows renaming a
    /// running exe, so no separate installer is needed: the new version is used on next start.
    /// </summary>
    class Updater
    {
        const string AssetName = "SimpleTools.exe";
        // Written by setup; the id is AppId in installer\SimpleTools.iss.
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{7B0B6E0C-5C0E-4B57-9C39-2E6B1D0E4A71}_is1";
        readonly string exe = Application.ExecutablePath;
        readonly string api;
        bool busy;

        /// <param name="api">GitHub API address; a different one is only needed for GitHub Enterprise.</param>
        public Updater(string api)
        {
            this.api = (api ?? "https://api.github.com").TrimEnd('/');
        }

        public static Version Current { get { return Normalize(Assembly.GetExecutingAssembly().GetName().Version); } }

        /// <summary>The version that is installed but not running yet, or null.</summary>
        public Version Installed { get; private set; }

        /// <summary>Removes what the previous update left behind.</summary>
        public void CleanUp()
        {
            foreach (string file in new[] { exe + ".old", exe + ".new" })
            {
                try { File.Delete(file); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        /// <summary>Keeps the version in Windows' list of installed apps right after an update.</summary>
        public void UpdateInstalledVersion()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(UninstallKey, true))
                {
                    if (key == null) return;
                    string folder = (key.GetValue("InstallLocation") as string ?? "").TrimEnd('\\');
                    if (!folder.Equals(Application.StartupPath, StringComparison.OrdinalIgnoreCase)) return; // another copy
                    if (!Current.ToString().Equals(key.GetValue("DisplayVersion"))) key.SetValue("DisplayVersion", Current.ToString());
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
        }

        /// <summary>Installs a newer version if there is one. Returns a status text; throws UpdateException.</summary>
        public async Task<string> UpdateAsync(string repository)
        {
            if (Installed != null) return "Version " + Installed + " is ready. Restart to use it.";
            if (string.IsNullOrWhiteSpace(repository)) return "No update source is set.";
            if (busy) return "Already checking for updates.";
            busy = true;
            try
            {
                Version version = await Task.Run(() => DownloadAndInstall(repository.Trim()));
                if (version == null) return "You have the latest version.";
                Installed = version;
                Log.Write("Installed version " + version);
                return "Version " + version + " is ready. Restart to use it.";
            }
            catch (WebException ex)
            {
                var response = ex.Response as HttpWebResponse;
                bool missing = response != null && response.StatusCode == HttpStatusCode.NotFound;
                throw new UpdateException(missing ? "No releases found at " + repository + "." : "Could not download: " + ex.Message, ex);
            }
            catch (UnauthorizedAccessException ex) { throw new UpdateException("The program folder is not writable.", ex); }
            catch (IOException ex) { throw new UpdateException("Could not install: " + ex.Message, ex); }
            finally { busy = false; }
        }

        Version DownloadAndInstall(string repository)
        {
            if (!Regex.IsMatch(repository, @"^[\w.-]+/[\w.-]+$")) throw new UpdateException("The update source must look like owner/name.");

            Dictionary<string, object> release;
            using (WebClient web = CreateClient())
            {
                string json = web.DownloadString(RequireSecure(api + "/repos/" + repository + "/releases/latest"));
                try { release = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as Dictionary<string, object>; }
                catch (ArgumentException ex) { throw new UpdateException("The update source sent an unreadable answer.", ex); }
            }
            Version version;
            if (!Version.TryParse((Text(release, "tag_name") ?? "").TrimStart('v', 'V'), out version))
                throw new UpdateException("The latest release has no version number as its tag.");
            version = Normalize(version);
            if (version <= Current) return null;

            object assets;
            release.TryGetValue("assets", out assets);
            Dictionary<string, object> asset = (assets as object[] ?? new object[0]).OfType<Dictionary<string, object>>()
                .FirstOrDefault(a => AssetName.Equals(Text(a, "name"), StringComparison.OrdinalIgnoreCase));
            if (asset == null) throw new UpdateException("Release " + version + " has no " + AssetName + ".");
            string digest = Text(asset, "digest") ?? "";
            if (!digest.StartsWith("sha256:")) throw new UpdateException("Release " + version + " has no checksum.");

            string download = exe + ".new";
            try
            {
                using (WebClient web = CreateClient()) web.DownloadFile(RequireSecure(Text(asset, "browser_download_url")), download);
                Verify(download, digest.Substring("sha256:".Length), version);
                Swap(download);
            }
            catch
            {
                File.Delete(download);
                throw;
            }
            return version;
        }

        static void Verify(string file, string expectedHash, Version version)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(file))
            {
                string actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
                if (!actual.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                    throw new UpdateException("The download is damaged: its checksum does not match.");
            }
            AssemblyName name;
            try { name = AssemblyName.GetAssemblyName(file); }
            catch (BadImageFormatException ex) { throw new UpdateException("The download is not a valid program.", ex); }
            // A build whose version was not raised would otherwise be reinstalled every day.
            if (name.Name != Assembly.GetExecutingAssembly().GetName().Name || Normalize(name.Version) != version)
                throw new UpdateException("The program in release " + version + " is actually " + name.Name + " " + Normalize(name.Version) + ".");
        }

        void Swap(string download)
        {
            string old = exe + ".old";
            File.Delete(old);
            File.Move(exe, old);
            try { File.Move(download, exe); }
            catch
            {
                File.Move(old, exe);
                throw;
            }
        }

        static WebClient CreateClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var web = new WebClient();
            web.Headers[HttpRequestHeader.UserAgent] = "SimpleTools"; // GitHub rejects requests without one
            return web;
        }

        static Uri RequireSecure(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || !(uri.Scheme == Uri.UriSchemeHttps || uri.IsLoopback))
                throw new UpdateException("The update source is not a secure address.");
            return uri;
        }

        static string Text(Dictionary<string, object> data, string key)
        {
            object value;
            return data != null && data.TryGetValue(key, out value) ? value as string : null;
        }

        static Version Normalize(Version v) { return new Version(v.Major, v.Minor, Math.Max(v.Build, 0)); }
    }

    class UpdateException : Exception
    {
        public UpdateException(string message, Exception inner = null) : base(message, inner) { }
    }
}
