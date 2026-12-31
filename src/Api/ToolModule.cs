using System;
using System.Collections.Generic;

namespace SimpleTools
{
    /// <summary>
    /// Base class for every tool. Declare actions and settings in the constructor; the platform
    /// provides the tray menu entries, shortcuts, settings page and storage for them.
    /// </summary>
    public abstract class ToolModule
    {
        readonly List<ModuleAction> actions = new List<ModuleAction>();
        readonly List<Setting> settings = new List<Setting>();

        /// <summary>Stable id used in the settings file: lowercase letters, digits and dashes.</summary>
        public abstract string Id { get; }
        public abstract string Name { get; }
        public abstract string Description { get; }
        public virtual bool EnabledByDefault { get { return true; } }

        /// <summary>
        /// Optional icon for the settings window: one character of the Segoe Fluent Icons / Segoe MDL2 Assets
        /// font, such as "\uE8B7" (folder). Null shows a generic app icon.
        /// </summary>
        public virtual string Glyph { get { return null; } }

        public IList<ModuleAction> Actions { get { return actions.AsReadOnly(); } }
        public IList<Setting> Settings { get { return settings.AsReadOnly(); } }

        /// <summary>Platform services. Available from Start() onwards, not in the constructor.</summary>
        public IModuleHost Host { get; internal set; }

        /// <summary>Called on the UI thread when the module is enabled, with settings already loaded.</summary>
        public virtual void Start() { }

        /// <summary>Called on the UI thread when disabled or on exit. Close windows and stop timers here.</summary>
        public virtual void Stop() { }

        protected ModuleAction AddAction(string id, string name, string defaultHotkey, Action run)
        {
            var action = new ModuleAction(this, id, name, Hotkey.Parse(defaultHotkey), run);
            actions.Add(action);
            return action;
        }

        protected T AddSetting<T>(T setting) where T : Setting
        {
            settings.Add(setting);
            return setting;
        }
    }

    /// <summary>Something the user can trigger from the tray menu or with a shortcut.</summary>
    public sealed class ModuleAction
    {
        internal readonly ToolModule Module;
        internal readonly Action Run;

        internal ModuleAction(ToolModule module, string id, string name, Hotkey defaultHotkey, Action run)
        {
            Module = module;
            Id = id;
            Name = name;
            DefaultHotkey = Hotkey = defaultHotkey;
            Run = run;
        }

        public string Id { get; private set; }
        public string Name { get; private set; }
        public Hotkey DefaultHotkey { get; private set; }
        public Hotkey Hotkey { get; internal set; }

        /// <summary>Why the shortcut does not work, or null.</summary>
        internal string HotkeyError;
        internal string FullId { get { return Module.Id + "." + Id; } }
    }

    /// <summary>Services the platform offers to modules.</summary>
    public interface IModuleHost
    {
        void Log(string message);
        void Notify(string title, string text);

        /// <summary>A private folder for the module's own files, created on demand.</summary>
        string GetDataFolder();

        /// <summary>
        /// Restarts the platform elevated and then runs the action, if one is given.
        /// Returns false if the user cancelled the prompt.
        /// </summary>
        bool RestartAsAdministrator(ModuleAction thenRun);
    }
}
