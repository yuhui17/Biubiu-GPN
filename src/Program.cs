using System;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("biubiu GPN")]
[assembly: AssemblyVersion("2.0.0.0")]

static class Program
{
    [STAThread]
    static void Main()
    {
        bool first;
        string id = "biubiu_gpn_" + AppDomain.CurrentDomain.BaseDirectory.ToLowerInvariant().GetHashCode();
        using (new Mutex(true, id, out first))
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, id + "_show"))
        {
            // Already open, maybe hidden in the tray: ask that one to show its window.
            if (!first) { show.Set(); return; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var form = new MainForm();
            ThreadPool.RegisterWaitForSingleObject(show, delegate
            {
                try { form.BeginInvoke((Action)form.ShowWindow); } catch (InvalidOperationException) { }
            }, null, Timeout.Infinite, false);
            Application.Run(form);
        }
    }
}
