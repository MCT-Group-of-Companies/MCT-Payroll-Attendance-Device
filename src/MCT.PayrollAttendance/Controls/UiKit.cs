using System.Globalization;
using MCT.PayrollAttendance.Configuration;

namespace MCT.PayrollAttendance.Controls;

/// <summary>Small building blocks and text formats shared by the payroll screens.</summary>
public static class UiKit
{
    private static readonly string[] TimeFormats = ["H:mm", "HH:mm", "h:mm tt", "h:mmtt", "h tt"];

    public static string Peso(decimal amount) => amount < 0m
        ? string.Create(CultureInfo.InvariantCulture, $"-₱{-amount:N2}")
        : string.Create(CultureInfo.InvariantCulture, $"₱{amount:N2}");

    public static string Date(DateOnly date) => date.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);

    /// <summary>One quoted CSV cell. Text that a spreadsheet would run as a formula is made plain text.</summary>
    public static string Csv(string? value)
    {
        string text = value ?? string.Empty;
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@')
        {
            text = "'" + text;
        }
        return $"\"{text.Replace("\"", "\"\"")}\"";
    }

    public static string Csv(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    public static bool TryParseNumber(string? text, out decimal value) =>
        decimal.TryParse(text?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out value);

    public static bool TryParseTime(string? text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text?.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    /// <summary>Button for a screen that turns it on and off by itself.</summary>
    public static AppButton PlainButton(string text, AppButtonVariant variant, int height = 40)
    {
        float fontSize = height <= 34 ? 10.5f : 11f;
        var font = AppTheme.Typography.CreateFont(fontSize, FontStyle.Bold);
        return new AppButton
        {
            Variant = variant,
            Text = text,
            Font = font,
            Size = new Size(TextRenderer.MeasureText(text, font).Width + 38, height),
            Margin = new Padding(0, 0, 10, 0)
        };
    }

    /// <summary>Changes a button's text and its width to fit.</summary>
    public static void SetText(AppButton button, string text)
    {
        if (button.Text != text)
        {
            button.Text = text;
            button.Width = TextRenderer.MeasureText(text, button.Font).Width + 38;
        }
    }

    /// <summary>Button that ignores further clicks until its work is done.</summary>
    public static AppButton Button(string text, AppButtonVariant variant, Func<Task> onClick, int height = 40)
    {
        AppButton button = PlainButton(text, variant, height);
        button.Click += async (_, _) =>
        {
            button.Enabled = false;
            try
            {
                await onClick();
            }
            finally
            {
                if (!button.IsDisposed)
                {
                    button.Enabled = true;
                }
            }
        };
        return button;
    }

    public static AppButton Button(string text, AppButtonVariant variant, Action onClick, int height = 40) =>
        Button(text, variant, () =>
        {
            onClick();
            return Task.CompletedTask;
        }, height);

    public static FlowLayoutPanel Row(params Control?[] controls)
    {
        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        row.Controls.AddRange(controls.OfType<Control>().ToArray());
        return row;
    }

    /// <summary>Page action bar: one control on the left, the rest on the right.</summary>
    public static Panel ActionBar(Control? left, params Control?[] right)
    {
        var bar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 52,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 0, AppTheme.Spacing.PagePadding, 8)
        };
        FlowLayoutPanel actions = Row(right);
        actions.Dock = DockStyle.Right;
        bar.Controls.Add(actions);
        if (left is not null)
        {
            left.Location = new Point(AppTheme.Spacing.PagePadding, 0);
            bar.Controls.Add(left);
        }
        return bar;
    }

    public static AppTextBox Field(string label, string value = "", string placeholder = "") => new()
    {
        LabelText = label,
        Text = value,
        PlaceholderText = placeholder,
        BoxFillColor = AppTheme.Colors.SurfaceWhite,
        DefaultBorderColor = AppTheme.Colors.BorderInput,
        CornerRadius = AppTheme.Radii.InputLarge,
        Dock = DockStyle.Fill,
        Height = 76,
        Margin = new Padding(6, 4, 6, 4)
    };

    public static FilterDropdown Dropdown(IEnumerable<string> items, string? selected = null)
    {
        var dropdown = new FilterDropdown { Dock = DockStyle.Top, Height = 40 };
        dropdown.SetItems(items, selected);
        return dropdown;
    }

    public static AntdUI.DatePicker DatePicker(DateOnly? value, bool allowClear = false, string placeholder = "Select date") => new()
    {
        Format = "MMM d, yyyy",
        Value = value?.ToDateTime(TimeOnly.MinValue),
        AllowClear = allowClear,
        PlaceholderText = placeholder,
        Radius = AppTheme.Radii.InputLarge,
        BorderWidth = 1f,
        BorderColor = AppTheme.Colors.BorderInput,
        BorderHover = AppTheme.Colors.PrimarySolid,
        BorderActive = AppTheme.Colors.PrimaryFocus,
        BackColor = AppTheme.Colors.SurfaceWhite,
        ForeColor = AppTheme.Colors.TextDark,
        Font = AppTheme.Typography.CreateFont(11f, FontStyle.Regular),
        WaveSize = 0,
        Dock = DockStyle.Top,
        Height = 40
    };

    public static DateOnly ValueOf(AntdUI.DatePicker picker, DateOnly? fallback = null) =>
        picker.Value.HasValue
            ? DateOnly.FromDateTime(picker.Value.Value.Date)
            : (fallback ?? DateOnly.FromDateTime(DateTime.Today));

    public static TableLayoutPanel Labeled(string label, Control input)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Height = 76,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(6, 4, 6, 4),
            BackColor = Color.Transparent
        };
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        input.Margin = new Padding(0);
        panel.Controls.Add(Text(label, AppTheme.Typography.Label(), AppTheme.Colors.TextPrimary), 0, 0);
        panel.Controls.Add(input, 0, 1);
        return panel;
    }

    public static RoundedPanel RoundedListCard(ListBox listBox, DockStyle dock = DockStyle.Fill, int height = 0)
    {
        listBox.BorderStyle = BorderStyle.None;
        listBox.IntegralHeight = false;
        listBox.BackColor = AppTheme.Colors.SurfaceWhite;
        listBox.Dock = DockStyle.Fill;

        var card = new RoundedPanel
        {
            Dock = dock,
            CornerRadius = AppTheme.Radii.InputLarge,
            BackColor = AppTheme.Colors.SurfaceWhite,
            BorderColor = AppTheme.Colors.BorderInput,
            BorderThickness = 1f,
            Padding = new Padding(12, 8, 12, 8)
        };
        if (height > 0)
        {
            card.Height = height;
        }
        card.Controls.Add(listBox);
        return card;
    }

    public static Label Text(string text, Font font, Color color, ContentAlignment align = ContentAlignment.MiddleLeft) => new()
    {
        Text = text,
        Font = font,
        ForeColor = color,
        Dock = DockStyle.Fill,
        TextAlign = align,
        Margin = new Padding(0),
        UseCompatibleTextRendering = true,
        UseMnemonic = false,
        BackColor = Color.Transparent
    };

    /// <summary>Two columns of modal inputs; a null cell lets the one before it span the row.</summary>
    public static TableLayoutPanel FormGrid(params (Control Left, Control? Right)[] rows)
    {
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            BackColor = Color.Transparent
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        for (int i = 0; i < rows.Length; i++)
        {
            grid.Controls.Add(rows[i].Left, 0, i);
            if (rows[i].Right is { } right)
            {
                grid.Controls.Add(right, 1, i);
            }
            else
            {
                grid.SetColumnSpan(rows[i].Left, 2);
            }
        }
        return grid;
    }

    /// <summary>Label and amount lines, for pay breakdowns.</summary>
    public static TableLayoutPanel Lines(IEnumerable<(string Label, string Value, bool Bold)> lines, float rowHeight = 25f)
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            BackColor = Color.Transparent
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60f));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40f));
        int i = 0;
        foreach (var (label, value, bold) in lines)
        {
            Font font = AppTheme.Typography.CreateFont(9.5f, bold ? FontStyle.Bold : FontStyle.Regular);
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, rowHeight));
            table.Controls.Add(Text(label, font, bold ? AppTheme.Colors.TextDark : AppTheme.Colors.TextSecondary), 0, i);
            table.Controls.Add(Text(value, font, AppTheme.Colors.TextDark, ContentAlignment.MiddleRight), 1, i++);
        }
        return table;
    }

    public static void Info(Control owner, string message, string title) =>
        MessageBox.Show(owner.FindForm(), message, title, MessageBoxButtons.OK, MessageBoxIcon.Information);

    public static void Warn(Control owner, string message, string title = "Check your entry") =>
        MessageBox.Show(owner.FindForm(), message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    /// <summary>Asks where to save, then writes the file. Returns false when cancelled or the file could not be written.</summary>
    public static bool SaveText(Control owner, string fileName, string content)
    {
        using var dialog = new SaveFileDialog { Filter = "CSV files (*.csv)|*.csv", FileName = fileName };
        if (dialog.ShowDialog(owner.FindForm()) != DialogResult.OK)
        {
            return false;
        }

        try
        {
            File.WriteAllText(dialog.FileName, content, System.Text.Encoding.UTF8);
            Info(owner, "The file was saved.", "Export Complete");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn(owner, $"The file could not be saved. Close it if it is open in Excel, then try again.\n\n{ex.Message}", "Export");
            return false;
        }
    }
}
