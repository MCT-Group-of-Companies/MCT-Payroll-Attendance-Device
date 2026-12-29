using System.Text;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// Payroll Processing page: one cutoff at a time. Open payrolls are computed from current attendance and rules;
/// approving saves them to the database.
/// </summary>
public class PayrollProcessingControl : UserControl, IRefreshablePage
{
    private const int PageSize = 5;

    private sealed class PayrollTableRow
    {
        public required PayrollRow Source { get; init; }
        public required string Employee { get; init; }
        public required string Basic { get; init; }
        public required string Gross { get; init; }
        public required string Deductions { get; init; }
        public required AntdUI.CellText Net { get; init; }
        public required string Note { get; init; }
        public required AntdUI.CellTag Status { get; init; }
        public required AntdUI.CellLink Action { get; init; }
    }

    private readonly PayrollPeriodLoader _payroll;
    private readonly SearchInput _searchInput;
    private readonly AntdUI.Table _grid;
    private readonly EmptyState _emptyState;
    private readonly PaginationBar _pagination;
    private readonly StatCard _cardGross;
    private readonly StatCard _cardDeductions;
    private readonly StatCard _cardNet;
    private readonly StatCard _cardStatus;
    private readonly Label _warnings;
    private readonly AppButton _btnApprove;
    private readonly AppButton _btnReopen;
    private int _currentPage = 1;

    public Task RefreshDataAsync() => _payroll.RefreshAsync();

