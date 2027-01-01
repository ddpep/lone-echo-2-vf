using System;
using System.Drawing;
using System.Windows.Forms;

namespace Le2Fr.App;

/// <summary>Flat rounded-ish button in the Lone Echo palette, with hover and disabled states.</summary>
sealed class FlatButton : Button
{
    public Color BackColorIdle = Color.FromArgb(22, 48, 60);
    public Color BackColorHover = Color.FromArgb(30, 66, 82);
    public Color BackColorDisabled = Color.FromArgb(18, 30, 36);
    public Color ForeColorIdle = Color.FromArgb(214, 236, 244);
    public Color BorderColor = Color.FromArgb(58, 200, 224);

    bool hover;
    bool down;

    public FlatButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Font = new Font("Segoe UI Semibold", 10F, FontStyle.Bold);
        Cursor = Cursors.Hand;
        UseVisualStyleBackColor = false;
        TabStop = false;
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs mevent) { down = true; Invalidate(); base.OnMouseDown(mevent); }
    protected override void OnMouseUp(MouseEventArgs mevent) { down = false; Invalidate(); base.OnMouseUp(mevent); }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.Clear(Parent?.BackColor ?? BackColorIdle);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        Color fill = !Enabled ? BackColorDisabled : down ? BackColorHover : hover ? BackColorHover : BackColorIdle;
        using (var path = Rounded(rect, 8))
        using (var br = new SolidBrush(fill))
        using (var pen = new Pen(Enabled ? BorderColor : Color.FromArgb(40, 54, 62), 1.2f))
        {
            g.FillPath(br, path);
            if (hover || down) { using (var glow = new Pen(Color.FromArgb(120, BorderColor), 2f)) g.DrawPath(glow, path); }
            g.DrawPath(pen, path);
        }

        TextRenderer.DrawText(g, Text, Font, rect,
            Enabled ? ForeColorIdle : Color.FromArgb(96, 112, 122),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

        if (Focused && ShowFocusCues)
            using (var fp = new Pen(Color.FromArgb(180, 230, 240), 1f))
            using (var p2 = Rounded(Rectangle.Inflate(rect, -4, -4), 6))
                g.DrawPath(fp, p2);
    }

    static System.Drawing.Drawing2D.GraphicsPath Rounded(Rectangle r, int radius)
    {
        var path = new System.Drawing.Drawing2D.GraphicsPath();
        int d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
