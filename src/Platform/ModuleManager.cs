using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace SimpleTools
{
    /// <summary>Finds modules, binds their settings and switches them on and off.</summary>
    class ModuleManager : IDisposable
    {
        readonly TrayApp app;
        readonly SettingsStore store;
        readonly HotkeyManager hotkeys;
        readonly List<ToolModule> modules = new List<ToolModule>();
        readonly HashSet<ToolModule> running = new HashSet<ToolModule>();

        /// <summary>Problems to show on the settings page, for modules that could not be loaded or started.</summary>
        public readonly List<string> Errors = new List<string>();
        public event Action HotkeysChanged;

        public ModuleManager(TrayApp app, SettingsStore store)
        {
            this.app = app;
            this.store = store;
            hotkeys = new HotkeyManager(Run);
            AddModules(Assembly.GetExecutingAssembly(), "built-in modules");
            LoadExternal(Path.Combine(Application.StartupPath, "modules"));
            foreach (ToolModule module in modules)
            {
                store.Bind(module.Settings, "modules", module.Id, "settings");
                Dictionary<string, object> keys = store.Section("modules", module.Id, "hotkeys");
                foreach (ModuleAction action in module.Actions)
                {
                    object text;
                    if (keys.TryGetValue(action.Id, out text) && text is string) action.Hotkey = Hotkey.Parse((string)text);
                }
            }
        }

        public IList<ToolModule> Modules { get { return modules; } }

        /// <summary>modules\Name\Name.dll; other DLLs in that folder are treated as its dependencies.</summary>
        void LoadExternal(string folder)
        {
            if (!Directory.Exists(folder)) return;
            foreach (string dir in Directory.GetDirectories(folder))
            {
                string name = Path.GetFileName(dir);
                string dll = Path.Combine(dir, name + ".dll");
                if (!File.Exists(dll)) { Fail("Module folder \"" + name + "\" has no " + name + ".dll", null); continue; }
                try { AddModules(Assembly.LoadFrom(dll), name); }
                catch (Exception ex) { Fail("Could not load module \"" + name + "\"", ex); }
            }
        }

        void AddModules(Assembly assembly, string source)
        {
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { throw ex.LoaderExceptions.FirstOrDefault() ?? ex; }
            foreach (Type type in types.Where(t => !t.IsAbstract && typeof(ToolModule).IsAssignableFrom(t)))
            {
                try
                {
                    var module = (ToolModule)Activator.CreateInstance(type, true);
                    if (!Regex.IsMatch(module.Id ?? "", "^[a-z0-9-]+$")) throw new InvalidDataException("invalid id \"" + module.Id + "\"");
                    if (modules.Any(m => m.Id == module.Id)) throw new InvalidDataException("the id \"" + module.Id + "\" is already in use");
                    module.Host = new Host(app, module);
                    modules.Add(module);
                }
                catch (Exception ex) { Fail("Could not load " + type.Name + " from " + source, ex); }
            }
        }

        void Fail(string message, Exception ex)
        {
            if (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
            Errors.Add(ex == null ? message : message + ": " + ex.Message);
            Log.Write(ex == null ? message : message + ": " + ex);
        }

        public void StartEnabled()
        {
            foreach (ToolModule module in modules) if (IsEnabled(module)) Start(module);
            RegisterHotkeys();
        }

        public bool IsEnabled(ToolModule module)
        {
            object value;
            return store.Section("modules", module.Id).TryGetValue("enabled", out value) && value is bool
                ? (bool)value : module.EnabledByDefault;
        }

        public bool IsRunning(ToolModule module) { return running.Contains(module); }

        /// <summary>Returns false if the module failed to start.</summary>
        public bool SetEnabled(ToolModule module, bool enabled)
        {
            store.Section("modules", module.Id)["enabled"] = enabled;
            store.Save();
            if (enabled && !IsRunning(module)) Start(module);
            else if (!enabled && IsRunning(module)) Stop(module);
            RegisterHotkeys();
            return IsRunning(module) == enabled;
        }

        void Start(ToolModule module)
        {
            try { module.Start(); running.Add(module); }
            catch (Exception ex) { Fail("Could not start " + module.Name, ex); }
        }

        void Stop(ToolModule module)
        {
            running.Remove(module);
            try { module.Stop(); }
            catch (Exception ex) { Log.Write("Error while stopping " + module.Name + ": " + ex); }
        }

        public void SetHotkey(ModuleAction action, Hotkey hotkey)
        {
            action.Hotkey = hotkey;
            store.Section("modules", action.Module.Id, "hotkeys")[action.Id] = hotkey.ToString();
            store.Save();
            RegisterHotkeys();
        }

        /// <summary>Lets the shortcut editor see keys that are currently registered.</summary>
        public void SuspendHotkeys() { hotkeys.Clear(); }

        public void RegisterHotkeys()
        {
            foreach (ModuleAction action in modules.SelectMany(m => m.Actions)) action.HotkeyError = null;
            hotkeys.Register(modules.Where(IsRunning).SelectMany(m => m.Actions));
            if (HotkeysChanged != null) HotkeysChanged();
        }

        public ModuleAction Find(string fullId)
        {
            return modules.Where(IsRunning).SelectMany(m => m.Actions).FirstOrDefault(a => a.FullId == fullId);
        }

        public void Run(ModuleAction action)
        {
            try { action.Run(); }
            catch (Exception ex)
            {
                Log.Write(action.FullId + " failed: " + ex);
                app.Notify(action.Module.Name, "\"" + action.Name + "\" failed: " + ex.Message);
            }
        }

        public void Dispose()
        {
            hotkeys.Dispose();
            foreach (ToolModule module in running.ToList()) Stop(module);
        }

        class Host : IModuleHost
        {
            readonly TrayApp app;
            readonly ToolModule module;

            public Host(TrayApp app, ToolModule module)
            {
                this.app = app;
                this.module = module;
            }

            public void Log(string message) { SimpleTools.Log.Write("[" + module.Id + "] " + message); }
            public void Notify(string title, string text) { app.Notify(title, text); }

            public string GetDataFolder()
            {
                return Directory.CreateDirectory(Path.Combine(Profile.Folder, "modules", module.Id)).FullName;
            }

            public bool RestartAsAdministrator(ModuleAction thenRun)
            {
                return app.Restart(true, thenRun == null ? null : thenRun.FullId);
            }
        }
    }
}
