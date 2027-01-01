using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace SimpleTools.SpeedTest
{
    class SpeedTestModule : ToolModule
    {
        internal readonly ChoiceSetting Provider, Unit, Length;
        internal readonly BoolSetting MLabConsent;
        SpeedTestForm form;

        public override string Id { get { return "speed-test"; } }
        public override string Name { get { return "Speed Test"; } }
        public override string Glyph { get { return "\uEC4A"; } } // speedometer
        public override string Description
        {
            get { return "Measures download, upload and ping"; }
        }

        public SpeedTestModule()
        {
            AddAction("open", "Speed Test", "Ctrl+Alt+N", delegate { Show(); });
            AddAction("run", "Run speed test", "", delegate { Show(); form.StartTest(); });
            Provider = AddSetting(new ChoiceSetting("provider", "Service",
                "", "cloudflare", new[]
                {
                    Option("cloudflare", "Cloudflare"),
                    Option("mlab", "M-Lab (used by Google)")
                }));
            Length = AddSetting(new ChoiceSetting("length", "Test length",
                "A full test can use over 1 GB", "full", new[]
                {
                    Option("quick", "Quick"),
                    Option("full", "Full")
                }));
            Unit = AddSetting(new ChoiceSetting("unit", "Speed unit",
                "", "mbps", new[]
                {
                    Option("mbps", "Mbps"),
                    Option("mbytes", "MB/s")
                }));
            MLabConsent = AddSetting(new BoolSetting("mlab-consent", "Allow M-Lab tests",
                "Permanently publishes your results and IP address", false));
        }

        static KeyValuePair<string, string> Option(string value, string text) { return new KeyValuePair<string, string>(value, text); }

        internal SpeedProvider CreateProvider()
        {
            return Provider.Value == "mlab" ? (SpeedProvider)new MLabProvider() : new CloudflareProvider();
        }

        public override void Stop()
        {
            if (form != null) form.Close();
        }

        void Show()
        {
            if (form == null)
            {
                form = new SpeedTestForm(this);
                form.FormClosed += delegate { form = null; };
            }
            form.Show();
            if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
            form.Activate();
        }
    }
}
