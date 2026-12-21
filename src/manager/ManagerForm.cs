using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

[assembly: AssemblyTitle("biubiu GPN 管理")]
[assembly: AssemblyVersion("1.0.0.0")]

// The owner's tool: who may use the server, who is using it, and the files to send. Never give this exe to anyone.
class ManagerForm : Form
{
    static readonly Color Green = Color.FromArgb(22, 135, 70), Red = Color.FromArgb(190, 45, 45),
        Ink = Color.FromArgb(0x19, 0x19, 0x19), Gray = Color.FromArgb(0x66, 0x66, 0x66);

    readonly TextBox name = new TextBox();
    readonly Button add = new Button(), refresh = new Button(), again = new Button(), remove = new Button(), delete = new Button(), folder = new Button();
    readonly ListView list = new ListView();
    readonly Label status = new Label();
    readonly Timer timer = new Timer();
    bool busy;

    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new ManagerForm());
    }

    public ManagerForm()
    {
        Font = new Font("Microsoft YaHei UI", 9f);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(760, 440);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.White;
        ForeColor = Ink;
        Text = "biubiu GPN 管理";
        try { Text += " · " + Config.Load().Name; } catch (Exception) { } // the first refresh shows what is wrong
        using (Stream ico = Core.Resource("app.ico")) Icon = new Icon(ico);

        var ask = new Label { Text = "朋友的名字" };
        ask.SetBounds(20, 21, 80, 22);
        name.SetBounds(104, 18, 220, 26);
        name.MaxLength = 30;
        add.SetBounds(336, 14, 130, 34);
        add.Text = "加人并打包";
        add.FlatStyle = FlatStyle.Flat;
        add.FlatAppearance.BorderSize = 0;
        add.BackColor = Green;
        add.ForeColor = Color.White;
        add.Click += delegate { AddPerson(name.Text.Trim()); };
        AcceptButton = add;
        refresh.SetBounds(650, 16, 90, 30);
        refresh.Text = "刷新";
        refresh.Click += delegate { Reload(null); };

        list.SetBounds(20, 62, 720, 290);
        list.View = View.Details;
        list.FullRowSelect = true;
        list.MultiSelect = false;
        list.HideSelection = false;
        list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        float k;
        using (Graphics g = CreateGraphics()) k = g.DpiX / 96f;
        string[] titles = { "名字", "现在", "最近一次连接", "7 天内用了", "来源 IP", "注意" };
        int[] widths = { 140, 130, 110, 80, 70, 165 };
        for (int i = 0; i < titles.Length; i++) list.Columns.Add(titles[i], (int)(widths[i] * k));
        list.SelectedIndexChanged += delegate { ShowButtons(); };

        again.SetBounds(20, 364, 110, 30);
        again.Text = "重新打包";
        again.Click += delegate { AddPerson(Selected.Name); };
        remove.SetBounds(138, 364, 110, 30);
        remove.Text = "停用";
        remove.Click += delegate { RemovePerson(Selected.Name); };
        delete.SetBounds(256, 364, 110, 30);
        delete.Text = "删除";
        delete.Click += delegate { DeletePerson(Selected); };
        folder.SetBounds(374, 364, 110, 30);
        folder.Text = "打开文件夹";
        folder.Click += delegate { OpenFolder(Selected == null ? null : Selected.Name); };
        foreach (Button b in new[] { refresh, again, remove, delete, folder }) b.FlatStyle = FlatStyle.System;
        status.SetBounds(20, 406, 720, 22);
        Controls.AddRange(new Control[] { ask, name, add, refresh, list, again, remove, delete, folder, status });

        ShowButtons();
        Shown += delegate { Reload(null); timer.Start(); };
        timer.Interval = 60000;
        timer.Tick += delegate { if (!busy && WindowState != FormWindowState.Minimized) Reload(null); };
        FormClosed += delegate { timer.Stop(); };
    }

    Person Selected { get { return list.SelectedItems.Count == 0 ? null : (Person)list.SelectedItems[0].Tag; } }

    void ShowButtons()
    {
        Person p = Selected;
        add.Enabled = refresh.Enabled = !busy;
        again.Enabled = remove.Enabled = !busy && p != null && !p.IsMe && !p.Removed && p.Name != "?";
        delete.Enabled = !busy && p != null && !p.IsMe && p.Name != "?";
    }

    void Status(string text, Color color) { status.Text = text; status.ForeColor = color; }

    // Runs a job away from the window, one at a time.
    void Work(string text, Func<Action> job)
    {
        if (busy) return;
        busy = true;
        ShowButtons();
        Status(text, Gray);
        ThreadPool.QueueUserWorkItem(delegate
        {
            Action done;
            try { done = job(); }
            catch (Exception e) { done = delegate { Status(e.Message, Red); }; }
            try { BeginInvoke((Action)delegate { busy = false; done(); ShowButtons(); }); }
            catch (InvalidOperationException) { } // the window was closed
        });
    }

    bool Ask(string text)
    {
        return (bool)Invoke((Func<bool>)delegate
        {
            return MessageBox.Show(this, text, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        });
    }

    static string Interrupts(Usage u)
    {
        return u.Online == 0 ? "" : "现在有 " + u.Online + " 个人在线（" + string.Join("、", u.People.Where(p => p.Connections > 0).Select(p => p.IsMe ? "你自己" : p.Name)) +
            "），继续会让他们断线几秒，游戏可能要重新登录。\n\n";
    }

    void Reload(string message)
    {
        Work("正在读取…", delegate { Usage u = Server.GetUsage(); return delegate { ShowUsage(u, message); }; });
    }

    void ShowUsage(Usage u, string message)
    {
        string keep = Selected == null ? null : Selected.Name;
        list.BeginUpdate();
        list.Items.Clear();
        foreach (Person p in u.People)
        {
            var item = new ListViewItem(p.IsMe ? "me（你自己）" : p.Name == "?" ? "（认不出）" : p.Removed ? p.Name + "（已停用）" : p.Name) { Tag = p, UseItemStyleForSubItems = false };
            bool on = p.Connections > 0;
            item.ForeColor = p.Removed ? Gray : Ink;
            item.SubItems.Add(!u.OnlineKnown ? "不知道" : on ? "● 在线，" + p.Connections + " 条" : "离线", on ? Green : Gray, list.BackColor, list.Font);
            item.SubItems.Add(p.Last == null ? "没用过" : p.Last.Value.ToString("MM-dd HH:mm"), item.ForeColor, list.BackColor, list.Font);
            item.SubItems.Add(p.Days + " 天", item.ForeColor, list.BackColor, list.Font);
            item.SubItems.Add(p.Ips + " 个", item.ForeColor, list.BackColor, list.Font);
            item.SubItems.Add(p.Shared ? "▲ 可能分享给别人了" : "", Red, list.BackColor, list.Font);
            list.Items.Add(item);
            if (p.Name == keep) item.Selected = true;
        }
        list.EndUpdate();
        Status(message ?? DateTime.Now.ToString("HH:mm:ss") + " 更新，每分钟自动刷新。" + u.Online + " 个人在线。", message == null ? Gray : Green);
    }

    void AddPerson(string who)
    {
        if (who == "" || who == "me" || who.StartsWith(".") || who.EndsWith(".") || who.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || who.IndexOfAny("[]".ToCharArray()) >= 0)
        {
            Status(who == "" ? "请先输入朋友的名字。" : "名字不能是 me，不能有 [ ] \\ / : * ? \" < > |，也不能以点开头或结尾。", Red);
            name.Focus();
            return;
        }
        Work("正在为 " + who + " 打包…", delegate
        {
            Package.CheckApp();
            Usage u = Server.GetUsage();
            Person old = u.Find(who);
            if (old != null && old.Name != who) throw new Exception("已经有 " + old.Name + " 了，只差大小写，请换一个名字。");
            // sing-box restarts only when the spare accounts have run out.
            if (old == null && u.Spare == 0 && u.Online > 0 && !Ask(Interrupts(u) + "现在就加 " + who + " 吗？")) return delegate { ShowUsage(u, null); };
            string zip = Package.Make(who, Server.Add(who));
            u = Server.GetUsage();
            return delegate
            {
                name.Clear();
                ShowUsage(u, "完成：把 users\\" + Path.GetFileName(zip) + " 发给他，要先解压再打开。");
                OpenFolder(who);
            };
        });
    }

    void RemovePerson(string who)
    {
        Work("正在停用 " + who + "…", delegate
        {
            Usage u = Server.GetUsage();
            if (!Ask("停用 " + who + " 吗？\n\n他会马上断线，文件也会失效。其他人不受影响。")) return delegate { ShowUsage(u, null); };
            Server.Remove(who);
            u = Server.GetUsage();
            return delegate { ShowUsage(u, "已停用 " + who + "。"); };
        });
    }

    void DeletePerson(Person p)
    {
        Work("正在删除 " + p.Name + "…", delegate
        {
            Usage u = Server.GetUsage();
            bool active = u.Find(p.Name) != null;
            if (!Ask("删除 " + p.Name + " 吗？\n\n" + (active ? "他会马上断线，文件也会失效，其他人不受影响。\n" : "") +
                "名单里不再显示他，电脑里的 users\\" + p.Name + " 和 zip 也会删掉。")) return delegate { ShowUsage(u, null); };
            Server.Forget(p.Name);
            Package.Delete(p.Name);
            u = Server.GetUsage();
            return delegate { ShowUsage(u, "已删除 " + p.Name + "。"); };
        });
    }

    void OpenFolder(string who)
    {
        string zip = who == null ? "" : Package.ZipPath(who);
        if (File.Exists(zip)) { Process.Start("explorer.exe", "/select,\"" + zip + "\""); return; }
        Directory.CreateDirectory(Package.Folder);
        Process.Start("explorer.exe", "\"" + Package.Folder + "\"");
    }
}
