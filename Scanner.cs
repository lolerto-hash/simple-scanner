// Сканер — простое приложение для сканирования через встроенный в Windows WIA.
// Сборка: build.bat
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

// ======================================================================= данные
class ScanPage
{
    public Bitmap Image;
    public int Dpi;
    Bitmap preview;

    // Уменьшенная копия для быстрого показа на экране
    public Bitmap Preview
    {
        get
        {
            if (preview == null)
            {
                double k = Math.Min(1.0, 1800.0 / Math.Max(Image.Width, Image.Height));
                int w = Math.Max(1, (int)(Image.Width * k)), h = Math.Max(1, (int)(Image.Height * k));
                preview = new Bitmap(w, h, PixelFormat.Format24bppRgb);
                using (var g = Graphics.FromImage(preview))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(Image, 0, 0, w, h);
                }
            }
            return preview;
        }
    }
    public void Reset() { if (preview != null) { preview.Dispose(); preview = null; } }
    public void Dispose() { Reset(); Image.Dispose(); }
}

class DeviceEntry
{
    public string Id, Name;
    public override string ToString() { return Name; }
}

class Choice
{
    public int Value; public string Text;
    public Choice(int v, string t) { Value = v; Text = t; }
    public override string ToString() { return Text; }
}

// ======================================================================= оформление
static class Theme
{
    public static readonly Color Accent = Color.FromArgb(0, 103, 192);
    public static readonly Color AccentHover = Color.FromArgb(0, 88, 168);
    public static readonly Color AccentDown = Color.FromArgb(0, 74, 142);
    public static readonly Color AccentLight = Color.FromArgb(229, 241, 251);
    public static readonly Color AccentLightBorder = Color.FromArgb(196, 223, 246);
    public static readonly Color Sidebar = Color.FromArgb(243, 243, 243);
    public static readonly Color Canvas = Color.FromArgb(232, 232, 232);
    public static readonly Color Border = Color.FromArgb(220, 220, 220);
    public static readonly Color Muted = Color.FromArgb(100, 100, 100);
    public static readonly Color Text = Color.FromArgb(28, 28, 28);
    public static readonly Color Disabled = Color.FromArgb(160, 160, 160);
}

class FlatColors : ProfessionalColorTable
{
    public override Color ToolStripGradientBegin { get { return Color.White; } }
    public override Color ToolStripGradientMiddle { get { return Color.White; } }
    public override Color ToolStripGradientEnd { get { return Color.White; } }
    public override Color ButtonSelectedHighlight { get { return Theme.AccentLight; } }
    public override Color ButtonSelectedGradientBegin { get { return Theme.AccentLight; } }
    public override Color ButtonSelectedGradientMiddle { get { return Theme.AccentLight; } }
    public override Color ButtonSelectedGradientEnd { get { return Theme.AccentLight; } }
    public override Color ButtonSelectedBorder { get { return Theme.AccentLightBorder; } }
    public override Color ButtonPressedGradientBegin { get { return Theme.AccentLightBorder; } }
    public override Color ButtonPressedGradientMiddle { get { return Theme.AccentLightBorder; } }
    public override Color ButtonPressedGradientEnd { get { return Theme.AccentLightBorder; } }
    public override Color ButtonPressedBorder { get { return Theme.AccentLightBorder; } }
    public override Color MenuItemSelected { get { return Theme.AccentLight; } }
    public override Color MenuItemBorder { get { return Theme.AccentLightBorder; } }
    public override Color StatusStripGradientBegin { get { return Theme.Sidebar; } }
    public override Color StatusStripGradientEnd { get { return Theme.Sidebar; } }
    public override Color SeparatorDark { get { return Theme.Border; } }
    public override Color SeparatorLight { get { return Color.White; } }
}

class FlatRenderer : ToolStripProfessionalRenderer
{
    public FlatRenderer() : base(new FlatColors()) { RoundedEdges = false; }
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        if (e.ToolStrip is ToolStripDropDown) { base.OnRenderToolStripBorder(e); return; }
        using (var p = new Pen(Theme.Border))
        {
            if (e.ToolStrip is StatusStrip) e.Graphics.DrawLine(p, 0, 0, e.ToolStrip.Width, 0);
            else e.Graphics.DrawLine(p, 0, e.ToolStrip.Height - 1, e.ToolStrip.Width, e.ToolStrip.Height - 1);
        }
    }
}

class Canvas : Panel
{
    public Canvas()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }
}

// ======================================================================= главное окно
class MainForm : Form
{
    const string FORMAT_BMP = "{B96B3CAB-0728-11D3-9D7B-0000F81EF32E}";
    const int PROP_INTENT = 6146, PROP_HRES = 6147, PROP_VRES = 6148,
              PROP_HSTART = 6149, PROP_VSTART = 6150, PROP_HEXT = 6151, PROP_VEXT = 6152,
              PROP_BRIGHT = 6154;
    const string ICON_FONT = "Segoe MDL2 Assets";

    public static bool Quiet; // для самопроверки: без всплывающих окон

    readonly float scale;
    int S(int v) { return (int)Math.Round(v * scale); }

    ComboBox cbDevice, cbQuality, cbSize;
    RadioButton[] modeButtons;
    TrackBar tbBright;
    Label lblBrightValue;
    Button btnScan;
    Panel thumbPanel;
    ListView lv;
    ImageList thumbs;
    Canvas canvas;
    ToolStrip tool;
    ToolStripButton tbLeft, tbRight, tbUp, tbDown, tbDelete, tbNew, tbPrint, tbImages, tbPdf;
    ToolStripStatusLabel stText, stCount;

    readonly List<ScanPage> pages = new List<ScanPage>();
    bool dirty;

    public MainForm()
    {
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;

        SuspendLayout();
        AutoScaleMode = AutoScaleMode.None;
        Text = "Сканер";
        Font = new Font("Segoe UI", 9.75f);
        BackColor = Theme.Sidebar;
        StartPosition = FormStartPosition.CenterScreen;
        var wa = Screen.PrimaryScreen.WorkingArea;
        MinimumSize = new Size(Math.Min(S(900), wa.Width), Math.Min(S(640), wa.Height));
        Size = new Size(Math.Min(S(1200), wa.Width), Math.Min(S(820), wa.Height));
        KeyPreview = true;
        Icon = LoadAppIcon();

        // Порядок важен: сначала то, что заполняет остаток, потом края.
        Controls.Add(BuildMainArea());
        Controls.Add(new Panel { Dock = DockStyle.Left, Width = 1, BackColor = Theme.Border });
        Controls.Add(BuildSidebar());
        Controls.Add(BuildStatusBar());
        ResumeLayout(true);

        Shown += delegate { LoadDevices(); };
        UpdateUi();
    }

