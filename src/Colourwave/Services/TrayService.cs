using System.Windows;
using Colourwave.ViewModels;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace Colourwave.Services;

/// <summary>Notification-area icon with a dark context menu for quick control while minimised.</summary>
public sealed class TrayService : IDisposable
{
    readonly Forms.NotifyIcon _icon;
    readonly MainViewModel _vm;
    readonly Forms.ContextMenuStrip _menu;

    public TrayService(MainViewModel vm)
    {
        _vm = vm;
        _menu = new Forms.ContextMenuStrip { Renderer = new DarkRenderer(), ShowImageMargin = false, Font = new Drawing.Font("Segoe UI", 9.5f) };
        _menu.Opening += (_, _) => Build();
        Drawing.Icon icon;
        try
        {
            using var s = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/colourwave.ico"))!.Stream;
            icon = new Drawing.Icon(s);
        }
        catch { icon = Drawing.SystemIcons.Application; }
        _icon = new Forms.NotifyIcon { Icon = icon, Text = "Colourwave", Visible = true, ContextMenuStrip = _menu };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) App.ShowMainWindow(); };
        _menu.Items.Add("…"); // ensure Opening fires
    }

    void Build()
    {
        _menu.Items.Clear();
        Add("Open Colourwave", App.ShowMainWindow).Font = new Drawing.Font(_menu.Font, Drawing.FontStyle.Bold);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        var enabled = Add("Adjustments enabled", () => _vm.GlobalEnabled = !_vm.GlobalEnabled);
        enabled.Checked = _vm.GlobalEnabled;

        var target = _vm.Selected;
        var profiles = new Forms.ToolStripMenuItem("Profiles");
        foreach (var p in _vm.Profiles.Take(20))
        {
            var item = p;
            var mi = new Forms.ToolStripMenuItem(p.Name, null, (_, _) => _vm.ApplyItem(item, _vm.Selected)) { Checked = target?.ProfileId == p.Id };
            profiles.DropDownItems.Add(mi);
        }
        if (profiles.DropDownItems.Count == 0) profiles.DropDownItems.Add(new Forms.ToolStripMenuItem("No profiles yet") { Enabled = false });
        _menu.Items.Add(profiles);

        var presets = new Forms.ToolStripMenuItem("Quick presets");
        foreach (var p in _vm.FavouritePresets)
        {
            var item = p;
            presets.DropDownItems.Add(new Forms.ToolStripMenuItem(p.Name, null, (_, _) => _vm.ApplyItem(item, _vm.Selected)) { Checked = target?.ProfileId == p.Id });
        }
        _menu.Items.Add(presets);

        if (_vm.ActiveDisplays.Count > 1)
        {
            var displays = new Forms.ToolStripMenuItem("Display");
            foreach (var d in _vm.ActiveDisplays)
            {
                var disp = d;
                displays.DropDownItems.Add(new Forms.ToolStripMenuItem($"{d.Name} ({d.Badge})", null, (_, _) => _vm.Selected = disp) { Checked = d == target });
            }
            _menu.Items.Add(displays);
        }
        _menu.Items.Add(new Forms.ToolStripSeparator());
        Add("Reset adjustments", () => _vm.ResetSelected.Execute(null));
        Add("Emergency reset (all displays)", _vm.EmergencyReset);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        Add("Exit", App.ExitApp);
        foreach (Forms.ToolStripItem i in _menu.Items) Style(i);
    }

    static void Style(Forms.ToolStripItem i)
    {
        i.ForeColor = Drawing.Color.FromArgb(236, 237, 240);
        if (i is Forms.ToolStripMenuItem m)
        {
            m.DropDown.BackColor = Drawing.Color.FromArgb(32, 34, 42);
            if (m.DropDown is Forms.ToolStripDropDownMenu dd) dd.ShowImageMargin = false;
            m.DropDown.Renderer = new DarkRenderer();
            foreach (Forms.ToolStripItem c in m.DropDownItems) Style(c);
        }
    }

    Forms.ToolStripMenuItem Add(string text, Action action)
    {
        var i = new Forms.ToolStripMenuItem(text, null, (_, _) => action());
        _menu.Items.Add(i);
        return i;
    }

    public void Balloon(string title, string message, ToastKind kind) =>
        _icon.ShowBalloonTip(4000, title, message, kind == ToastKind.Error ? Forms.ToolTipIcon.Error : kind == ToastKind.Warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);

    public void Dispose() { _icon.Visible = false; _icon.Dispose(); _menu.Dispose(); }

    sealed class DarkRenderer : Forms.ToolStripProfessionalRenderer
    {
        public DarkRenderer() : base(new Colors()) { RoundedEdges = false; }
        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Drawing.Color.FromArgb(236, 237, 240) : Drawing.Color.FromArgb(110, 114, 124);
            base.OnRenderItemText(e);
        }
        protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e)
        {
            var r = new Drawing.Rectangle(e.Item.Width - 22, (e.Item.Height - 8) / 2, 8, 8);
            using var b = new Drawing.SolidBrush(Drawing.Color.FromArgb(123, 131, 255));
            e.Graphics.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.FillEllipse(b, r);
        }
        protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Drawing.Color.FromArgb(162, 166, 176);
            base.OnRenderArrow(e);
        }
    }

    sealed class Colors : Forms.ProfessionalColorTable
    {
        static readonly Drawing.Color Bg = Drawing.Color.FromArgb(32, 34, 42), Hi = Drawing.Color.FromArgb(46, 49, 59), Line = Drawing.Color.FromArgb(52, 55, 66);
        public override Drawing.Color ToolStripDropDownBackground => Bg;
        public override Drawing.Color MenuBorder => Line;
        public override Drawing.Color MenuItemBorder => Hi;
        public override Drawing.Color MenuItemSelected => Hi;
        public override Drawing.Color MenuItemSelectedGradientBegin => Hi;
        public override Drawing.Color MenuItemSelectedGradientEnd => Hi;
        public override Drawing.Color MenuItemPressedGradientBegin => Hi;
        public override Drawing.Color MenuItemPressedGradientEnd => Hi;
        public override Drawing.Color ImageMarginGradientBegin => Bg;
        public override Drawing.Color ImageMarginGradientMiddle => Bg;
        public override Drawing.Color ImageMarginGradientEnd => Bg;
        public override Drawing.Color SeparatorDark => Line;
        public override Drawing.Color SeparatorLight => Bg;
    }
}
