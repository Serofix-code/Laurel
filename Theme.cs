using System.Runtime.InteropServices;

namespace Laurel;

static class Theme
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window, string app, string ids);

    static bool Dark => Settings.Current.Dark;

    static Color Back => Dark ? Color.FromArgb(27, 31, 38) : SystemColors.Window;
    static Color Bar => Dark ? Color.FromArgb(38, 44, 54) : SystemColors.Control;
    static Color Fore => Dark ? Color.FromArgb(220, 224, 230) : SystemColors.WindowText;

    public static void Apply(Form form)
    {
        int dark = Dark ? 1 : 0;
        DwmSetWindowAttribute(form.Handle, 20, ref dark, sizeof(int));
        form.BackColor = Bar;
        form.ForeColor = Fore;
        foreach (Control c in form.Controls) Paint(c);
    }

    public static void Apply(Control root)
    {
        root.ForeColor = Fore;
        root.BackColor = Bar;
        foreach (Control c in root.Controls) Paint(c);
    }

    // ListView column headers ignore colors, so they are drawn here
    public static void Headers(ListView view)
    {
        view.OwnerDraw = true;
        // Windows paints hovered rows with black text, so all but the first column are drawn here
        view.DrawSubItem += (_, e) =>
        {
            if (e.ColumnIndex == 0) { e.DrawDefault = true; return; }
            using var back = new SolidBrush(e.Item.Selected ? (Dark ? Color.FromArgb(52, 72, 100) : SystemColors.Highlight) : Back);
            e.Graphics.FillRectangle(back, e.Bounds);
            var color = e.Item.ForeColor == Color.Gray ? Color.Gray
                : e.Item.Selected && !Dark ? SystemColors.HighlightText : Fore;
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, view.Font, Rectangle.Inflate(e.Bounds, -4, 0), color,
                TextFormatFlags.WordBreak | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        };
        view.DrawColumnHeader += (_, e) =>
        {
            using var brush = new SolidBrush(Bar);
            e.Graphics.FillRectangle(brush, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, view.Font, Rectangle.Inflate(e.Bounds, -6, 0), Fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        };
    }

    static void Paint(Control c)
    {
        c.ForeColor = Fore;
        switch (c)
        {
            case Button b:
                b.FlatStyle = FlatStyle.Flat;
                b.BackColor = Bar;
                break;
            case DataGridView grid:
                grid.BackgroundColor = Back;
                grid.GridColor = Bar;
                grid.EnableHeadersVisualStyles = false;
                grid.ColumnHeadersDefaultCellStyle.BackColor = Bar;
                grid.ColumnHeadersDefaultCellStyle.ForeColor = Fore;
                grid.DefaultCellStyle.BackColor = Back;
                grid.DefaultCellStyle.ForeColor = Fore;
                break;
            case FlowLayoutPanel or Label or CheckBox:
                c.BackColor = Bar;
                break;
            default:
                c.BackColor = Back;
                break;
        }
        if (c is ListView or DataGridView or ComboBox)
            SetWindowTheme(c.Handle, Dark ? (c is ComboBox ? "DarkMode_CFD" : "DarkMode_Explorer") : "Explorer", null);
        foreach (Control child in c.Controls) Paint(child);
        c.Invalidate();
    }
}