    public PayrollProcessingControl()
    {
        DoubleBuffered = true;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Dock = DockStyle.Fill;
        Padding = new Padding(0, 8, 0, 12);

        _payroll = new PayrollPeriodLoader(this, () =>
        {
            _currentPage = 1;
            ShowSheet();
        });

        AppButton btnExport = null!;
        btnExport = UiKit.Button("Export Payroll", AppButtonVariant.SecondaryOutline, () => PopupMenuHelper.Show(
            btnExport,
            new Point(0, btnExport.Height + 4),
            ("Export as CSV (.csv)", ExportCsv),
            ("Export as PDF (.pdf)", ExportPdf)));
        btnExport.LeadingIcon = AppButtonIcon.Export;
        btnExport.ShowDropdownChevron = true;
        btnExport.Width = Math.Max(182, TextRenderer.MeasureText(btnExport.Text, btnExport.Font).Width + 68);

        AppButton btnThirteenth = UiKit.Button("13th Month Pay", AppButtonVariant.SecondaryOutline, () =>
        {
            using var modal = new ThirteenthMonthModal();
            modal.ShowDialog(FindForm());
        });
        _btnReopen = UiKit.Button("Reopen Payroll", AppButtonVariant.SecondaryOutline, ReopenAsync);
        _btnApprove = UiKit.Button("Approve Payroll", AppButtonVariant.CompactAction, ApproveAsync);

        Panel actionBar = UiKit.ActionBar(
            _payroll.Picker,
            FilterDropdown.CreateSupervisorCompanyFilter(this),
            btnExport,
            btnThirteenth,
            _btnReopen,
            _btnApprove);

        _cardGross = new StatCard { Title = "Total Gross Pay", Icon = StatCardIcon.Payroll, AccentColor = AppTheme.Colors.PrimarySolid };
        _cardDeductions = new StatCard { Title = "Total Deductions", Icon = StatCardIcon.Alert, AccentColor = AppTheme.Colors.ErrorBorder };
        _cardNet = new StatCard { Title = "Total Net Pay", Icon = StatCardIcon.Present, AccentColor = AppTheme.Colors.StatusActiveFg };
        _cardStatus = new StatCard { Title = "Payroll Status", Icon = StatCardIcon.Employees, AccentColor = AppTheme.Colors.PrimaryDeep };

        _searchInput = new SearchInput { Dock = DockStyle.Fill, PlaceholderText = "Search employee name or ID..." };
        _searchInput.SearchTextChanged += (_, _) => { _currentPage = 1; BindRows(); };

        _grid = MctTableHelper.CreateTable(rowHeight: 42, headerHeight: 38);
        _grid.Columns =
        [
            new AntdUI.Column("Employee", "EMPLOYEE", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Basic", "BASIC PAY", AntdUI.ColumnAlign.Left) { Width = "11%", Ellipsis = true },
            new AntdUI.Column("Gross", "GROSS", AntdUI.ColumnAlign.Left) { Width = "11%", Ellipsis = true },
            new AntdUI.Column("Deductions", "DEDUCT.", AntdUI.ColumnAlign.Left) { Width = "11%", Ellipsis = true },
            new AntdUI.Column("Net", "NET PAY", AntdUI.ColumnAlign.Left) { Width = "12%", Ellipsis = true },
            new AntdUI.Column("Note", "NOTE", AntdUI.ColumnAlign.Left) { Width = "19%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "11%" },
            new AntdUI.Column("Action", "", AntdUI.ColumnAlign.Center) { Width = "7%" }
        ];
        _grid.CellButtonClick += (_, e) => OpenRow(e.Record);
        _grid.CellDoubleClick += (_, e) => OpenRow(e.Record);

        _emptyState = new EmptyState { ActionText = string.Empty, Visible = false };
        _pagination = new PaginationBar
        {
            Dock = DockStyle.Bottom,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 8, AppTheme.Spacing.PagePadding, 0)
        };
        _pagination.PageChanged += (_, page) => { _currentPage = page; BindRows(); };

        // Above the table, so it is read before the amounts.
        _warnings = UiKit.Text(string.Empty, AppTheme.Typography.Body(), AppTheme.Colors.StatusLateFg);
        _warnings.Dock = DockStyle.Top;
        _warnings.Visible = false;
        _warnings.BackColor = AppTheme.Colors.StatusLateBg;
        _warnings.Padding = new Padding(12, 6, 12, 6);
        _warnings.AutoEllipsis = true;

        PageLayout.Fill(this, actionBar, [_cardGross, _cardDeductions, _cardNet, _cardStatus], _searchInput, _pagination, _grid, _emptyState, _warnings);
        ShowSheet();
        _payroll.Start();
    }

    private void ShowSheet()
    {
        PayrollSheet? sheet = _payroll.Sheet;
        IReadOnlyList<PayrollRow> rows = sheet?.Rows ?? [];
        int problems = rows.Count(r => r.Problem is not null);
        _cardGross.Value = UiKit.Peso(rows.Sum(r => r.Pay.GrossPay));
        _cardGross.Subtext = $"{rows.Count} employee(s)";
        _cardDeductions.Value = UiKit.Peso(rows.Sum(r => r.Pay.TotalDeductions));
        _cardDeductions.Subtext = "Attendance, contributions, tax, loans";
        _cardNet.Value = UiKit.Peso(rows.Sum(r => r.Pay.NetPay));
        _cardNet.Subtext = sheet is null ? string.Empty : $"Payday {sheet.Period.PayDateLabel}";
        _cardStatus.Value = sheet?.State switch
        {
            null => "-",
            PayrollState.Open => problems > 0 ? "Needs Fix" : "For Review",
            _ => sheet.State.ToString()
        };
        _cardStatus.Subtext = sheet?.State switch
        {
            null => string.Empty,
            PayrollState.Open => problems > 0 ? $"{problems} employee(s) to fix first" : "Not saved until approved",
            PayrollState.Approved => "Ready to release in Payslips",
            _ => "Payslips are released"
        };
        ShowWarnings(sheet?.Warnings ?? []);
        _btnApprove.Visible = sheet?.State == PayrollState.Open;
        _btnReopen.Visible = sheet?.State == PayrollState.Approved;
        _payroll.MarkLoading(_cardGross, _cardDeductions, _cardNet, _cardStatus);
        BindRows();
    }

    /// <summary>The first few warnings fit here. Approving always shows all of them.</summary>
    private void ShowWarnings(IReadOnlyList<PayrollWarning> warnings)
    {
        const int shown = 2;
        List<string> lines = warnings.Take(shown).Select(w => w.Message).ToList();
        if (warnings.Count > shown)
        {
            lines.Add($"and {warnings.Count - shown} more. You will see all of them when you approve.");
        }
        _warnings.Text = string.Join("\n", lines);
        _warnings.AccessibleName = _warnings.Text;
        _warnings.Height = 14 + lines.Count * 20;
        _warnings.Visible = lines.Count > 0;
    }

    private List<PayrollRow> GetFiltered()
    {
        string q = _searchInput.Text.Trim();
        return (_payroll.Sheet?.Rows ?? []).Where(r =>
            r.Employee.FullName.Contains(q, StringComparison.OrdinalIgnoreCase)
            || r.Employee.EmployeeId.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void BindRows()
    {
        List<PayrollRow> filtered = GetFiltered();
        int totalPages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)PageSize));
        _currentPage = Math.Clamp(_currentPage, 1, totalPages);
        List<PayrollRow> pageRows = filtered.Skip((_currentPage - 1) * PageSize).Take(PageSize).ToList();
        PayrollState state = _payroll.Sheet?.State ?? PayrollState.Open;

        _grid.DataSource = pageRows.Select(r => new PayrollTableRow
        {
            Source = r,
            Employee = $"{r.Employee.FullName} ({r.Employee.EmployeeId})",
            Basic = UiKit.Peso(r.Pay.BasicPay),
            Gross = UiKit.Peso(r.Pay.GrossPay),
            Deductions = UiKit.Peso(r.Pay.TotalDeductions),
            Net = new AntdUI.CellText(UiKit.Peso(r.Pay.NetPay))
            {
                Fore = r.Pay.NetPay < 0m ? AppTheme.Colors.ErrorText : AppTheme.Colors.TextDark,
                Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold)
            },
            Note = NoteOf(r),
            Status = MctTableHelper.CreateStatusTag(StatusOf(r, state)),
            Action = new AntdUI.CellLink("edit", state == PayrollState.Open ? "Edit" : "View")
        }).ToList();
        _grid.Visible = pageRows.Count > 0;
        _emptyState.Visible = pageRows.Count == 0;
        _emptyState.Title = _payroll.Error is null ? "No employees to pay" : "Payroll is not available";
        _emptyState.Description = _payroll.Error
            ?? (_searchInput.Text.Length > 0 ? "No employee matches your search." : "Add active employees to this company first.");
        if (_payroll.IsLoading)
        {
            (_emptyState.Title, _emptyState.Description) = (ScreenLoader.LoadingText, string.Empty);
        }
        _pagination.SetPageInfo(pageRows.Count, filtered.Count, _currentPage, totalPages, "employees");
    }

    private static string NoteOf(PayrollRow row)
    {
        string note = string.Join("; ", new[] { row.Problem, row.Pay.IsTaxPending ? "tax pending" : null, row.Note }.OfType<string>());
        note = note.Length == 0 ? row.Edits.Remarks : note;
        return note.Length == 0 ? "-" : char.ToUpperInvariant(note[0]) + note[1..];
    }

    private static string StatusOf(PayrollRow row, PayrollState state) =>
        state != PayrollState.Open ? state.ToString()
        : row.Problem is not null ? "Needs Fix"
        : row.IsEdited ? "Edited"
        : "Ready";

    private void OpenRow(object? record)
    {
        if (record is PayrollTableRow row && _payroll.Sheet is { } sheet)
        {
            using var modal = new EditPayrollModal(sheet, row.Source);
            if (modal.ShowDialog(FindForm()) == DialogResult.OK)
            {
                _ = _payroll.ReloadAsync();
            }
        }
    }

    private async Task ApproveAsync()
    {
        if (_payroll.Sheet is not { } sheet)
        {
            return;
        }
        int noAttendance = sheet.Rows.Count(r => r.HasNoAttendance);
        string warning = sheet.Period.End > DateOnly.FromDateTime(DateTime.Today)
            ? $"\n\nThis cutoff is not over yet. Attendance after today will not be counted, and the days to {UiKit.Date(sheet.Period.End)} will be locked."
            : string.Empty;
        if (noAttendance > 0)
        {
            warning += $"\n\n{noAttendance} employee(s) have no attendance. They will not be paid for this cutoff.";
        }
        if (sheet.Warnings.Count > 0)
        {
            warning += "\n\nPlease check:\n" + string.Join("\n", sheet.Warnings.Select(w => $"• {w.Message}"));
        }
        if (!ConfirmModal.Show(FindForm(), "Approve Payroll",
            $"Approve {sheet.Period.Label} for {sheet.Rows.Count} employee(s), net {UiKit.Peso(sheet.Rows.Sum(r => r.Pay.NetPay))}?{warning}",
            confirmText: "Approve"))
        {
            return;
        }

        var result = await AppServices.ForActiveCompanyAsync(
            (token, company) => AppServices.PayrollRuns.ApproveAsync(
                token, company, sheet.Period.Start, warningsConfirmed: true, shown: sheet));
        if (AppServices.HandleAuthorizationFailure(result, FindForm()))
        {
            // Usually the amounts changed, so show the current ones.
            if (result.ErrorCode == ServiceErrorCode.Conflict && !IsDisposed)
            {
                await _payroll.ReloadAsync(keepOnFailure: true);
            }
            return;
        }
        await _payroll.ReloadAsync();
        UiKit.Info(this, "The payroll is approved and saved. Release it in Payslip Management.", "Payroll Approved");
    }

    private async Task ReopenAsync()
    {
        if (_payroll.Sheet is not { } sheet || !ConfirmModal.Show(FindForm(), "Reopen Payroll",
            $"Reopen {sheet.Period.Label}? It will be computed again from current attendance and rules, and must be approved again.",
            confirmText: "Reopen"))
        {
            return;
        }
        var result = await AppServices.ForActiveCompanyAsync(
            (token, company) => AppServices.PayrollRuns.ReopenAsync(token, company, sheet.Period.Start));
        if (!AppServices.HandleAuthorizationFailure(result, FindForm()))
        {
            await _payroll.ReloadAsync();
        }
    }

    private void ExportCsv()
    {
        if (_payroll.Sheet is not { } sheet)
        {
            return;
        }
        var sb = new StringBuilder();
        sb.AppendLine("Period,EmployeeId,FullName,BasicPay,Allowances,Overtime,HolidayPay,RestDayPay,NightDifferential,AdvancePay,Bonus,GrossPay,"
            + "AttendanceDeduction,SSS,PhilHealth,PagIBIG,Tax,Loans,CashAdvances,OtherDeductions,TotalDeductions,NetPay,Status");
        foreach (PayrollRow row in GetFiltered())
        {
            PayrollResult p = row.Pay;
            decimal[] amounts =
            [
                p.BasicPay, p.Allowances, p.OvertimePay, p.HolidayPay, p.RestDayPay, p.NightDifferential, p.AdvancePay, p.Bonus, p.GrossPay,
                p.AttendanceDeduction, p.Sss, p.PhilHealth, p.PagIbig, p.Tax, p.Loans, p.CashAdvances, p.OtherLoans + p.CompanyDeductions,
                p.TotalDeductions, p.NetPay
            ];
            sb.AppendLine(string.Join(",",
                [UiKit.Csv(sheet.Period.Label), UiKit.Csv(row.Employee.EmployeeId), UiKit.Csv(row.Employee.FullName),
                    .. amounts.Select(UiKit.Csv), UiKit.Csv(StatusOf(row, sheet.State))]));
        }
        UiKit.SaveText(this, $"MCT_Payroll_{sheet.Period.Code}.csv", sb.ToString());
    }

    private void ExportPdf()
    {
        if (_payroll.Sheet is not { } sheet)
        {
            return;
        }
        using var sfd = new SaveFileDialog { Filter = "PDF files (*.pdf)|*.pdf", FileName = $"MCT_Payroll_{sheet.Period.Code}.pdf" };
        if (sfd.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }
        try
        {
            WritePayrollPdf(sfd.FileName, sheet, GetFiltered());
            UiKit.Info(this, "The file was saved.", "Export Complete");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            UiKit.Warn(this, $"The file could not be saved.\n\n{ex.Message}", "Export");
        }
    }

    private static void WritePayrollPdf(string path, PayrollSheet sheet, IReadOnlyList<PayrollRow> rows)
    {
        static string Esc(string value) => value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal);

        var pages = new List<string>();
        const int rowsPerPage = 30;
        int totalPages = Math.Max(1, (int)Math.Ceiling(rows.Count / (double)rowsPerPage));

        for (int p = 0; p < totalPages; p++)
        {
            var sb = new StringBuilder();
            sb.AppendLine("BT");
            sb.AppendLine("/F2 16 Tf 40 755 Td (MCT Payroll Attendance - Payroll Summary) Tj");
            sb.AppendLine($"/F1 9 Tf 0 -16 Td ({Esc(sheet.Period.Label.Replace('–', '-'))} | Generated {DateTime.Now:yyyy-MM-dd HH:mm} | Records: {rows.Count} | Page {p + 1} of {totalPages}) Tj");
            sb.AppendLine("/F2 9 Tf 0 -24 Td (Employee) Tj 150 0 Td (Company) Tj 85 0 Td (Gross Pay) Tj 85 0 Td (Deductions) Tj 85 0 Td (Net Pay) Tj 75 0 Td (Status) Tj");
            sb.AppendLine("ET");
            sb.AppendLine("0.85 w 40 708 m 555 708 l S");

            sb.AppendLine("BT /F1 9 Tf 40 692 Td");
            foreach (var item in rows.Skip(p * rowsPerPage).Take(rowsPerPage))
            {
                string name = Esc(item.Employee.FullName.Length > 24 ? item.Employee.FullName[..24] : item.Employee.FullName);
                string comp = Esc(item.Employee.Company);
                string gross = Esc($"PHP {item.Pay.GrossPay:N2}");
                string ded = Esc($"PHP {item.Pay.TotalDeductions:N2}");
                string net = Esc($"PHP {item.Pay.NetPay:N2}");
                string status = Esc(StatusOf(item, sheet.State));
                sb.AppendLine($"({name}) Tj 150 0 Td ({comp}) Tj 85 0 Td ({gross}) Tj 85 0 Td ({ded}) Tj 85 0 Td ({net}) Tj 75 0 Td ({status}) Tj");
                sb.AppendLine("-480 -18 Td");
            }
            sb.AppendLine("ET");
            pages.Add(sb.ToString());
        }

        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var writer = new StreamWriter(fs, Encoding.ASCII);
        var offsets = new List<long>();

        void WriteObj(int id, string body)
        {
            writer.Flush();
            offsets.Add(fs.Position);
            writer.Write($"{id} 0 obj\n{body}\nendobj\n");
        }

        writer.Write("%PDF-1.4\n");
        WriteObj(1, "<< /Type /Catalog /Pages 2 0 R >>");

        var pageIds = new List<int>();
        int nextId = 5;
        for (int i = 0; i < pages.Count; i++)
        {
            pageIds.Add(nextId);
            nextId += 2;
        }

        string kids = string.Join(" ", pageIds.Select(id => $"{id} 0 R"));
        WriteObj(2, $"<< /Type /Pages /Kids [{kids}] /Count {pages.Count} >>");
        WriteObj(3, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        WriteObj(4, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold >>");

        for (int i = 0; i < pages.Count; i++)
        {
            int pageId = pageIds[i];
            int contentId = pageId + 1;
            string stream = pages[i];
            WriteObj(pageId, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 792] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {contentId} 0 R >>");
            WriteObj(contentId, $"<< /Length {Encoding.ASCII.GetByteCount(stream)} >>\nstream\n{stream}endstream");
        }

        writer.Flush();
        long xrefPos = fs.Position;
        writer.Write($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (long off in offsets)
        {
            writer.Write($"{off:D10} 00000 n \n");
        }
        writer.Write($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefPos}\n%%EOF");
    }
}