    // ------------------------------------------------------------------ боковая панель
    Control BuildSidebar()
    {
        var side = new Panel { Dock = DockStyle.Left, Width = S(300), BackColor = Theme.Sidebar,
                               Padding = new Padding(S(20), S(18), S(20), S(18)) };
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, BackColor = Theme.Sidebar, Margin = Padding.Empty };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        Row(t, new Label { Text = "Сканирование", Font = new Font("Segoe UI Semibold", 16f), ForeColor = Theme.Text,
                           Dock = DockStyle.Fill, TextAlign = ContentAlignment.TopLeft, Margin = Padding.Empty }, S(40));

        // Устройство
        Row(t, Header("Сканер"), S(30));
        var devRow = Grid(2);
        devRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        devRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(38)));
        cbDevice = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right,
                                  Margin = new Padding(0, 0, S(6), 0), FlatStyle = FlatStyle.System };
        var btnRefresh = new Button { Text = "", Font = new Font(ICON_FONT, 10f), Dock = DockStyle.Fill, Margin = Padding.Empty,
                                      FlatStyle = FlatStyle.Flat, BackColor = Color.White, Cursor = Cursors.Hand };
        btnRefresh.FlatAppearance.BorderColor = Theme.Border;
        btnRefresh.FlatAppearance.MouseOverBackColor = Theme.AccentLight;
        btnRefresh.Click += delegate { LoadDevices(); };
        new ToolTip().SetToolTip(btnRefresh, "Найти сканер заново");
        devRow.Controls.Add(cbDevice, 0, 0);
        devRow.Controls.Add(btnRefresh, 1, 0);
        Row(t, devRow, S(34));

        // Цветность — переключатель из трёх кнопок
        Row(t, Header("Цвет"), S(36));
        var seg = Grid(3);
        for (int i = 0; i < 3; i++) seg.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        string[] modeNames = { "Цветной", "Серый", "Ч/Б" };
        string[] modeTips = { "Цветное изображение — для фото и цветных документов",
                              "Оттенки серого — для обычных документов, файл меньше",
                              "Чёрно-белый — для текста, самый маленький файл" };
        modeButtons = new RadioButton[3];
        var tip = new ToolTip();
        for (int i = 0; i < 3; i++)
        {
            var rb = new RadioButton { Text = modeNames[i], Appearance = Appearance.Button, Dock = DockStyle.Fill,
                                       TextAlign = ContentAlignment.MiddleCenter, FlatStyle = FlatStyle.Flat,
                                       Margin = new Padding(i == 0 ? 0 : S(2), 0, i == 2 ? 0 : S(2), 0),
                                       BackColor = Color.White, Cursor = Cursors.Hand };
            rb.FlatAppearance.BorderColor = Theme.Border;
            rb.FlatAppearance.CheckedBackColor = Theme.Accent;
            rb.FlatAppearance.MouseOverBackColor = Theme.AccentLight;
            rb.CheckedChanged += delegate { PaintModes(); };
            tip.SetToolTip(rb, modeTips[i]);
            modeButtons[i] = rb;
            seg.Controls.Add(rb, i, 0);
        }
        modeButtons[0].Checked = true;
        PaintModes();
        Row(t, seg, S(36));

        // Качество
        Row(t, Header("Качество"), S(36));
        cbQuality = Combo(new Choice(75, "Черновик (75 DPI)"),
                          new Choice(150, "Для экрана и почты (150 DPI)"),
                          new Choice(300, "Документы (300 DPI) — лучше всего"),
                          new Choice(600, "Фото и мелкий текст (600 DPI)"));
        cbQuality.SelectedIndex = 2;
        Row(t, cbQuality, S(34));

        // Размер
        Row(t, Header("Размер бумаги"), S(36));
        cbSize = Combo(new Choice(0, "A4 (210 × 297 мм)"), new Choice(1, "Letter (216 × 279 мм)"), new Choice(2, "Всё стекло сканера"));
        Row(t, cbSize, S(34));

        // Яркость
        var bHead = Grid(2);
        bHead.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        bHead.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        bHead.Controls.Add(Header("Яркость"), 0, 0);
        lblBrightValue = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.BottomRight, ForeColor = Theme.Muted,
                                     Margin = Padding.Empty, Padding = new Padding(0, 0, 0, S(4)) };
        bHead.Controls.Add(lblBrightValue, 1, 0);
        Row(t, bHead, S(36));

        tbBright = new TrackBar { Minimum = -5, Maximum = 5, Value = 0, TickStyle = TickStyle.None, AutoSize = false,
                                  Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Theme.Sidebar, LargeChange = 1 };
        tbBright.ValueChanged += delegate { UpdateBrightLabel(); };
        Row(t, tbBright, S(30));

        var bFoot = Grid(3);
        bFoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        bFoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        bFoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        bFoot.Controls.Add(Small("Темнее", ContentAlignment.TopLeft), 0, 0);
        var reset = new LinkLabel { Text = "Сбросить", Dock = DockStyle.Fill, TextAlign = ContentAlignment.TopCenter, Margin = Padding.Empty,
                                    LinkColor = Theme.Accent, ActiveLinkColor = Theme.AccentDown, LinkBehavior = LinkBehavior.HoverUnderline,
                                    Font = new Font("Segoe UI", 8.75f) };
        reset.LinkClicked += delegate { tbBright.Value = 0; };
        bFoot.Controls.Add(reset, 1, 0);
        bFoot.Controls.Add(Small("Светлее", ContentAlignment.TopRight), 2, 0);
        Row(t, bFoot, S(24));
        UpdateBrightLabel();

        // Заполнитель — толкает кнопку вниз
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        t.Controls.Add(new Panel { Margin = Padding.Empty, BackColor = Theme.Sidebar }, 0, t.RowStyles.Count - 1);

        // Кнопка сканирования
        btnScan = new Button { Text = "Сканировать", Dock = DockStyle.Fill, Margin = Padding.Empty, FlatStyle = FlatStyle.Flat,
                               BackColor = Theme.Accent, ForeColor = Color.White, Cursor = Cursors.Hand,
                               Font = new Font("Segoe UI Semibold", 12.5f) };
        btnScan.FlatAppearance.BorderSize = 0;
        btnScan.FlatAppearance.MouseOverBackColor = Theme.AccentHover;
        btnScan.FlatAppearance.MouseDownBackColor = Theme.AccentDown;
        btnScan.Click += delegate { DoScan(); };
        Row(t, btnScan, S(52));

        Row(t, new Label { Text = "Можно сканировать несколько страниц подряд — все они сохранятся в один PDF.",
                           Dock = DockStyle.Fill, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.75f),
                           Margin = new Padding(0, S(10), 0, 0) }, S(56));

        t.RowCount = t.RowStyles.Count;
        side.Controls.Add(t);
        return side;
    }

    TableLayoutPanel Grid(int cols)
    {
        return new TableLayoutPanel { ColumnCount = cols, RowCount = 1, Dock = DockStyle.Fill, Margin = Padding.Empty,
                                      Padding = Padding.Empty, BackColor = Theme.Sidebar };
    }
    void Row(TableLayoutPanel t, Control c, int height)
    {
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        t.RowCount = t.RowStyles.Count;
        t.Controls.Add(c, 0, t.RowStyles.Count - 1);
    }
    Label Header(string text)
    {
        return new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.BottomLeft, ForeColor = Theme.Text,
                           Font = new Font("Segoe UI Semibold", 9.75f), Margin = Padding.Empty, Padding = new Padding(0, 0, 0, S(4)) };
    }
    Label Small(string text, ContentAlignment align)
    {
        return new Label { Text = text, Dock = DockStyle.Fill, TextAlign = align, ForeColor = Theme.Muted,
                           Font = new Font("Segoe UI", 8.75f), Margin = Padding.Empty };
    }
    ComboBox Combo(params Choice[] items)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right,
                               Margin = Padding.Empty, FlatStyle = FlatStyle.System };
        c.Items.AddRange(items);
        c.SelectedIndex = 0;
        return c;
    }

    void PaintModes()
    {
        if (modeButtons == null) return;
        foreach (var rb in modeButtons)
        {
            if (rb == null) continue;
            rb.ForeColor = rb.Checked ? Color.White : Theme.Text;
            rb.Font = new Font("Segoe UI", 9.75f, rb.Checked ? FontStyle.Bold : FontStyle.Regular);
        }
    }

    void UpdateBrightLabel()
    {
        int v = tbBright.Value;
        lblBrightValue.Text = v == 0 ? "обычная" : (v > 0 ? "+" + v + " светлее" : "−" + (-v) + " темнее");
    }

    // ------------------------------------------------------------------ основная область
    Control BuildMainArea()
    {
        var main = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Canvas };

        canvas = new Canvas { Dock = DockStyle.Fill, BackColor = Theme.Canvas };
        canvas.Paint += PaintCanvas;
        canvas.DoubleClick += delegate { OpenSelectedExternally(); };

        // Колонка миниатюр
        thumbPanel = new Panel { Dock = DockStyle.Left, Width = S(186), BackColor = Color.White };
        var thumbHeader = new Label { Text = "Страницы", Dock = DockStyle.Top, Height = S(36), ForeColor = Theme.Text,
                                      Font = new Font("Segoe UI Semibold", 9.75f), TextAlign = ContentAlignment.MiddleLeft,
                                      Padding = new Padding(S(14), 0, 0, 0), BackColor = Color.White };
        thumbs = new ImageList { ImageSize = new Size(Math.Min(256, S(118)), Math.Min(256, S(160))), ColorDepth = ColorDepth.Depth24Bit };
        lv = new ListView { Dock = DockStyle.Fill, LargeImageList = thumbs, View = View.LargeIcon, MultiSelect = true,
                            HideSelection = false, BorderStyle = BorderStyle.None, BackColor = Color.White, ForeColor = Theme.Text,
                            OwnerDraw = true };
        lv.DrawItem += DrawThumb;
        lv.SelectedIndexChanged += delegate { UpdateUi(); };
        lv.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Delete) { DeleteSelected(); e.Handled = true; }
            if (e.Control && e.KeyCode == Keys.A) { foreach (ListViewItem it in lv.Items) it.Selected = true; e.Handled = true; }
        };
        thumbPanel.Controls.Add(lv);
        thumbPanel.Controls.Add(thumbHeader);

        tool = BuildToolbar();
        tool.SizeChanged += delegate { FitToolbar(); };

        main.Controls.Add(canvas);
        main.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 1, BackColor = Theme.Border });
        main.Controls.Add(thumbPanel);
        main.Controls.Add(tool);
        return main;
    }

    ToolStrip BuildToolbar()
    {
        var ts = new ToolStrip { Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden, Renderer = new FlatRenderer(),
                                 Padding = new Padding(S(8), S(6), S(8), S(6)), BackColor = Color.White,
                                 ImageScalingSize = new Size(S(18), S(18)), Font = new Font("Segoe UI", 9.75f) };
        tbNew = TB("Новый", "", false, "Начать новый документ (убрать все страницы)", delegate { NewDocument(); });
        tbLeft = TB("Влево", "", true, "Повернуть против часовой стрелки (Ctrl+L)", delegate { Rotate(RotateFlipType.Rotate270FlipNone); });
        tbRight = TB("Вправо", "", false, "Повернуть по часовой стрелке (Ctrl+R)", delegate { Rotate(RotateFlipType.Rotate90FlipNone); });
        tbUp = TB("Выше", "", false, "Переместить страницу выше", delegate { MovePage(-1); });
        tbDown = TB("Ниже", "", false, "Переместить страницу ниже", delegate { MovePage(1); });
        tbDelete = TB("Удалить", "", false, "Удалить выбранные страницы (Delete)", delegate { DeleteSelected(); });

        tbPdf = TB("Сохранить PDF", "", false, "Сохранить все страницы в один PDF (Ctrl+S)", delegate { SavePdf(); });
        tbPdf.Font = new Font("Segoe UI Semibold", 9.75f);
        tbPdf.ForeColor = Theme.Accent;
        tbImages = TB("Картинки", "", false, "Сохранить как JPG или PNG", delegate { SaveImages(); });
        tbPrint = TB("Печать", "", false, "Напечатать копию (Ctrl+P)", delegate { PrintPages(); });
        foreach (var b in new[] { tbPdf, tbImages, tbPrint }) b.Alignment = ToolStripItemAlignment.Right;

        ts.Items.AddRange(new ToolStripItem[] {
            tbNew, new ToolStripSeparator(), tbLeft, tbRight, new ToolStripSeparator(), tbUp, tbDown, new ToolStripSeparator(), tbDelete,
            tbPdf, tbImages, tbPrint });
        return ts;
    }

    bool fitting;
    void FitToolbar()
    {
        if (fitting || tool == null || tool.Width <= 0) return;
        fitting = true;
        try
        {
            var left = new[] { tbNew, tbLeft, tbRight, tbUp, tbDown, tbDelete };
            tool.SuspendLayout();
            foreach (var b in left) b.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
            int need = tool.Padding.Horizontal + S(16);
            foreach (ToolStripItem it in tool.Items) need += it.GetPreferredSize(Size.Empty).Width + it.Margin.Horizontal;
            if (need > tool.Width)
                foreach (var b in left) b.DisplayStyle = ToolStripItemDisplayStyle.Image;
            tool.ResumeLayout(true);
        }
        finally { fitting = false; }
    }

    ToolStripButton TB(string text, string glyph, bool mirror, string tipText, EventHandler click)
    {
        var b = new ToolStripButton(text) { DisplayStyle = ToolStripItemDisplayStyle.ImageAndText, ToolTipText = tipText,
                                            Image = Glyph(glyph, S(18), Theme.Text, mirror), Padding = new Padding(S(4), S(2), S(4), S(2)),
                                            Margin = new Padding(S(1), 0, S(1), 0) };
        b.Click += click;
        return b;
    }

    Control BuildStatusBar()
    {
        var ss = new StatusStrip { Renderer = new FlatRenderer(), SizingGrip = true, BackColor = Theme.Sidebar, Font = new Font("Segoe UI", 9f) };
        stText = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        stCount = new ToolStripStatusLabel { ForeColor = Theme.Muted };
        ss.Items.Add(stText);
        ss.Items.Add(stCount);
        return ss;
    }

    // ------------------------------------------------------------------ иконки
    static Bitmap Glyph(string ch, int size, Color color, bool mirror)
    {
        var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        using (var f = new Font(ICON_FONT, size * 0.62f, GraphicsUnit.Pixel))
        using (var br = new SolidBrush(color))
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.DrawString(ch, f, br, new RectangleF(0, 0, size, size + 1), sf);
        }
        if (mirror) bmp.RotateFlip(RotateFlipType.RotateNoneFlipX);
        return bmp;
    }

    static Icon LoadAppIcon()
    {
        try { var ic = Icon.ExtractAssociatedIcon(Application.ExecutablePath); if (ic != null) return ic; } catch { }
        return MakeAppIcon();
    }

    static Icon MakeAppIcon()
    {
        try
        {
            var bmp = new Bitmap(64, 64);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = RoundRect(new Rectangle(2, 2, 60, 60), 14))
                using (var br = new SolidBrush(Theme.Accent)) g.FillPath(br, path);
                using (var g2 = Glyph("", 64, Color.White, false)) g.DrawImage(g2, 0, 0);
            }
            return Icon.FromHandle(bmp.GetHicon());
        }
        catch { return null; }
    }

    static GraphicsPath RoundRect(Rectangle r, int rad)
    {
        var p = new GraphicsPath();
        int d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // ------------------------------------------------------------------ просмотр
    void PaintCanvas(object sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        var rc = canvas.ClientRectangle;
        g.Clear(Theme.Canvas);
        int idx = CurrentIndex();

        if (idx < 0)
        {
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            int cy = rc.Height / 2;
            using (var icon = Glyph("", S(72), Color.FromArgb(170, 170, 170), false))
                g.DrawImage(icon, (rc.Width - icon.Width) / 2, cy - S(120));
            using (var f1 = new Font("Segoe UI Semibold", 15f))
            using (var f2 = new Font("Segoe UI", 10.5f))
            using (var b1 = new SolidBrush(Theme.Text))
            using (var b2 = new SolidBrush(Theme.Muted))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center })
            {
                string title = pages.Count == 0 ? "Здесь появится скан" : "Выберите страницу слева";
                string sub = pages.Count == 0
                    ? "Положите документ на стекло сканера лицом вниз\nи нажмите синюю кнопку «Сканировать»."
                    : "Нажмите на миниатюру, чтобы посмотреть страницу.";
                g.DrawString(title, f1, b1, new RectangleF(S(20), cy - S(30), rc.Width - S(40), S(40)), sf);
                g.DrawString(sub, f2, b2, new RectangleF(S(20), cy + S(14), rc.Width - S(40), S(80)), sf);
            }
            return;
        }

        var page = pages[idx];
        var img = page.Preview;
        int top = S(40), margin = S(28);
        var area = new Rectangle(margin, top, rc.Width - margin * 2, rc.Height - top - margin);
        if (area.Width < 10 || area.Height < 10) return;

        double k = Math.Min((double)area.Width / img.Width, (double)area.Height / img.Height);
        int w = Math.Max(1, (int)(img.Width * k)), h = Math.Max(1, (int)(img.Height * k));
        var r = new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);

        // подпись
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        string caption = string.Format("Страница {0} из {1}   ·   {2} DPI   ·   {3:0} × {4:0} мм",
            idx + 1, pages.Count, page.Dpi, page.Image.Width * 25.4 / page.Dpi, page.Image.Height * 25.4 / page.Dpi);
        using (var f = new Font("Segoe UI", 9.75f))
        using (var b = new SolidBrush(Theme.Muted))
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
            g.DrawString(caption, f, b, new RectangleF(0, 0, rc.Width, top), sf);

        // тень
        for (int i = 3; i >= 1; i--)
            using (var sb = new SolidBrush(Color.FromArgb(14, 0, 0, 0)))
                g.FillRectangle(sb, r.X - i + S(2), r.Y - i + S(3), r.Width + i * 2, r.Height + i * 2);

        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(img, r);
        using (var p = new Pen(Color.FromArgb(200, 200, 200))) g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
    }

    int CurrentIndex()
    {
        if (pages.Count == 0) return -1;
        if (lv.SelectedIndices.Count > 0) return lv.SelectedIndices[0];
        return -1;
    }

    void OpenSelectedExternally()
    {
        int i = CurrentIndex();
        if (i < 0) return;
        try
        {
            string f = Path.Combine(Path.GetTempPath(), "Скан_страница_" + (i + 1) + ".png");
            pages[i].Image.Save(f, ImageFormat.Png);
            System.Diagnostics.Process.Start(f);
        }
        catch (Exception ex) { Error("Не удалось открыть страницу", ex.Message); }
    }

    // ------------------------------------------------------------------ состояние интерфейса
    void UpdateUi()
    {
        var sel = Selected();
        bool any = pages.Count > 0, hasSel = sel.Count > 0, one = sel.Count == 1;
        tbNew.Enabled = any;
        tbLeft.Enabled = tbRight.Enabled = tbDelete.Enabled = hasSel;
        tbUp.Enabled = one && sel[0] > 0;
        tbDown.Enabled = one && sel[0] < pages.Count - 1;
        tbPdf.Enabled = tbImages.Enabled = tbPrint.Enabled = any;
        thumbPanel.Visible = any;
        stCount.Text = any ? (pages.Count + " " + Plural(pages.Count, "страница", "страницы", "страниц") +
                              (dirty ? " · не сохранено" : " · сохранено")) : "";
        canvas.Invalidate();
    }

    static string Plural(int n, string one, string few, string many)
    {
        int m10 = n % 10, m100 = n % 100;
        if (m10 == 1 && m100 != 11) return one;
        if (m10 >= 2 && m10 <= 4 && (m100 < 12 || m100 > 14)) return few;
        return many;
    }

    void SetStatus(string s)
    {
        stText.Text = s;
        var p = stText.GetCurrentParent();
        if (p != null && p.IsHandleCreated) p.Refresh();
    }

    // ------------------------------------------------------------------ WIA
    static dynamic Com(string progId) { return Activator.CreateInstance(Type.GetTypeFromProgID(progId)); }

    void LoadDevices()
    {
        string prev = cbDevice.SelectedItem is DeviceEntry ? ((DeviceEntry)cbDevice.SelectedItem).Id : null;
        cbDevice.Items.Clear();
        try
        {
            dynamic dm = Com("WIA.DeviceManager");
            foreach (dynamic info in dm.DeviceInfos)
            {
                if ((int)info.Type != 1) continue; // 1 = сканер
                string name = "Сканер";
                foreach (dynamic p in info.Properties)
                    if ((int)p.PropertyID == 7) { name = (string)p.Value; break; }
                cbDevice.Items.Add(new DeviceEntry { Id = (string)info.DeviceID, Name = name });
            }
        }
        catch (Exception ex) { SetStatus("Ошибка поиска сканера: " + ex.Message); }

        if (cbDevice.Items.Count > 0)
        {
            cbDevice.SelectedIndex = 0;
            for (int i = 0; i < cbDevice.Items.Count; i++)
                if (((DeviceEntry)cbDevice.Items[i]).Id == prev) cbDevice.SelectedIndex = i;
            SetStatus("Сканер готов. Положите документ на стекло и нажмите «Сканировать».");
        }
        else
        {
            cbDevice.Items.Add("— сканер не найден —");
            cbDevice.SelectedIndex = 0;
            SetStatus("Сканер не найден. Включите принтер, проверьте USB-кабель и нажмите кнопку обновления рядом со списком.");
        }
    }

    static dynamic FindProp(dynamic props, int id)
    {
        foreach (dynamic p in props) if ((int)p.PropertyID == id) return p;
        return null;
    }
    static void SetProp(dynamic props, int id, object value)
    {
        dynamic p = FindProp(props, id);
        if (p != null) { try { p.Value = value; } catch { } }
    }
    static int GetMax(dynamic props, int id, int fallback)
    {
        dynamic p = FindProp(props, id);
        if (p == null) return fallback;
        try { return (int)p.SubTypeMax; } catch { return fallback; }
    }

    void DoScan()
    {
        var dev = cbDevice.SelectedItem as DeviceEntry;
        if (dev == null)
        {
            LoadDevices();
            dev = cbDevice.SelectedItem as DeviceEntry;
            if (dev == null)
            {
                Warn("Сканер не найден", "Проверьте, что принтер включён и подключён к компьютеру USB-кабелем, затем попробуйте снова.");
                return;
            }
        }

        int dpi = ((Choice)cbQuality.SelectedItem).Value;
        int mode = modeButtons[1].Checked ? 1 : modeButtons[2].Checked ? 2 : 0;
        int intent = mode == 0 ? 1 : mode == 1 ? 2 : 4;
        int size = ((Choice)cbSize.SelectedItem).Value;

        btnScan.Enabled = false;
        btnScan.Text = "Сканирование…";
        btnScan.BackColor = Theme.Disabled;
        UseWaitCursor = true;
        SetStatus("Сканирование… Не открывайте крышку сканера.");
        Application.DoEvents();
        try
        {
            dynamic dm = Com("WIA.DeviceManager");
            dynamic device = null;
            foreach (dynamic info in dm.DeviceInfos)
                if ((string)info.DeviceID == dev.Id) { device = info.Connect(); break; }
            if (device == null) throw new ApplicationException("Сканер недоступен. Проверьте подключение и нажмите кнопку обновления.");

            dynamic item = null;
            foreach (dynamic it in device.Items) { item = it; break; }
            if (item == null) throw new ApplicationException("Сканер не отвечает.");
            dynamic props = item.Properties;

            SetProp(props, PROP_INTENT, intent);   // сначала режим – он сбрасывает остальные параметры
            SetProp(props, PROP_HRES, dpi);
            SetProp(props, PROP_VRES, dpi);
            SetProp(props, PROP_HSTART, 0);
            SetProp(props, PROP_VSTART, 0);

            int maxW = GetMax(props, PROP_HEXT, (int)(8.5 * dpi));
            int maxH = GetMax(props, PROP_VEXT, (int)(11.69 * dpi));
            double wIn = 99, hIn = 99;
            if (size == 0) { wIn = 8.27; hIn = 11.69; }
            else if (size == 1) { wIn = 8.5; hIn = 11.0; }
            SetProp(props, PROP_HEXT, Math.Min(maxW, (int)(wIn * dpi)));
            SetProp(props, PROP_VEXT, Math.Min(maxH, (int)(hIn * dpi)));

            int bMax = GetMax(props, PROP_BRIGHT, 1000);
            SetProp(props, PROP_BRIGHT, (int)Math.Round(tbBright.Value * bMax * 0.15));

            dynamic dlg = Com("WIA.CommonDialog");
            dynamic img = dlg.ShowTransfer(item, FORMAT_BMP, false);
            if (img == null) { SetStatus("Сканирование отменено."); return; }

            byte[] data = (byte[])img.FileData.BinaryData;
            Bitmap bmp;
            using (var ms = new MemoryStream(data))
            using (var raw = new Bitmap(ms))
                bmp = To24bpp(raw);
            bmp.SetResolution(dpi, dpi);

            pages.Add(new ScanPage { Image = bmp, Dpi = dpi });
            dirty = true;
            RefreshList(pages.Count - 1);
            SetStatus(string.Format("Страница {0} готова. Положите следующую и нажмите «Сканировать» или сохраните документ.", pages.Count));
        }
        catch (COMException ex) { ShowComError(ex); }
        catch (Exception ex)
        {
            var inner = ex.InnerException as COMException;
            if (inner != null) ShowComError(inner);
            else { SetStatus("Ошибка: " + ex.Message); Error("Не удалось отсканировать", ex.Message); }
        }
        finally
        {
            UseWaitCursor = false;
            btnScan.Enabled = true;
            btnScan.Text = "Сканировать";
            btnScan.BackColor = Theme.Accent;
        }
    }

    void ShowComError(COMException ex)
    {
        string msg;
        switch ((uint)ex.ErrorCode)
        {
            case 0x80210006: msg = "Сканер занят. Подождите пару секунд и попробуйте снова."; break;
            case 0x80210005: msg = "Сканер выключен или отключён. Проверьте питание и USB-кабель."; break;
            case 0x8021000A: msg = "Нет связи со сканером. Переподключите USB-кабель и нажмите кнопку обновления."; break;
            case 0x80210003: msg = "В сканере нет бумаги."; break;
            case 0x80210016: msg = "Открыта крышка сканера. Закройте её и попробуйте снова."; break;
            case 0x80210064: SetStatus("Сканирование отменено."); return;
            default: msg = "Сканер сообщил об ошибке (код 0x" + ex.ErrorCode.ToString("X8") + "). Попробуйте ещё раз или переподключите принтер."; break;
        }
        SetStatus(msg);
        Warn("Сканер", msg);
    }

    static Bitmap To24bpp(Image src)
    {
        var b = new Bitmap(src.Width, src.Height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(b))
        {
            g.Clear(Color.White);
            g.DrawImage(src, 0, 0, src.Width, src.Height);
        }
        return b;
    }

    // ------------------------------------------------------------------ страницы
    void RefreshList(int select)
    {
        lv.BeginUpdate();
        lv.Items.Clear();
        thumbs.Images.Clear();
        for (int i = 0; i < pages.Count; i++)
        {
            thumbs.Images.Add(MakeThumb(pages[i].Preview));
            lv.Items.Add(new ListViewItem("Страница " + (i + 1), i));
        }
        lv.EndUpdate();
        if (select >= 0 && select < pages.Count)
        {
            lv.Items[select].Selected = true;
            lv.Items[select].Focused = true;
            lv.EnsureVisible(select);
        }
        UpdateUi();
    }

    void DrawThumb(object sender, DrawListViewItemEventArgs e)
    {
        var g = e.Graphics;
        var r = e.Bounds;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.FillRectangle(Brushes.White, r);
        bool sel = e.Item.Selected;
        var box = new Rectangle(r.X + S(4), r.Y + S(2), r.Width - S(8), r.Height - S(4));
        if (sel)
            using (var path = RoundRect(box, S(6)))
            using (var bg = new SolidBrush(Theme.AccentLight))
            using (var pen = new Pen(Theme.Accent, S(2)))
            { g.FillPath(bg, path); g.DrawPath(pen, path); }
        int textH = S(20);
        int ih = Math.Min(thumbs.ImageSize.Height, box.Height - S(10) - textH);
        int iw = (int)(thumbs.ImageSize.Width * (double)ih / thumbs.ImageSize.Height);
        int ix = r.X + (r.Width - iw) / 2, iy = box.Y + S(6);
        if (e.Item.ImageIndex >= 0 && e.Item.ImageIndex < thumbs.Images.Count)
            g.DrawImage(thumbs.Images[e.Item.ImageIndex], ix, iy, iw, ih);
        using (var f = new Font("Segoe UI", 9f, sel ? FontStyle.Bold : FontStyle.Regular))
            TextRenderer.DrawText(g, e.Item.Text, f, new Rectangle(r.X, iy + ih + S(2), r.Width, r.Bottom - (iy + ih + S(2))),
                                  sel ? Theme.Accent : Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.EndEllipsis);
    }

    Bitmap MakeThumb(Bitmap src)
    {
        int W = thumbs.ImageSize.Width, H = thumbs.ImageSize.Height;
        var t = new Bitmap(W, H);
        using (var g = Graphics.FromImage(t))
        {
            g.Clear(Color.White);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            double k = Math.Min((double)(W - 4) / src.Width, (double)(H - 4) / src.Height);
            int w = (int)(src.Width * k), h = (int)(src.Height * k);
            int x = (W - w) / 2, y = (H - h) / 2;
            g.DrawImage(src, x, y, w, h);
            using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, x, y, w - 1, h - 1);
        }
        return t;
    }

    List<int> Selected()
    {
        var r = new List<int>();
        foreach (int i in lv.SelectedIndices) r.Add(i);
        r.Sort();
        return r;
    }

    void Rotate(RotateFlipType t)
    {
        var sel = Selected();
        if (sel.Count == 0) return;
        foreach (int i in sel) { pages[i].Image.RotateFlip(t); pages[i].Reset(); }
        dirty = true;
        RefreshList(sel[0]);
    }

    void MovePage(int dir)
    {
        var sel = Selected();
        if (sel.Count != 1) return;
        int i = sel[0], j = i + dir;
        if (j < 0 || j >= pages.Count) return;
        var tmp = pages[i]; pages[i] = pages[j]; pages[j] = tmp;
        dirty = true;
        RefreshList(j);
    }

    void DeleteSelected()
    {
        var sel = Selected();
        if (sel.Count == 0) return;
        if (sel.Count > 1 && !Ask("Удалить " + sel.Count + " " + Plural(sel.Count, "страницу", "страницы", "страниц") + "?")) return;
        for (int k = sel.Count - 1; k >= 0; k--) { pages[sel[k]].Dispose(); pages.RemoveAt(sel[k]); }
        dirty = pages.Count > 0;
        RefreshList(Math.Min(sel[0], pages.Count - 1));
        SetStatus(pages.Count == 0 ? "Все страницы удалены." : "Страница удалена.");
    }

    void NewDocument()
    {
        if (pages.Count == 0) return;
        if (dirty && !Ask("Страницы ещё не сохранены. Начать новый документ и удалить их?")) return;
        foreach (var p in pages) p.Dispose();
        pages.Clear();
        dirty = false;
        RefreshList(-1);
        SetStatus("Новый документ. Положите лист на стекло и нажмите «Сканировать».");
    }

    // ------------------------------------------------------------------ сохранение
    static string ScanFolder()
    {
        string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Сканы");
        try { Directory.CreateDirectory(d); } catch { }
        return d;
    }
    static string DefaultName() { return "Скан " + DateTime.Now.ToString("yyyy-MM-dd HH-mm"); }

    bool SavePdf()
    {
        if (pages.Count == 0) return false;
        using (var dlg = new SaveFileDialog { Title = "Сохранить PDF", Filter = "Документ PDF (*.pdf)|*.pdf",
                                              FileName = DefaultName() + ".pdf", InitialDirectory = ScanFolder() })
        {
            if (dlg.ShowDialog(this) != DialogResult.OK) return false;
            try
            {
                UseWaitCursor = true;
                PdfWriter.Write(dlg.FileName, pages);
                dirty = false;
                UpdateUi();
                SetStatus("Сохранено: " + dlg.FileName);
                OfferOpen(dlg.FileName);
                return true;
            }
            catch (Exception ex) { Error("Не удалось сохранить PDF", ex.Message); return false; }
            finally { UseWaitCursor = false; }
        }
    }

    void SaveImages()
    {
        if (pages.Count == 0) return;
        var sel = Selected();
        if (sel.Count <= 1) { sel.Clear(); for (int i = 0; i < pages.Count; i++) sel.Add(i); }
        using (var dlg = new SaveFileDialog { Title = sel.Count == 1 ? "Сохранить картинку" : "Сохранить картинки (" + sel.Count + " шт.)",
                                              Filter = "JPEG — меньше размер (*.jpg)|*.jpg|PNG — без потери качества (*.png)|*.png",
                                              FileName = DefaultName() + ".jpg", InitialDirectory = ScanFolder() })
        {
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                UseWaitCursor = true;
                bool png = dlg.FilterIndex == 2;
                string dir = Path.GetDirectoryName(dlg.FileName);
                string baseName = Path.GetFileNameWithoutExtension(dlg.FileName);
                string ext = png ? ".png" : ".jpg";
                string first = null;
                for (int k = 0; k < sel.Count; k++)
                {
                    string f = sel.Count == 1 ? Path.Combine(dir, baseName + ext)
                                              : Path.Combine(dir, baseName + " (" + (k + 1) + ")" + ext);
                    if (png) pages[sel[k]].Image.Save(f, ImageFormat.Png);
                    else File.WriteAllBytes(f, PdfWriter.Jpeg(pages[sel[k]].Image, 92));
                    if (first == null) first = f;
                }
                dirty = false;
                UpdateUi();
                SetStatus("Сохранено " + sel.Count + " " + Plural(sel.Count, "файл", "файла", "файлов") + " в " + dir);
                OfferOpen(first);
            }
            catch (Exception ex) { Error("Не удалось сохранить", ex.Message); }
            finally { UseWaitCursor = false; }
        }
    }

    void OfferOpen(string file)
    {
        if (Quiet) return;
        if (MessageBox.Show(this, "Файл сохранён:\n" + file + "\n\nПоказать его в папке?", "Готово",
                            MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
            System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + file + "\"");
    }

    // ------------------------------------------------------------------ печать
    void PrintPages()
    {
        if (pages.Count == 0) return;
        int idx = 0;
        var doc = new PrintDocument { DocumentName = "Скан" };
        doc.BeginPrint += delegate { idx = 0; };
        doc.PrintPage += (s, e) =>
        {
            var pg = pages[idx];
            Rectangle m = e.MarginBounds;
            double wIn = pg.Image.Width * 100.0 / pg.Dpi, hIn = pg.Image.Height * 100.0 / pg.Dpi; // в сотых дюйма
            double k = Math.Min(1.0, Math.Min(m.Width / wIn, m.Height / hIn));
            int w = (int)(wIn * k), h = (int)(hIn * k);
            e.Graphics.DrawImage(pg.Image, m.Left + (m.Width - w) / 2, m.Top, w, h);
            idx++;
            e.HasMorePages = idx < pages.Count;
        };
        using (var pd = new PrintDialog { Document = doc, UseEXDialog = true })
        {
            if (pd.ShowDialog(this) != DialogResult.OK) return;
            try { doc.Print(); SetStatus("Отправлено на печать."); }
            catch (Exception ex) { Error("Не удалось напечатать", ex.Message); }
        }
    }

    // ------------------------------------------------------------------ диалоги и клавиши
    bool Ask(string q)
    {
        if (Quiet) return true;
        return MessageBox.Show(this, q, "Сканер", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
    }
    void Warn(string title, string msg) { if (!Quiet) MessageBox.Show(this, msg, title, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    void Error(string title, string msg) { if (!Quiet) MessageBox.Show(this, msg, title, MessageBoxButtons.OK, MessageBoxIcon.Error); }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.S: SavePdf(); return true;
            case Keys.Control | Keys.P: PrintPages(); return true;
            case Keys.Control | Keys.L: Rotate(RotateFlipType.Rotate270FlipNone); return true;
            case Keys.Control | Keys.R: Rotate(RotateFlipType.Rotate90FlipNone); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!Quiet && dirty && pages.Count > 0)
        {
            var r = MessageBox.Show(this, "Отсканированные страницы не сохранены.\n\nСохранить их в PDF перед выходом?", "Сканер",
                                    MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
            if (r == DialogResult.Cancel || (r == DialogResult.Yes && !SavePdf())) { e.Cancel = true; return; }
        }
        base.OnFormClosing(e);
    }

    // ------------------------------------------------------------------ служебные режимы
    // Scanner.exe --selftest <файл.pdf>            : отсканировать страницу в 75 DPI и сохранить PDF
    // Scanner.exe --shot <файл.png> <ш> <в> [demo] : снимок окна заданного размера (проверка вёрстки)
    static int SelfTest(string pdf)
    {
        Quiet = true;
        var f = new MainForm();
        f.CreateControl();
        f.LoadDevices();
        f.cbQuality.SelectedIndex = 0;
        f.DoScan();
        string log = f.stText.Text;
        if (f.pages.Count > 0) PdfWriter.Write(pdf, f.pages);
        File.WriteAllText(pdf + ".log.txt", log + "\r\npages=" + f.pages.Count);
        return f.pages.Count > 0 ? 0 : 1;
    }

    static int Shot(string png, int w, int h, bool demo)
    {
        Quiet = true;
        var f = new MainForm { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false };
        f.Size = new Size(w, h);
        if (demo)
        {
            for (int n = 0; n < 3; n++)
            {
                var b = new Bitmap(620, 876, PixelFormat.Format24bppRgb);
                using (var g = Graphics.FromImage(b))
                {
                    g.Clear(Color.White);
                    using (var fnt = new Font("Times New Roman", 20f, FontStyle.Bold)) g.DrawString("Документ, стр. " + (n + 1), fnt, Brushes.Black, 60, 60);
                    for (int y = 130; y < 800; y += 22) g.FillRectangle(Brushes.Gray, 60, y, (y * 37 % 200) + 300, 6);
                }
                f.pages.Add(new ScanPage { Image = b, Dpi = 75 });
            }
            f.dirty = true;
            f.RefreshList(1);
        }
        f.Show();
        for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(50); }
        using (var bmp = new Bitmap(f.Width, f.Height))
        {
            f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
            bmp.Save(png, ImageFormat.Png);
        }
        File.WriteAllText(png + ".txt", "actual=" + f.Width + "x" + f.Height + " min=" + f.MinimumSize.Width + "x" + f.MinimumSize.Height);
        f.dirty = false;
        f.Close();
        return 0;
    }

    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    [STAThread]
    static int Main(string[] args)
    {
        try { SetProcessDPIAware(); } catch { }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (args.Length == 2 && args[0] == "--selftest") return SelfTest(args[1]);
        if (args.Length >= 4 && args[0] == "--shot")
            return Shot(args[1], int.Parse(args[2]), int.Parse(args[3]), args.Length > 4 && args[4] == "demo");
        Application.ThreadException += (s, e) =>
            MessageBox.Show("Произошла ошибка: " + e.Exception.Message, "Сканер", MessageBoxButtons.OK, MessageBoxIcon.Error);
        Application.Run(new MainForm());
        return 0;
    }
}

// ======================================================================= PDF
// Минимальный генератор PDF: каждая страница – JPEG-картинка нужного физического размера.
static class PdfWriter
{
    public static byte[] Jpeg(Bitmap bmp, long quality)
    {
        ImageCodecInfo codec = null;
        foreach (var c in ImageCodecInfo.GetImageEncoders()) if (c.MimeType == "image/jpeg") codec = c;
        var ep = new EncoderParameters(1);
        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
        using (var ms = new MemoryStream()) { bmp.Save(ms, codec, ep); return ms.ToArray(); }
    }

    public static void Write(string path, List<ScanPage> pages)
    {
        var inv = CultureInfo.InvariantCulture;
        int n = pages.Count;
        int total = 2 + 3 * n;
        var off = new long[total + 1];
        string tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create))
        {
            Action<string> w = s => { var b = Encoding.ASCII.GetBytes(s); fs.Write(b, 0, b.Length); };
            w("%PDF-1.4\n");
            fs.Write(new byte[] { 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A }, 0, 6);

            off[1] = fs.Position;
            w("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
            var kids = new StringBuilder();
            for (int i = 0; i < n; i++) kids.Append((3 + 3 * i) + " 0 R ");
            off[2] = fs.Position;
            w("2 0 obj\n<< /Type /Pages /Kids [" + kids + "] /Count " + n + " >>\nendobj\n");

            for (int i = 0; i < n; i++)
            {
                int pObj = 3 + 3 * i, cObj = 4 + 3 * i, iObj = 5 + 3 * i;
                var bmp = pages[i].Image;
                double dpi = pages[i].Dpi > 0 ? pages[i].Dpi : 200;
                string wpt = (bmp.Width * 72.0 / dpi).ToString("0.##", inv);
                string hpt = (bmp.Height * 72.0 / dpi).ToString("0.##", inv);
                byte[] jpg = Jpeg(bmp, 85);

                off[pObj] = fs.Position;
                w(pObj + " 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " + wpt + " " + hpt + "] " +
                  "/Resources << /XObject << /Im0 " + iObj + " 0 R >> >> /Contents " + cObj + " 0 R >>\nendobj\n");

                string content = "q " + wpt + " 0 0 " + hpt + " 0 0 cm /Im0 Do Q";
                off[cObj] = fs.Position;
                w(cObj + " 0 obj\n<< /Length " + content.Length + " >>\nstream\n" + content + "\nendstream\nendobj\n");

                off[iObj] = fs.Position;
                w(iObj + " 0 obj\n<< /Type /XObject /Subtype /Image /Width " + bmp.Width + " /Height " + bmp.Height +
                  " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length " + jpg.Length + " >>\nstream\n");
                fs.Write(jpg, 0, jpg.Length);
                w("\nendstream\nendobj\n");
            }

            long xref = fs.Position;
            w("xref\n0 " + (total + 1) + "\n0000000000 65535 f \n");
            for (int i = 1; i <= total; i++) w(off[i].ToString("0000000000") + " 00000 n \n");
            w("trailer\n<< /Size " + (total + 1) + " /Root 1 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
        }
        // Файл заменяется только после успешной записи — старый PDF не испортится при ошибке.
        if (File.Exists(path)) File.Delete(path);
        File.Move(tmp, path);
    }
}
