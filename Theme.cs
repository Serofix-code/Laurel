using System.Runtime.InteropServices;

namespace Laurel;

static class Theme
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window, string app, string ids);

    public static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Laurel");

    static string Setting => Path.Combine(Folder, "theme.txt");

    // dark unless the user turned it off
    public static bool Dark
    {
        get => !File.Exists(Setting) || File.ReadAllText(Setting).Trim() != "light";
        set
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Setting, value ? "dark" : "light");
        }
    }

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

    // ListView column headers ignore colors, so they are drawn here
    public static void Headers(ListView view)
    {
        view.OwnerDraw = true;
        view.DrawItem += (_, e) => e.DrawDefault = true;
        view.DrawSubItem += (_, e) => e.DrawDefault = true;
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
