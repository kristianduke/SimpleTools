using System.Windows.Forms;

namespace SimpleTools.TaskManager
{
    class TaskManagerModule : ToolModule
    {
        internal readonly BoolSetting AlwaysOnTop;
        internal readonly BoolSetting ConfirmEnd;
        internal readonly NumberSetting RefreshSeconds;
        internal readonly ModuleAction Open;
        TaskManagerForm form;

        public override string Id { get { return "task-manager"; } }
        public override string Name { get { return "Task Manager"; } }
        public override string Description { get { return "Lists only apps with open windows and ends them."; } }

        public TaskManagerModule()
        {
            Open = AddAction("open", "Task Manager", "Ctrl+Alt+T", Toggle);
            AlwaysOnTop = AddSetting(new BoolSetting("alwaysOnTop", "Always on top",
                "Keep the task manager above other windows.", false));
            ConfirmEnd = AddSetting(new BoolSetting("confirmEnd", "Ask before ending a task",
                "Ending a task discards unsaved work in that app.", false));
            RefreshSeconds = AddSetting(new NumberSetting("refreshSeconds", "Refresh interval",
                "Seconds between updates of the list.", 1, 1, 60));
        }

        public override void Stop()
        {
            if (form != null) form.Close();
        }

        /// <summary>Opens the window or brings it to the front; closes it if it is already in front.</summary>
        void Toggle()
        {
            if (form != null && Form.ActiveForm == form) { form.Close(); return; }
            if (form == null)
            {
                form = new TaskManagerForm(this);
                form.FormClosed += delegate { form = null; };
            }
            form.Show();
            if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
            form.Activate();
        }
    }
}
