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
        {
            if (!first) { MessageBox.Show("biubiu GPN 已经打开了。", "biubiu GPN"); return; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
