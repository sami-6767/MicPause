// The settings window. Plain WinForms with a few custom-drawn controls, so there is nothing to install.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class Dashboard : Form
{
    public static readonly Color Bg = Color.FromArgb(18, 18, 20), Card = Color.FromArgb(29, 29, 33),
        Line = Color.FromArgb(48, 48, 54), Text1 = Color.FromArgb(240, 240, 242), Text2 = Color.FromArgb(150, 150, 158),
        Accent = Color.FromArgb(255, 106, 61), Green = Color.FromArgb(70, 200, 130);

    readonly float scale;
    readonly Label status;
    readonly Panel dot;
    readonly Toggle enabled;
    readonly ListBox list;
    readonly Timer timer = new Timer { Interval = 400 };

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    int S(int v) { return (int)Math.Round(v * scale); }

    public Dashboard()
    {
        using (var g = CreateGraphics()) scale = g.DpiX / 96f;
        Text = "MicPause";
        Icon = MicPause.AppIcon();
        BackColor = Bg;
        ForeColor = Text1;
        Font = new Font("Segoe UI", 9.5f);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(S(380), S(566));

        // header
        Add(Txt("MicPause", 18, FontStyle.Bold, Text1), 24, 18);
        dot = new Panel { Size = new Size(S(10), S(10)), BackColor = Bg };
        dot.Paint += delegate(object o, PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(MicPause.Talking ? Accent : MicPause.Enabled ? Green : Text2))
                e.Graphics.FillEllipse(b, 0, 0, dot.Width - 1, dot.Height - 1);
        };
        Add(dot, 28, 62);
        status = Txt("", 9.5f, FontStyle.Regular, Text2);
        status.AutoSize = false;
        status.AutoEllipsis = true;
        status.Size = new Size(S(314), S(20));
        Add(status, 44, 57);

        // switches
        var card = CardPanel(16, 90, 348, 116);
        enabled = SwitchRow(card, 0, "Enabled", "Silence your PC while you talk", MicPause.Enabled, v => MicPause.SetEnabled(v));
        card.Controls.Add(new Panel { BackColor = Line, Bounds = new Rectangle(S(16), S(58), S(316), 1) });
        SwitchRow(card, 58, "Start with Windows", "Runs quietly near the clock", MicPause.Startup,
            v => { MicPause.Startup = v; MicPause.Save(); MicPause.ApplyStartup(); });

        // mode
        Add(Txt("While you talk", 10, FontStyle.Bold, Text1), 20, 222);
        var mute = Segment("Mute sound", MicPause.Mute);
        var pause = Segment("Pause media", !MicPause.Mute);
        mute.Bounds = new Rectangle(S(16), S(246), S(172), S(36));
        pause.Bounds = new Rectangle(S(192), S(246), S(172), S(36));
        pause.CheckedChanged += delegate { if (pause.Checked) { MicPause.Mute = false; MicPause.Save(); } };
        mute.CheckedChanged += delegate { if (mute.Checked) { MicPause.Mute = true; MicPause.Save(); } };
        Controls.Add(mute);
        Controls.Add(pause);

        // ignored apps
        Add(Txt("Ignore the mic for these apps", 10, FontStyle.Bold, Text1), 20, 298);
        list = new ListBox
        {
            BackColor = Card, ForeColor = Text1, BorderStyle = BorderStyle.None, IntegralHeight = false,
            Bounds = new Rectangle(S(16), S(322), S(348), S(100))
        };
        list.Items.AddRange(MicPause.Ignore);
        Controls.Add(list);

        var pick = new ComboBox
        {
            BackColor = Card, ForeColor = Text1, FlatStyle = FlatStyle.Flat,
            Bounds = new Rectangle(S(16), S(434), S(196), S(28))
        };
        pick.DropDown += delegate
        {
            pick.Items.Clear();
            var seen = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in MicPause.MicApps(false)) seen.Add(MicPause.ShortName(a));
            foreach (var a in seen) pick.Items.Add(a);
        };
        Controls.Add(pick);

        var add = Btn("Add", 220, 432, 66);
        add.Click += delegate
        {
            var name = pick.Text.Trim().ToLowerInvariant().Replace(",", "");
            if (name.Length == 0 || list.Items.Contains(name)) return;
            list.Items.Add(name);
            SaveList();
            pick.Text = "";
        };
        var remove = Btn("Remove", 292, 432, 72);
        remove.Click += delegate
        {
            if (list.SelectedIndex < 0) return;
            list.Items.RemoveAt(list.SelectedIndex);
            SaveList();
        };

        // footer
        Controls.Add(new Panel { BackColor = Line, Bounds = new Rectangle(S(16), S(486), S(348), 1) });
        var setup = Btn(MicPause.Installed ? "Uninstall" : "Install on this PC", 16, 504, 150);
        if (!MicPause.Installed) { setup.BackColor = Accent; setup.ForeColor = Color.White; }
        setup.Click += delegate
        {
            try { if (MicPause.Installed) MicPause.Uninstall(); else MicPause.Install(); }
            catch (Exception e) { MessageBox.Show(e.Message, "MicPause"); }
        };
        var hint = Txt("Closing keeps it running\nv" + MicPause.Version, 8.5f, FontStyle.Regular, Text2);
        hint.AutoSize = false;
        hint.TextAlign = ContentAlignment.TopRight;
        hint.Size = new Size(S(180), S(36));
        Add(hint, 184, 504);

        timer.Tick += delegate { Refresh2(); };
        timer.Start();
        Refresh2();
        ActiveControl = enabled;
    }

    void Refresh2()
    {
        if (status.Text != MicPause.Status) { status.Text = MicPause.Status; dot.Invalidate(); }
        if (enabled.Checked != MicPause.Enabled) enabled.Checked = MicPause.Enabled;
    }

    void SaveList()
    {
        var items = new string[list.Items.Count];
        list.Items.CopyTo(items, 0);
        MicPause.Ignore = items;
        MicPause.Save();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int on = 1;
        DwmSetWindowAttribute(Handle, 20, ref on, 4); // dark title bar
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }

    void Add(Control c, int x, int y) { c.Location = new Point(S(x), S(y)); Controls.Add(c); }

    static Label Txt(string text, float size, FontStyle style, Color color)
    {
        return new Label { Text = text, AutoSize = true, ForeColor = color, BackColor = Color.Transparent, Font = new Font("Segoe UI", size, style) };
    }

    Panel CardPanel(int x, int y, int w, int h)
    {
        var p = new Panel { BackColor = Card, Bounds = new Rectangle(S(x), S(y), S(w), S(h)) };
        Controls.Add(p);
        return p;
    }

    Toggle SwitchRow(Panel card, int y, string title, string sub, bool value, Action<bool> changed)
    {
        var t = Txt(title, 10, FontStyle.Bold, Text1);
        t.Location = new Point(S(14), S(y + 9));
        var s = Txt(sub, 8.5f, FontStyle.Regular, Text2);
        s.Location = new Point(S(14), S(y + 31));
        var sw = new Toggle { Checked = value, AccessibleName = title, Bounds = new Rectangle(S(288), S(y + 17), S(44), S(24)) };
        sw.CheckedChanged += delegate { changed(sw.Checked); };
        card.Controls.Add(t);
        card.Controls.Add(s);
        card.Controls.Add(sw);
        return sw;
    }

    RadioButton Segment(string text, bool value)
    {
        var r = new RadioButton
        {
            Text = text, Appearance = Appearance.Button, FlatStyle = FlatStyle.Flat,
            TextAlign = ContentAlignment.MiddleCenter, Checked = value
        };
        r.FlatAppearance.BorderSize = 1;
        Action paint = () =>
        {
            r.BackColor = r.Checked ? Color.FromArgb(58, 34, 26) : Card;
            r.FlatAppearance.CheckedBackColor = r.BackColor;
            r.FlatAppearance.BorderColor = r.Checked ? Accent : Line;
            r.ForeColor = r.Checked ? Text1 : Text2;
        };
        r.CheckedChanged += delegate { paint(); };
        paint();
        return r;
    }

    Button Btn(string text, int x, int y, int w)
    {
        var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, BackColor = Card, ForeColor = Text1, Bounds = new Rectangle(S(x), S(y), S(w), S(32)) };
        b.FlatAppearance.BorderColor = Line;
        Controls.Add(b);
        return b;
    }
}

class Toggle : CheckBox
{
    public Toggle()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        AutoSize = false;
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Dashboard.Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int h = Height - 1, w = Width - 1;
        using (var path = new GraphicsPath())
        using (var fill = new SolidBrush(Checked ? Dashboard.Accent : Dashboard.Line))
        {
            path.AddArc(0, 0, h, h, 90, 180);
            path.AddArc(w - h, 0, h, h, 270, 180);
            path.CloseFigure();
            g.FillPath(fill, path);
        }
        int pad = Math.Max(2, h / 8), d = h - pad * 2;
        g.FillEllipse(Brushes.White, Checked ? w - d - pad : pad, pad, d, d);
    }
}
