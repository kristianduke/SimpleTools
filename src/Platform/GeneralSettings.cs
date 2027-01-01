using System.Collections.Generic;
using System.Linq;

namespace SimpleTools
{
    class GeneralSettings
    {
        /// <summary>Set this to "owner/name" before publishing, so users get updates without configuring anything.</summary>
        const string DefaultUpdateRepository = "kristianduke/SimpleTools";
        public const string OpenSettings = "settings";

        public readonly BoolSetting RunAtStartup = new BoolSetting("runAtStartup", "Start with Windows",
            "", true);
        public readonly BoolSetting Notifications = new BoolSetting("notifications", "Show notifications",
            "", true);
        public readonly ChoiceSetting TrayClick;
        public readonly ChoiceSetting Style = new ChoiceSetting("style", "Window style",
            "", "system", new[]
            {
                new KeyValuePair<string, string>("system", "Follow Windows"),
                new KeyValuePair<string, string>("win11", "Windows 11"),
                new KeyValuePair<string, string>("win10", "Windows 10")
            });
        public readonly BoolSetting AutoUpdate = new BoolSetting("autoUpdate", "Update automatically",
            "Checks once a day", true);
        public readonly TextSetting UpdateRepository = new TextSetting("updateRepository", "Update source",
            "GitHub owner/name, empty for none", DefaultUpdateRepository);

        public GeneralSettings(IEnumerable<ToolModule> modules)
        {
            var options = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>(OpenSettings, "Open settings")
            };
            options.AddRange(modules.SelectMany(m => m.Actions)
                                    .Select(a => new KeyValuePair<string, string>(a.FullId, a.Name)));
            string initial = options.Any(o => o.Key == "task-manager.open") ? "task-manager.open" : OpenSettings;
            TrayClick = new ChoiceSetting("trayClick", "Tray icon click",
                "", initial, options);
        }

        public IEnumerable<Setting> All
        {
            get { return new Setting[] { RunAtStartup, Notifications, Style, TrayClick, AutoUpdate, UpdateRepository }; }
        }
    }
}
