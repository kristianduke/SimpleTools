using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SimpleTools
{
    /// <summary>The per-user startup entry, also visible in Windows' own Startup apps list.</summary>
    static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        /// <summary>Also corrects the path after the program was moved.</summary>
        public static void Apply(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    string command = "\"" + Application.ExecutablePath + "\" --background" + Profile.Arguments;
                    if (!enabled) key.DeleteValue(Profile.InstanceName, false);
                    else if (!command.Equals(key.GetValue(Profile.InstanceName))) key.SetValue(Profile.InstanceName, command);
                }
            }
            catch (UnauthorizedAccessException ex) { Log.Write("Could not change the startup entry: " + ex.Message); }
            catch (System.Security.SecurityException ex) { Log.Write("Could not change the startup entry: " + ex.Message); }
        }
    }
}
