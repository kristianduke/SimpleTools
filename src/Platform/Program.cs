using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;

namespace SimpleTools
{
    static class Program
    {
        /// <summary>
        /// --background      start in the tray without opening the settings window
        /// --run module.id   run an action after starting
        /// --data folder     use a separate profile (settings, startup entry and running instance)
        /// --exit            close the running instance; the exit code is 1 if that failed (used by setup)
        /// --wait-pid n      used on restart: wait for the previous process to exit first
        /// </summary>
        [STAThread]
        static int Main(string[] args)
        {
            int previous;
            if (int.TryParse(GetOption(args, "--wait-pid"), out previous)) WaitForExit(previous);
            Profile.Init(GetOption(args, "--data"));
            bool exit = Array.IndexOf(args, "--exit") >= 0;

            bool first;
            Mutex mutex;
            EventWaitHandle showSettings, exitRequest;
            try
            {
                mutex = new Mutex(false, "Local\\" + Profile.InstanceName, out first);
                showSettings = CreateSignal("Show");
                exitRequest = CreateSignal("Exit");
            }
            catch (UnauthorizedAccessException)
            {
                return exit ? 1 : 0; // already running as administrator, which we cannot signal
            }

            using (mutex)
            using (showSettings)
            using (exitRequest)
            {
                bool background = Array.IndexOf(args, "--background") >= 0;
                if (exit)
                {
                    if (first) return 0;
                    exitRequest.Set();
                    mutex.Dispose();
                    return WaitUntilClosed() ? 0 : 1;
                }
                if (!first)
                {
                    if (background) return 0;
                    PlatformNative.AllowSetForegroundWindow(PlatformNative.ASFW_ANY);
                    showSettings.Set();
                    return 0;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
                {
                    Log.Write("Unhandled error: " + e.Exception);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                {
                    Log.Write("Fatal error: " + e.ExceptionObject);
                };
                using (var app = new TrayApp(showSettings, exitRequest, !background, GetOption(args, "--run")))
                    Application.Run(app);
                return 0;
            }
        }

        static EventWaitHandle CreateSignal(string name)
        {
            return new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + Profile.InstanceName + "." + name);
        }

        static bool WaitUntilClosed()
        {
            for (int i = 0; i < 100; i++)
            {
                Mutex running;
                if (!Mutex.TryOpenExisting("Local\\" + Profile.InstanceName, out running)) return true;
                running.Dispose();
                Thread.Sleep(100);
            }
            return false;
        }

        static string GetOption(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        static void WaitForExit(int pid)
        {
            try { using (Process p = Process.GetProcessById(pid)) p.WaitForExit(10000); }
            catch (ArgumentException) { } // already gone
            catch (System.ComponentModel.Win32Exception) { }
        }
    }
}
