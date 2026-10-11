namespace Stupidit.Console;

static class Ui
{
    public static readonly Font Font = new("Microsoft YaHei UI", 9.5f);
    public static readonly Color Ink = Color.FromArgb(31, 27, 22);
    public static readonly Color Side = Color.FromArgb(32, 28, 24);
    public static readonly Color Gold = Color.FromArgb(212, 168, 92);
    public static readonly Color Paper = Color.FromArgb(246, 243, 238);
    public static readonly Color Line = Color.FromArgb(226, 220, 210);
    public static readonly Color Danger = Color.FromArgb(168, 62, 42);

    public static Label TextLabel(string text, bool muted = false)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            ForeColor = muted ? Color.FromArgb(110, 102, 92) : Ink,
            Margin = new Padding(0, 0, 0, 4),
        };
    }

    public static Label ErrorLabel()
    {
        return new Label
        {
            AutoSize = true,
            ForeColor = Danger,
            MaximumSize = new Size(860, 0),
            Margin = new Padding(0, 4, 0, 4),
        };
    }

    public static Button Primary(string text)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            MinimumSize = new Size(88, 34),
            Padding = new Padding(10, 0, 10, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = Ink,
            ForeColor = Color.White,
            Cursor = Cursors.Hand,
        };
        button.FlatAppearance.BorderSize = 0;
        return button;
    }

    public static Button Ghost(string text)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            MinimumSize = new Size(72, 34),
            Padding = new Padding(8, 0, 8, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Ink,
            Cursor = Cursors.Hand,
        };
        button.FlatAppearance.BorderColor = Line;
        return button;
    }

    public static Button DangerButton(string text)
    {
        var button = Ghost(text);
        button.ForeColor = Danger;
        return button;
    }

    public static TextBox Box(int max = 0, bool password = false)
    {
        var box = new TextBox { Width = 280 };
        if (max > 0) box.MaxLength = max;
        if (password) box.UseSystemPasswordChar = true;
        return box;
    }

    public static ComboBox ListBox()
    {
        return new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280 };
    }

    public static DateTimePicker Date(bool optional)
    {
        var picker = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "yyyy-MM-dd",
            Width = 280,
            ShowCheckBox = optional,
        };
        if (optional) picker.Checked = false;
        return picker;
    }

    public static DataGridView Grid()
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoGenerateColumns = false,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.None,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowTemplate = { Height = 32 },
        };
        grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(239, 234, 226);
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Ink;
        grid.ColumnHeadersHeight = 36;
        grid.EnableHeadersVisualStyles = false;
        grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(236, 226, 204);
        grid.DefaultCellStyle.SelectionForeColor = Ink;
        return grid;
    }

    public static DataGridViewTextBoxColumn Column(string header, int weight = 100)
    {
        return new DataGridViewTextBoxColumn
        {
            HeaderText = header,
            FillWeight = weight,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        };
    }

    public static Form Dialog(string title, int width, int height)
    {
        return new Form
        {
            Text = title,
            Font = Font,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            ClientSize = new Size(width, height),
            BackColor = Paper,
        };
    }

    public static bool Confirm(IWin32Window owner, string text)
    {
        return MessageBox.Show(owner, text, "信息系统", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
    }

    public static string Day(DateTimePicker picker)
    {
        if (picker.ShowCheckBox && !picker.Checked) return "";
        return picker.Value.ToString("yyyy-MM-dd");
    }

    public static void SetDay(DateTimePicker picker, string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !DateTime.TryParse(value, out var time))
        {
            if (picker.ShowCheckBox) picker.Checked = false;
            return;
        }
        picker.Value = time;
        if (picker.ShowCheckBox) picker.Checked = true;
    }
}

sealed record Pick(int Id, string Label)
{
    public override string ToString() => Label;
}
