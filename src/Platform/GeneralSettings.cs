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
            "Start in the tray when you sign in.", true);
        public readonly BoolSetting Notifications = new BoolSetting("notifications", "Show notifications",
            "For example when a shortcut is already taken or an update is installed.", true);
        public readonly ChoiceSetting TrayClick;
        public readonly BoolSetting AutoUpdate = new BoolSetting("autoUpdate", "Update automatically",
            "Check once a day and install new versions in the background.", true);
        public readonly TextSetting UpdateRepository = new TextSetting("updateRepository", "Update source",
            "GitHub repository to get releases from, as owner/name. Empty turns updates off.", DefaultUpdateRepository);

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
                "What a left click on the tray icon does.", initial, options);
        }

        public IEnumerable<Setting> All
        {
            get { return new Setting[] { RunAtStartup, Notifications, TrayClick, AutoUpdate, UpdateRepository }; }
        }
    }
}
