using System.Drawing.Drawing2D;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// Attendance &amp; Timekeeping page with Biometrics CSV import, shift-based Late/Early/OT calculation,
/// and live AttendanceStore persistence.
/// </summary>
public class AttendanceTimekeepingControl : UserControl
{
    private const int PageSize = 10;

    private readonly Label _shiftSummaryLabel;
    private readonly SearchInput _searchInput;
    private readonly FilterDropdown _companyFilter;
    private readonly StyledDataGridView _grid;
    private readonly EmptyState _emptyState;
    private readonly PaginationBar _pagination;
    private string _selectedCompany = "All Companies";
    private int _currentPage = 1;

    public AttendanceTimekeepingControl()
    {
        DoubleBuffered = true;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Dock = DockStyle.Fill;
        Padding = new Padding(0, 8, 0, 12);

        // Top Action Bar: Shift info + Download Template + Import Biometrics CSV
        var actionBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 46,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 2, AppTheme.Spacing.PagePadding, 6)
        };

        _shiftSummaryLabel = new Label
        {
            Dock = DockStyle.Left,
            AutoSize = false,
            Width = 520,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true
        };

        var actionFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent
        };

        var btnTemplate = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Download CSV Template",
            Size = new Size(184, 36),
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            Margin = new Padding(0, 0, 10, 0)
        };
        btnTemplate.Click += (_, _) => DownloadCsvTemplate();

        var btnImportCsv = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = AppTheme.Radii.Button,
            Text = "Import Biometrics CSV",
            Size = new Size(184, 36),
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold)
        };
        btnImportCsv.Click += (_, _) => ImportBiometricsCsv();

        actionFlow.Controls.Add(btnTemplate);
        actionFlow.Controls.Add(btnImportCsv);
        actionBar.Controls.Add(actionFlow);
        actionBar.Controls.Add(_shiftSummaryLabel);

        // Toolbar (SearchInput + 164x40 FilterDropdown)
        var toolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 58,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 6, AppTheme.Spacing.PagePadding, 12)
        };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 164f + AppTheme.Spacing.PagePadding));

        _searchInput = new SearchInput
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 14, 0),
            PlaceholderText = "Search for employee, location, or status..."
        };
        _searchInput.SearchTextChanged += (_, _) =>
        {
            _currentPage = 1;
            BindRows();
        };

        _companyFilter = new FilterDropdown
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0)
        };
        _companyFilter.SetItems(["All Companies", "MCT Hotel", "MCT Corp", "MCT Tech", "MCT Logistics"], "All Companies");
        _companyFilter.SelectedItemChanged += (_, company) =>
        {
            _selectedCompany = company;
            _currentPage = 1;
            BindRows();
        };

        toolbar.Controls.Add(_searchInput, 0, 0);
        toolbar.Controls.Add(_companyFilter, 1, 0);

        // Table + EmptyState host
        var gridHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceWhite
        };

        // StyledDataGridView (#4DA2FF 56px header per Figma 445:2072)
        _grid = new StyledDataGridView
        {
            Dock = DockStyle.Fill,
            HeaderBackColor = AppTheme.Colors.PrimarySolid,
            HeaderForeColor = Color.White,
            ColumnHeadersHeight = AppTheme.Spacing.TableHeaderCompactHeight,
            ReadOnly = true
        };

        _grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = AppTheme.Colors.SurfaceWhite,
            ForeColor = AppTheme.Colors.TextPrimary,
            SelectionBackColor = AppTheme.Colors.SurfaceInput,
            SelectionForeColor = AppTheme.Colors.TextPrimary,
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Regular)
        };

        var colName = new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "NAME", FillWeight = 21 };
        var colDate = new DataGridViewTextBoxColumn { Name = "StartDate", HeaderText = "START DATE", FillWeight = 12 };
        var colClockAm = new DataGridViewTextBoxColumn { Name = "ClockWindowAm", HeaderText = "CLOCK IN - CLOCK OUT (AM)", FillWeight = 17 };
        var colClockPm = new DataGridViewTextBoxColumn { Name = "ClockWindowPm", HeaderText = "CLOCK IN - CLOCK OUT (PM)", FillWeight = 17 };
        var colOvertime = new DataGridViewTextBoxColumn { Name = "Overtime", HeaderText = "OVERTIME", FillWeight = 10 };
        var colLocation = new DataGridViewTextBoxColumn { Name = "Location", HeaderText = "LOCATION", FillWeight = 14 };
        var colStatus = new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "STATUS", FillWeight = 9 };
        foreach (var col in new[] { colDate, colClockAm, colClockPm, colOvertime, colLocation, colStatus })
        {
            col.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        }
        _grid.HandleCreated += (_, _) => _grid.ClearSelection();

        _grid.Columns.AddRange(colName, colDate, colClockAm, colClockPm, colOvertime, colLocation, colStatus);
        _grid.CellPainting += Grid_CellPainting;
        _grid.CellClick += Grid_CellClick;
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && _grid.Rows[e.RowIndex].Tag is AttendanceRecord rec)
            {
                OpenAttendanceDetails(rec);
            }
        };

        _emptyState = new EmptyState
        {
            Title = "No attendance records found",
            Description = "Try clearing your search query, switching the company filter, or importing a biometrics CSV.",
            ActionText = "Reset filters",
            Visible = false
        };
        _emptyState.ActionClicked += (_, _) =>
        {
            _searchInput.Clear();
            _companyFilter.SelectedItem = "All Companies";
            _selectedCompany = "All Companies";
            _currentPage = 1;
            BindRows();
        };

        gridHost.Controls.Add(_grid);
        gridHost.Controls.Add(_emptyState);

        _pagination = new PaginationBar
        {
            Dock = DockStyle.Bottom,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 8, AppTheme.Spacing.PagePadding, 0),
            TotalPages = 1,
            CurrentPage = 1
        };
        _pagination.PageChanged += (_, page) =>
        {
            _currentPage = page;
            BindRows();
        };

        Controls.Add(gridHost);
        Controls.Add(toolbar);
        Controls.Add(actionBar);
        Controls.Add(_pagination);

        AttendanceStore.Shared.AttendanceChanged += OnStoreChanged;
        Disposed += (_, _) => AttendanceStore.Shared.AttendanceChanged -= OnStoreChanged;

        BindRows();
    }

    private void OnStoreChanged(object? sender, EventArgs e)
    {
        if (InvokeRequired)
        {
            BeginInvoke(BindRows);
            return;
        }
        BindRows();
    }

    private void ImportBiometricsCsv()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Import Biometrics Attendance CSV",
            Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        try
        {
            var result = AttendanceCsvImportService.ImportFromFile(dialog.FileName, ShiftScheduleConfig.Standard);
            if (result.ImportedCount == 0)
            {
                string warningMsg = result.Warnings.Count > 0
                    ? string.Join(Environment.NewLine, result.Warnings.Take(5))
                    : "No valid attendance rows were found in the selected CSV file.";
                MessageBox.Show(FindForm(), warningMsg, "CSV Import Failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var existingCount = AttendanceStore.Shared.GetAll().Count;
            if (existingCount > 0)
            {
                var choice = MessageBox.Show(
                    FindForm(),
                    $"Parsed {result.ImportedCount} attendance record(s) from '{Path.GetFileName(dialog.FileName)}'.\n\n" +
                    "Yes = Replace existing attendance records\n" +
                    "No = Merge / update with existing records\n" +
                    "Cancel = Abort import",
                    "Import Mode",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Question);

                if (choice == DialogResult.Cancel)
                {
                    return;
                }
                if (choice == DialogResult.Yes)
                {
                    AttendanceStore.Shared.ReplaceAll(result.Records);
                }
                else
                {
                    AttendanceStore.Shared.Merge(result.Records);
                }
            }
            else
            {
                AttendanceStore.Shared.ReplaceAll(result.Records);
            }

            _currentPage = 1;
            BindRows();

            string summary = $"Successfully imported {result.ImportedCount} attendance record(s).";
            if (result.SkippedCount > 0)
            {
                summary += $"\nSkipped {result.SkippedCount} row(s).";
            }
            if (result.Warnings.Count > 0)
            {
                summary += $"\n\nNotes:\n{string.Join(Environment.NewLine, result.Warnings.Take(5))}";
            }
            MessageBox.Show(FindForm(), summary, "Biometrics CSV Imported", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(FindForm(), $"Could not import CSV:\n{ex.Message}", "Import Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void DownloadCsvTemplate()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Save Biometrics Attendance CSV Template",
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"biometrics_attendance_template_{DateTime.Today:yyyyMMdd}.csv"
        };

        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        File.WriteAllText(dialog.FileName, AttendanceCsvImportService.GenerateSampleCsvTemplate());
        MessageBox.Show(
            FindForm(),
            $"Sample biometrics CSV template saved to:\n{dialog.FileName}",
            "Template Saved",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private void Grid_CellClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0 || _grid.Rows[e.RowIndex].Tag is not AttendanceRecord rec)
        {
            return;
        }

        OpenAttendanceDetails(rec);
    }

    private void OpenAttendanceDetails(AttendanceRecord rec)
    {
        using var modal = new EmployeeAttendanceModal(
            rec.Initials,
            rec.EmployeeName,
            rec.Company,
            rec.Role,
            rec.EmployeeId);
        modal.ShowDialog(FindForm());
    }

    private void BindRows()
    {
        var allRecords = AttendanceStore.Shared.GetAll();
        int csvCount = allRecords.Count(r => r.Source == "Biometrics CSV");
        _shiftSummaryLabel.Text = csvCount > 0
            ? $"Shift: 8:00 AM–5:00 PM (5m grace)  ·  {csvCount} imported CSV record(s)"
            : $"Shift: 8:00 AM–5:00 PM (5m grace)  ·  Showing {allRecords.Count} default record(s)";

        string query = _searchInput.Text.Trim();

        var filtered = allRecords.Where(r =>
            (_selectedCompany == "All Companies" || r.Company.Equals(_selectedCompany, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrEmpty(query) ||
             r.EmployeeName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             r.EmployeeId.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             r.Location.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             r.Status.Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();

        int totalPages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)PageSize));
        _currentPage = Math.Max(1, Math.Min(_currentPage, totalPages));

        var pageRows = filtered.Skip((_currentPage - 1) * PageSize).Take(PageSize).ToList();

        _grid.Rows.Clear();
        foreach (var rec in pageRows)
        {
            int idx = _grid.Rows.Add(
                rec.EmployeeName,
                rec.FormattedDate,
                rec.ClockWindowAm,
                rec.ClockWindowPm,
                rec.OvertimeDisplay,
                rec.Location,
                rec.Status);
            _grid.Rows[idx].Tag = rec;
        }

        bool hasRows = pageRows.Count > 0;
        _grid.Visible = hasRows;
        _emptyState.Visible = !hasRows;

        _pagination.SetPageInfo(pageRows.Count, filtered.Count, _currentPage, totalPages);
    }

    private void Grid_CellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _grid.Rows.Count || e.Graphics is null)
        {
            return;
        }

        if (_grid.Rows[e.RowIndex].Tag is not AttendanceRecord rec)
        {
            return;
        }

        using var cellBgBrush = new SolidBrush(AppTheme.Colors.SurfaceWhite);
        e.Graphics.FillRectangle(cellBgBrush, e.CellBounds);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var sfLeft = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        using var sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };

        string colName = _grid.Columns[e.ColumnIndex].Name;
        if (colName == "Name")
        {
            const int avatarSize = 44;
            var avatarRect = new Rectangle(e.CellBounds.X + 8, e.CellBounds.Y + (e.CellBounds.Height - avatarSize) / 2, avatarSize, avatarSize);
            using var avatarBrush = new SolidBrush(AppTheme.Colors.SurfaceOffDay);
            e.Graphics.FillEllipse(avatarBrush, avatarRect);

            using var initFont = AppTheme.Typography.CreateFont(10f, FontStyle.Bold);
            using var nameFont = AppTheme.Typography.CreateFont(10.5f, FontStyle.Regular);
            using var roleFont = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular);
            using var primaryBrush = new SolidBrush(AppTheme.Colors.TextPrimary);
            using var mutedBrush = new SolidBrush(AppTheme.Colors.TextMuted);

            e.Graphics.DrawString(rec.Initials, initFont, primaryBrush, avatarRect, sfCenter);
            e.Graphics.DrawString(rec.EmployeeName, nameFont, primaryBrush, new RectangleF(avatarRect.Right + 10, e.CellBounds.Y + 12, Math.Max(40, e.CellBounds.Width - 68), 22), sfLeft);
            e.Graphics.DrawString(rec.Role, roleFont, mutedBrush, new RectangleF(avatarRect.Right + 10, e.CellBounds.Y + 34, Math.Max(40, e.CellBounds.Width - 68), 18), sfLeft);
            e.Handled = true;
        }
        else if (colName == "Overtime" && rec.OvertimeDisplay != "-")
        {
            int chipW = Math.Min(96, e.CellBounds.Width - 12);
            var chipRect = new Rectangle(e.CellBounds.X + (e.CellBounds.Width - chipW) / 2, e.CellBounds.Y + (e.CellBounds.Height - 24) / 2, chipW, 24);
            using var path = AppTheme.CreateRoundedRectPath(chipRect, AppTheme.Radii.Chip);
            using var brush = new SolidBrush(AppTheme.Colors.SurfaceMuted);
            using var fgBrush = new SolidBrush(AppTheme.Colors.TextPrimary);
            using var font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular);
            e.Graphics.FillPath(brush, path);
            e.Graphics.DrawString(rec.OvertimeDisplay, font, fgBrush, chipRect, sfCenter);
            e.Handled = true;
        }
        else if (colName == "Status")
        {
            bool isLateOrAbsent = rec.Status.Equals("Late", StringComparison.OrdinalIgnoreCase)
                || rec.Status.Equals("Absent", StringComparison.OrdinalIgnoreCase);
            bool isLeave = rec.Status.Equals("On Leave", StringComparison.OrdinalIgnoreCase)
                || rec.Status.Equals("Leave", StringComparison.OrdinalIgnoreCase);

            Color bg = isLateOrAbsent
                ? AppTheme.Colors.StatusLateBg
                : isLeave ? AppTheme.Colors.SurfaceMuted : AppTheme.Colors.StatusEarlyBg;
            Color fg = isLateOrAbsent
                ? AppTheme.Colors.StatusLateFg
                : isLeave ? AppTheme.Colors.TextSecondary : AppTheme.Colors.StatusEarlyFg;

            int pillW = Math.Min(88, e.CellBounds.Width - 12);
            var pillRect = new Rectangle(e.CellBounds.X + (e.CellBounds.Width - pillW) / 2, e.CellBounds.Y + (e.CellBounds.Height - 24) / 2, pillW, 24);
            using var path = AppTheme.CreateRoundedRectPath(pillRect, 12);
            using var brush = new SolidBrush(bg);
            using var fgBrush = new SolidBrush(fg);
            using var font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold);
            e.Graphics.FillPath(brush, path);
            e.Graphics.DrawString(rec.Status, font, fgBrush, pillRect, sfCenter);
            e.Handled = true;
        }
        else
        {
            string val = e.FormattedValue?.ToString() ?? string.Empty;
            using var font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Regular);
            using var brush = new SolidBrush(AppTheme.Colors.TextPrimary);
            StringFormat fmt = colName == "Location" ? sfLeft : sfCenter;
            e.Graphics.DrawString(val, font, brush, new RectangleF(e.CellBounds.X + 8, e.CellBounds.Y, Math.Max(20, e.CellBounds.Width - 16), e.CellBounds.Height), fmt);
            e.Handled = true;
        }
    }
}
