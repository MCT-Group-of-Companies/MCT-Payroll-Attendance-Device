using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Payroll;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MCT.PayrollAttendance.Tests;

/// <summary>Payslips after approval: what they print, who gets them, and what is recorded.</summary>
public sealed class PayslipManagementTests : PayrollTestBase
{
    private readonly PayslipService _payslips;
    private readonly string _folder = Directory.CreateTempSubdirectory("mct-payslips-").FullName;

    public PayslipManagementTests() => _payslips = new PayslipService(_authz, NewDb, _clock);

    public override void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
        base.Dispose();
    }

    private string PathOf(string name) => Path.Combine(_folder, name);

    private async Task<List<Payslip>> SlipsAsync(string token, long company) =>
        Payslip.AllOf((await _runs.GetAsync(token, company, CutoffStart)).Data);

    private async Task ReleaseAsync(World w)
    {
        await FillRemainingCutoffDaysAbsentAsync(w.CompanyA, w.EmployeeA, CutoffStart);
        Ok(await _runs.ReleaseAsync(w.SupA, w.CompanyA, CutoffStart));
    }

    private async Task RenameEverythingAsync(World w)
    {
        await using var db = NewDb();
        await db.Employees.Where(e => e.EmployeeId == w.EmployeeA).ExecuteUpdateAsync(s => s
            .SetProperty(e => e.EmployeeCode, "NEW-1").SetProperty(e => e.EmployeeName, "New Name").SetProperty(e => e.Shift, "NIGHT"));
        await db.Companies.Where(c => c.CompanyId == w.CompanyA).ExecuteUpdateAsync(s => s.SetProperty(c => c.CompanyName, "New Company"));
    }

    private Task<ServiceResult<PayslipOutput>> BeginAsync(string token, long company, params Payslip[] slips) =>
        _payslips.BeginOutputAsync(token, company, slips.Select(s => s.DetailId).ToList(), slips[0].ApprovedAt, PayslipOutputKind.Download, PayslipFormats.Pdf);

    private async Task<List<AuditLogEntity>> AuditsAsync()
    {
        await using var db = NewDb();
        return await db.AuditLogs.Where(a => a.Module == "PAYSLIP").OrderBy(a => a.AuditId).ToListAsync();
    }

    private static Payslip Slip(bool released = true, string name = "Ana Cruz", int extraLines = 0, string company = "MCT Hotel")
    {
        var period = new PayrollPeriod(CutoffStart, new(2026, 12, 31), new(2026, 12, 31), 2);
        List<PayLine> lines =
        [
            new(PayrollItemCodes.Basic, "Basic Pay", 15000m, PayLineKind.Earning),
            .. Enumerable.Range(1, extraLines).Select(i => new PayLine($"X{i}", $"Line{i:000}", i, i % 2 == 0 ? PayLineKind.Earning : PayLineKind.Deduction)),
            new("SSS_ER", "Employer share", 1500m, PayLineKind.Employer)
        ];
        return new Payslip(1, "PS-2026-12B-EMP-1", new PayslipDetails("EMP-1", name, company, "Morning"), period, released, null,
            new PayrollResult(period, 0m, 15000m, lines));
    }

    private async Task<List<string>> PdfTextsAsync(params Payslip[] slips)
    {
        string path = PathOf($"{Guid.NewGuid():N}.pdf");
        await PayslipDocumentService.SavePdfAsync(slips, path);
        using PdfDocument pdf = PdfDocument.Open(path);
        // 9 points stay above 8 after a page is shrunk to fit the printer.
        Assert.All(pdf.GetPages().SelectMany(p => p.Letters), l => Assert.True(l.PointSize >= 8.9, $"{l.Value} is {l.PointSize} points"));
        foreach (Page page in pdf.GetPages())
        {
            Assert.All(page.Letters.Where(l => l.PointSize < 100 && l.Value.Trim().Length > 0), l =>
                Assert.True(l.BoundingBox.Left >= 39 && l.BoundingBox.Right <= page.Width - 39 && l.BoundingBox.Bottom >= 30, $"{l.Value} leaves the page"));
        }
        return pdf.GetPages().Select(p => p.Text).ToList();
    }

    [Fact]
    public async Task ReleasedPayslip_NeverChanges_WhenTheRecordsDo()
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 3);
        Assert.Empty(await SlipsAsync(w.SupA, w.CompanyA));
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        await ReleaseAsync(w);
        Payslip before = Assert.Single(await SlipsAsync(w.SupA, w.CompanyA));
        Assert.Equal(("PS-2026-12B-EMP-A", new PayslipDetails("EMP-A", "Ana", "Company A", "Morning")), (before.Id, before.Details));

        await RenameEverythingAsync(w);
        Payslip after = (await _payslips.GetAsync(w.SupA, w.CompanyA, before.DetailId)).Data!;
        Assert.Equal((before.Id, before.Details, before.Pay.NetPay), (after.Id, after.Details, after.Pay.NetPay));
        Assert.Equal(before.Details, Assert.Single(await SlipsAsync(w.SupA, w.CompanyA)).Details);
        PayslipRow found = Assert.Single((await _payslips.SearchAsync(w.SupA, w.CompanyA, "ana")).Data!.Page.Items);
        Assert.Equal((before.Id, before.Pay.NetPay, "Released"), (found.Id, found.NetPay, found.Status));
        Assert.Empty((await _payslips.SearchAsync(w.SupA, w.CompanyA, "new name")).Data!.Page.Items);
    }

    [Fact]
    public async Task ApprovingAgain_SavesFreshDetails()
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 3);
        PayrollSheet approved = (await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart)).Data!;
        Payslip first = Assert.Single(await SlipsAsync(w.SupA, w.CompanyA));
        // The approval returns the same payslips a reload would.
        Assert.Equal((first.DetailId, first.Details, first.ApprovedAt), (approved.Rows[0].DetailId, approved.Rows[0].Saved, approved.ApprovedAt));

        Ok(await _runs.ReopenAsync(w.SupA, w.CompanyA, CutoffStart));
        Assert.Equal(ServiceErrorCode.Conflict, (await _payslips.GetAsync(w.SupA, w.CompanyA, first.DetailId)).ErrorCode);
        await RenameEverythingAsync(w);
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        Payslip again = Assert.Single(await SlipsAsync(w.SupA, w.CompanyA));
        Assert.Equal(("PS-2026-12B-NEW-1", new PayslipDetails("NEW-1", "New Name", "New Company", "Night")), (again.Id, again.Details));
    }

    [Fact]
    public async Task EmployeeOfTwoCompanies_SeesOnlyTheOneThatPays()
    {
        World w = await SeedAsync();
        Ok(await _employees.ReassignCompanyAsync(w.Admin, w.EmployeeA, [w.CompanyA, w.CompanyB]));
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 3);
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        Assert.Equal("Company A", Assert.Single(await SlipsAsync(w.SupA, w.CompanyA)).Details.CompanyName);
    }

    [Fact]
    public async Task Pdf_MarksEveryDraftPage_AndOnlyReleasedOnesAreOfficial()
    {
        List<string> draft = await PdfTextsAsync(Slip(released: false, extraLines: 80));
        Assert.True(draft.Count > 1);
        Assert.All(draft, text =>
        {
            Assert.Contains("DRAFT", text);
            Assert.DoesNotContain("OFFICIAL", text);
        });

        string released = Assert.Single(await PdfTextsAsync(Slip()));
        Assert.Contains("OFFICIAL EMPLOYEE PAYSLIP", released);
        Assert.DoesNotContain("DRAFT", released);
        Assert.StartsWith("MCT Hotel", released);
        Assert.Contains("₱15,000.00", released);
        Assert.DoesNotContain("Employer", released);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(21)]
    [InlineData(22)]
    [InlineData(23)]
    [InlineData(24)]
    [InlineData(80)]
    public async Task LongPayslip_ContinuesOnTheNextPage_WithoutLosingALine(int lines)
    {
        Payslip slip = Slip(extraLines: lines, name: "Maria Clara " + new string('w', 90));
        List<string> pages = await PdfTextsAsync(slip);
        string all = string.Concat(pages);
        for (int i = 1; i <= lines; i++)
        {
            Assert.Single(Regex.Matches(all, $"Line{i:000}"));
        }
        for (int i = 0; i < pages.Count; i++)
        {
            Assert.Contains($"Page {i + 1} of {pages.Count}", pages[i]);
            Assert.Contains("Maria Clara", pages[i]);
            Assert.Contains(slip.Period.Label, pages[i]);
        }
        Assert.Single(Regex.Matches(all, "NET TAKE-HOME PAY"));
        Assert.Contains("Total Deductions", pages[^1]);
    }

    [Fact]
    public async Task LongLabels_WrapInsteadOfBeingCut()
    {
        string label = string.Join(' ', Enumerable.Range(1, 40).Select(i => $"word{i}"));
        Payslip slip = Slip(company: "A company with quite a long name that needs two lines");
        slip = slip with { Pay = slip.Pay with { Lines = [.. slip.Pay.Lines, new("D", label, 5m, PayLineKind.Deduction), new("E", new string('x', 250), 5m, PayLineKind.Deduction)] } };
        string text = Assert.Single(await PdfTextsAsync(slip));
        Assert.All(label.Split(' '), word => Assert.Contains(word, text));
        Assert.Equal(250, text.Count(c => c == 'x'));
    }

    [Fact]
    public async Task Batch_IsOnePdf_WithEachEmployeeOnANewPage_InNameOrder()
    {
        List<Payslip> slips = Payslip.InOrder(Enumerable.Range(1, 200).Reverse().Select(i => Slip(name: $"Person{i:000}", extraLines: i == 2 ? 60 : 0)));
        List<string> pages = await PdfTextsAsync([.. slips]);
        List<string> names = pages.Select(p => Regex.Match(p, @"Person\d{3}").Value).ToList();
        Assert.Equal(Enumerable.Range(1, 200).Select(i => $"Person{i:000}"), names.Distinct());
        Assert.Equal(names.Order(StringComparer.Ordinal), names);
        Assert.Equal(200, pages.Count(p => p.Contains("Page 1 of")));
        Assert.True(names.Count(n => n == "Person002") > 1);
        Assert.Equal("Payslips_MCT Hotel_2026-12B", PayslipDocumentService.BatchName(slips));
        Assert.Equal("Payslips_A_B_2026-12B_DRAFT", PayslipDocumentService.BatchName([Slip(released: false, company: "A/B")]));
    }

    [Theory]
    [InlineData(827, 1169)] // A4
    [InlineData(800, 1050)] // Letter, less the edges a printer cannot reach
    public void PrintedPage_IsScaledIntoThePrintableArea(int width, int height)
    {
        PayslipLayout.Page page = PayslipLayout.Paginate([Slip()]).Single();
        using var bitmap = new Bitmap(width + 100, height + 100);
        bitmap.SetResolution(100, 100); // one pixel is a hundredth of an inch
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.White);
            PayslipDocumentService.DrawScaled(g, new SizeF(width, height), page);
        }

        var inked = new List<Point>();
        for (int y = 0; y < bitmap.Height; y += 2)
        {
            for (int x = 0; x < bitmap.Width; x += 2)
            {
                if (bitmap.GetPixel(x, y).ToArgb() != Color.White.ToArgb())
                {
                    inked.Add(new Point(x, y));
                }
            }
        }
        Assert.InRange(inked.Min(p => p.X), width * 0.04, width * 0.12);
        Assert.InRange(inked.Max(p => p.X), width * 0.88, width * 0.96);
        Assert.InRange(inked.Max(p => p.Y), height * 0.90, height);
    }

    [Fact]
    public async Task Output_IsRecordedFirst_AndNothingIsProducedWithoutTheRecord()
    {
        World w = await SeedAsync();
        await ApproveCurrentCutoffAsync(w.SupA, w.CompanyA, w.EmployeeA);
        List<Payslip> slips = await SlipsAsync(w.SupA, w.CompanyA);
        string path = PathOf("payslip.pdf");
        Task<ServiceResult<bool>> Produce(IPayslipService service, Func<IReadOnlyList<Payslip>, Task> produce, PayslipOutputKind kind = PayslipOutputKind.Download) =>
            PayslipDocumentService.ProduceAsync(service, w.SupA, w.CompanyA, slips, kind, PayslipFormats.Pdf, produce);

        var brokenAudit = new PayslipService(_authz, () => new PayrollDbContext(
            new DbContextOptionsBuilder<PayrollDbContext>(_options).AddInterceptors(new RefusePayslipAudits()).Options), _clock);
        bool produced = false;
        var refused = await Produce(brokenAudit, _ => { produced = true; return Task.CompletedTask; });
        Assert.Contains("audit entry could not be saved", refused.Message);
        Assert.False(produced);
        Assert.Empty(await AuditsAsync());

        Ok(await Produce(_payslips, async s =>
        {
            Assert.Single(await AuditsAsync());
            await PayslipDocumentService.SavePdfAsync(s, path);
        }));
        AuditLogEntity started = Assert.Single(await AuditsAsync());
        Assert.Equal(("DOWNLOAD_PAYSLIP", "payrolls"), (started.Action, started.TableName));
        Assert.Contains("PS-2026-12B-EMP-A", started.NewValues);
        Assert.DoesNotContain("Ana", started.NewValues);

        // The file is open somewhere else, so it cannot be replaced.
        byte[] old = await File.ReadAllBytesAsync(path);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.False((await Produce(_payslips, s => PayslipDocumentService.SavePdfAsync(s, path))).IsSuccess);
        }
        Assert.Equal(old, await File.ReadAllBytesAsync(path));
        Assert.Equal([path], Directory.GetFiles(_folder));

        Assert.False((await Produce(_payslips, _ => throw new System.ComponentModel.Win32Exception(5), PayslipOutputKind.Print)).IsSuccess);
        List<AuditLogEntity> all = await AuditsAsync();
        Assert.Equal(["DOWNLOAD_PAYSLIP", "DOWNLOAD_PAYSLIP", "DOWNLOAD_PAYSLIP_FAILED", "PRINT_PAYSLIP", "PRINT_PAYSLIP_FAILED"], all.Select(a => a.Action));
        Assert.All(all, a => Assert.Equal(started.RecordId, a.RecordId));
        Assert.Contains($"\"first_audit_id\":{all[1].AuditId}", all[2].NewValues);
        Assert.Contains("Win32Exception", all[4].NewValues);
        Assert.DoesNotContain("payslip.pdf", all[2].NewValues);
    }

    private sealed class RefusePayslipAudits : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default) =>
            eventData.Context!.ChangeTracker.Entries<AuditLogEntity>().Any()
                ? throw new DbUpdateException("refused")
                : ValueTask.FromResult(result);
    }

    [Fact]
    public async Task Output_IsRefusedWhenThePayrollWasReopened_ButNotWhenItWasReleased()
    {
        World w = await SeedAsync();
        await ApproveCurrentCutoffAsync(w.SupA, w.CompanyA, w.EmployeeA);
        Payslip shown = Assert.Single(await SlipsAsync(w.SupA, w.CompanyA));

        Ok(await _runs.ReopenAsync(w.SupA, w.CompanyA, CutoffStart));
        Assert.Equal(ServiceErrorCode.Conflict, (await BeginAsync(w.SupA, w.CompanyA, shown)).ErrorCode);
        _clock.Now = _clock.Now.AddMinutes(1);
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        var stale = await BeginAsync(w.SupA, w.CompanyA, shown);
        Assert.Equal(ServiceErrorCode.Conflict, stale.ErrorCode);
        Assert.Contains("Reload", stale.Message);
        Assert.Empty(await AuditsAsync());

        shown = Assert.Single(await SlipsAsync(w.SupA, w.CompanyA));
        Assert.False(shown.IsReleased);
        await ReleaseAsync(w);
        Assert.True(Assert.Single((await BeginAsync(w.SupA, w.CompanyA, shown)).Data!.Slips).IsReleased);

        // One payslip that is gone refuses the whole batch.
        Assert.Equal(ServiceErrorCode.NotFound, (await BeginAsync(w.SupA, w.CompanyA, shown, shown with { DetailId = 9999 })).ErrorCode);
    }

    [Fact]
    public async Task AdminAndOtherCompaniesSupervisor_CannotUsePayslips()
    {
        World w = await SeedAsync();
        await ApproveCurrentCutoffAsync(w.SupA, w.CompanyA, w.EmployeeA);
        Payslip slip = Assert.Single(await SlipsAsync(w.SupA, w.CompanyA));
        long auditId = (await BeginAsync(w.SupA, w.CompanyA, slip)).Data!.AuditId;
        foreach (string token in new[] { w.Admin, w.SupB })
        {
            Assert.Equal(ServiceErrorCode.Forbidden, (await _payslips.SearchAsync(token, w.CompanyA)).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _payslips.GetAsync(token, w.CompanyA, slip.DetailId)).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await BeginAsync(token, w.CompanyA, slip)).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _payslips.RecordOutputFailedAsync(token, w.CompanyA, auditId, "x")).ErrorCode);
        }

        // Their own company does not open the other one's payslips.
        Assert.Equal(ServiceErrorCode.NotFound, (await _payslips.GetAsync(w.SupB, w.CompanyB, slip.DetailId)).ErrorCode);
        Assert.Equal(ServiceErrorCode.NotFound, (await BeginAsync(w.SupB, w.CompanyB, slip)).ErrorCode);
        Assert.Equal(ServiceErrorCode.NotFound, (await _payslips.RecordOutputFailedAsync(w.SupB, w.CompanyB, auditId, "x")).ErrorCode);
        Assert.Empty((await _payslips.SearchAsync(w.SupB, w.CompanyB)).Data!.Page.Items);
    }

    /// <summary>Thirty released cutoffs from October 2025 back, and an approved one for December 2026.</summary>
    private async Task<World> SeedHistoryAsync()
    {
        World w = await SeedAsync();
        await ApproveCurrentCutoffAsync(w.SupA, w.CompanyA, w.EmployeeA);
        await using var db = NewDb();
        for (int i = 0; i < 30; i++)
        {
            DateOnly month = new DateOnly(2025, 10, 1).AddMonths(-i / 2);
            short cutoff = (short)(i % 2 == 0 ? 2 : 1);
            var start = new DateOnly(month.Year, month.Month, cutoff == 1 ? 1 : 16);
            db.PayrollDetails.Add(new PayrollDetailEntity
            {
                EmployeeId = w.EmployeeA,
                EmployeeCodeSnapshot = "OLD-7",
                EmployeeNameSnapshot = "Ana Before",
                BasicSalary = 100m + i,
                Payroll = new PayrollEntity
                {
                    CompanyId = w.CompanyA,
                    Status = "DISTRIBUTED",
                    ApprovedAt = _clock.Now,
                    DistributedAt = _clock.Now,
                    PayrollPeriod = new PayrollPeriodEntity
                    {
                        CompanyId = w.CompanyA, PeriodName = $"p{i}", PeriodYear = (short)start.Year, PeriodMonth = (short)start.Month,
                        Cutoff = cutoff, StartDate = start, EndDate = start.AddDays(14), PayDate = start.AddDays(14)
                    }
                }
            });
        }
        await db.SaveChangesAsync();
        await db.Employees.Where(e => e.EmployeeId == w.EmployeeA).ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, "RESIGNED"));
        return w;
    }

    [Fact]
    public async Task History_ReachesEveryPayslip_NewestFirst()
    {
        World w = await SeedHistoryAsync();
        PayslipSearchResult first = (await _payslips.SearchAsync(w.SupA, w.CompanyA)).Data!;
        Assert.Equal((31, 10, 4), (first.Page.TotalCount, first.Page.Items.Count, first.Page.TotalPages));
        Assert.Equal(("PS-2026-12B-EMP-A", "Draft"), (first.Page.Items[0].Id, first.Page.Items[0].Status));
        Assert.Equal("PS-2025-10B-OLD-7", first.Page.Items[1].Id);
        Assert.Equal([2026, 2025, 2024], first.Years);
        PayslipRow oldest = Assert.Single((await _payslips.SearchAsync(w.SupA, w.CompanyA, page: 4)).Data!.Page.Items);
        Assert.Equal(("PS-2024-08A-OLD-7", 129m), (oldest.Id, oldest.NetPay));

        async Task<int> Count(string? text = null, int? year = null, bool? released = null) =>
            (await _payslips.SearchAsync(w.SupA, w.CompanyA, text, year, released)).Data!.Page.TotalCount;
        Assert.Equal((10, 1, 0), (await Count(year: 2024), await Count(released: false), await Count(year: 2024, released: false)));
        Assert.Equal((30, 30, 31), (await Count("BEFORE"), await Count("old-"), await Count("  an ")));
        Assert.Equal((31, 20, 6, 2, 1), (await Count("PS-"), await Count("ps-2025"), await Count("PS-2024-1"), await Count("PS-2025-09"), await Count("PS-2025-09A")));
        Assert.Equal((1, 1, 0, 0, 0), (await Count("PS-2025-09A-OLD-7"), await Count("ps-2025-09a-o"), await Count("PS-2025-09A-7"), await Count("PS-2025-09C"), await Count("PS-20x")));
        // Signs with a meaning in database searches are plain text here.
        Assert.Equal((0, 0), (await Count("%"), await Count("PS-2025-09A-%")));
    }

    [Fact]
    public async Task ReleasedPay_StopsPermanentDelete()
    {
        World w = await SeedAsync();
        await ApproveCurrentCutoffAsync(w.SupA, w.CompanyA, w.EmployeeA);
        await ReleaseAsync(w);
        var employee = await _employees.DeleteAsync(w.Admin, w.EmployeeA);
        var company = await _companies.DeleteAsync(w.Admin, w.CompanyA);
        Assert.Equal((ServiceErrorCode.Conflict, ServiceErrorCode.Conflict), (employee.ErrorCode, company.ErrorCode));
        Assert.Contains("Inactive", employee.Message);
        Assert.Contains("Deactivate", company.Message);

        // Someone who was paid before they got an account.
        await using (var db = NewDb())
        {
            await db.Employees.Where(e => e.EmployeeId == w.EmployeeA).ExecuteUpdateAsync(s => s
                .SetProperty(e => e.Role, "SUPERVISOR").SetProperty(e => e.EmployeeEmail, "ana@mct.local"));
        }
        var user = await _users.DeleteAsync(w.Admin, w.EmployeeA);
        Assert.Equal(ServiceErrorCode.Conflict, user.ErrorCode);
        Assert.Contains("Deactivate", user.Message);

        // Approved but not released pay does not stop it.
        await ApproveCurrentCutoffAsync(w.SupB, w.CompanyB, w.EmployeeB);
        Ok(await _employees.DeleteAsync(w.Admin, w.EmployeeB));
        Ok(await _companies.DeleteAsync(w.Admin, w.CompanyB));
    }

    // ---- Breakdown ----

    [Fact]
    public async Task Breakdown_ShowsEveryKindOfDeduction_OnScreenAndInBothFiles_ButNotTheEmployerShare()
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 3);
        Ok(await _config.SaveItemAsync(w.SupA, w.CompanyA, new SaveItemRequest(
            null, "Uniform", false, "EVERY_PERIOD", "FIXED", 150m, "ALL", true, null, [])));
        Ok(await _config.SaveContributionAsync(w.SupA, w.CompanyA, new SaveContributionRequest(
            null, "HMO", "ALL", false, [], "EVERY_PERIOD", new ContributionRateInput(0m, "FIXED", 300m, 500m))));
        foreach ((string code, string name, decimal amount) in new[]
        {
            (PayrollItemCodes.Loan, "Salary loan", 400m), (PayrollItemCodes.CashAdvance, "Holiday advance", 300m), (PayrollItemCodes.OtherDeduction, "Broken phone", 100m)
        })
        {
            Ok(await _loans.CreateAsync(w.SupA, w.CompanyA, new CreateLoanRequest(w.EmployeeA, code, name, 1000m, amount, false)));
        }
        Ok(await _deductions.SaveAsync(w.SupA, w.CompanyA, w.EmployeeA, (await _deductions.GetAsync(w.SupA, w.CompanyA, w.EmployeeA)).Data!
            .Select(s => s.Type == DeductionTypes.Tax
                ? new DeductionSettingInput(s.Type, DeductionModes.Custom, 200m, s.UpdatedAt)
                : new DeductionSettingInput(s.Type, s.Mode, s.CustomAmount, s.UpdatedAt)).ToList()));
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));

        long id = Assert.Single(await SlipsAsync(w.SupA, w.CompanyA)).DetailId;
        Payslip slip = (await _payslips.GetAsync(w.SupA, w.CompanyA, id)).Data!;
        Dictionary<string, decimal> deductions = slip.Pay.Lines.Where(l => l.Kind == PayLineKind.Deduction).ToDictionary(l => l.Label, l => l.Amount);
        Assert.Equal(new Dictionary<string, decimal>
        {
            ["SSS"] = 550m, ["PhilHealth"] = 275m, ["Pag-IBIG"] = 100m, ["HMO"] = 150m, ["Withholding Tax"] = 100m, ["Uniform"] = 150m,
            ["Salary loan"] = 400m, ["Holiday advance"] = 300m, ["Broken phone"] = 100m
        }, deductions);
        Assert.Equal((3000m, 2125m, 875m), (slip.Pay.GrossPay, slip.Pay.TotalDeductions, slip.Pay.NetPay));
        Assert.Equal(1100m + 275m + 100m + 250m, slip.Pay.EmployerContributions);

        string pdf = Assert.Single(await PdfTextsAsync(slip));
        string csv = PayslipDocumentService.BuildPayslipCsv(slip);
        Assert.All(deductions, d =>
        {
            Assert.Contains(d.Key, pdf);
            Assert.Contains($"\"{d.Key}\",-{d.Value:0.00}", csv);
        });
        Assert.All(new[] { "₱3,000.00", "₱2,125.00", "₱875.00" }, total => Assert.Contains(total, pdf));
        Assert.All(new[] { pdf, csv }, text => Assert.DoesNotContain("employer", text, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Approval_GivesEveryEmployeeOnePayslip_InNameOrder()
    {
        World w = await SeedAsync();
        long aaron = (await _employees.CreateAsync(w.Admin, new CreateEmployeeRequest(w.CompanyA, "EMP-Z", "aaron", null, 1000m))).Data!.EmployeeId;
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 3);
        await AddDaysAsync(w.CompanyA, aaron, CutoffStart, 2);
        Assert.Empty((await _payslips.SearchAsync(w.SupA, w.CompanyA)).Data!.Page.Items);
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));

        string[] expected = ["PS-2026-12B-EMP-Z", "PS-2026-12B-EMP-A"];
        Assert.Equal(expected, (await SlipsAsync(w.SupA, w.CompanyA)).Select(s => s.Id));
        Assert.Equal(expected, (await _payslips.SearchAsync(w.SupA, w.CompanyA)).Data!.Page.Items.Select(r => r.Id));
    }

    // ---- Refused and failed output ----

    [Fact]
    public async Task Batch_RefusesNothingSelectedAndMixedCutoffs_AndCountsARepeatedPayslipOnce()
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, new DateOnly(2026, 12, 1), 3);
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, new DateOnly(2026, 12, 1)));
        await ApproveCurrentCutoffAsync(w.SupA, w.CompanyA, w.EmployeeA);
        Payslip second = Assert.Single(await SlipsAsync(w.SupA, w.CompanyA));
        Payslip first = Assert.Single(Payslip.AllOf((await _runs.GetAsync(w.SupA, w.CompanyA, new DateOnly(2026, 12, 1))).Data));

        var none = await _payslips.BeginOutputAsync(w.SupA, w.CompanyA, [], null, PayslipOutputKind.Print, PayslipFormats.Printer);
        var mixed = await BeginAsync(w.SupA, w.CompanyA, second, first);
        Assert.Equal((ServiceErrorCode.ValidationError, ServiceErrorCode.ValidationError), (none.ErrorCode, mixed.ErrorCode));
        Assert.Contains("one cutoff only", mixed.Message);
        Assert.Empty(await AuditsAsync());

        Assert.Single((await BeginAsync(w.SupA, w.CompanyA, second, second)).Data!.Slips);
        Assert.Contains("\"count\":1", Assert.Single(await AuditsAsync()).NewValues);
    }

    [Fact]
    public async Task CancelledPrint_IsRecorded_AndOnlyADownloadOrPrintCanBeMarkedFailed()
    {
        World w = await SeedAsync();
        await ApproveCurrentCutoffAsync(w.SupA, w.CompanyA, w.EmployeeA);
        List<Payslip> slips = await SlipsAsync(w.SupA, w.CompanyA);
        var cancelled = await PayslipDocumentService.ProduceAsync(_payslips, w.SupA, w.CompanyA, slips,
            PayslipOutputKind.Print, PayslipFormats.Printer, _ => throw new OperationCanceledException());
        Assert.Equal("The print job was cancelled.", cancelled.Message);
        List<AuditLogEntity> audits = await AuditsAsync();
        Assert.Equal(["PRINT_PAYSLIP", "PRINT_PAYSLIP_FAILED"], audits.Select(a => a.Action));

        // A failure entry cannot itself fail.
        Assert.Equal(ServiceErrorCode.NotFound, (await _payslips.RecordOutputFailedAsync(w.SupA, w.CompanyA, audits[1].AuditId, "x")).ErrorCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SaveThatStopsHalfway_LeavesNoPartialFile_AndKeepsTheOldOne(bool exists)
    {
        string path = PathOf("payslip.pdf");
        if (exists)
        {
            File.WriteAllText(path, "old");
        }
        Assert.Throws<IOException>(() => PayslipDocumentService.WriteFile(path, stream =>
        {
            stream.Write([1, 2, 3]);
            throw new IOException("disk full");
        }));

        Assert.Equal(exists ? [path] : [], Directory.GetFiles(_folder));
        if (exists)
        {
            Assert.Equal("old", File.ReadAllText(path));
        }
    }

    [Fact]
    public async Task SummaryCsv_HasOneLinePerPayslip_AndIsSafeToOpenInExcel()
    {
        string path = PathOf("summary.csv");
        await PayslipDocumentService.SaveTextAsync(PayslipDocumentService.BuildSummaryCsv([Slip(name: "Peña, \"Jun\""), Slip(name: "=1+1")]), path);

        // Excel needs these three bytes to read accents.
        Assert.Equal([0xEF, 0xBB, 0xBF], (await File.ReadAllBytesAsync(path)).Take(3));
        string[] lines = await File.ReadAllLinesAsync(path);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("\"PS-2026-12B-EMP-1\",\"EMP-1\",\"Peña, \"\"Jun\"\"\",\"MCT Hotel\"", lines[1]);
        Assert.EndsWith(",15000.00,15000.00,0.00,15000.00,\"Released\"", lines[1]);
        Assert.Contains("\"'=1+1\"", lines[2]); // read as text, not as a formula
    }

    [Theory]
    [InlineData(0, 0, 1, 1)]
    [InlineData(-3, 500, 1, 31)]
    [InlineData(5, 10, 5, 0)] // past the last page
    public async Task HistoryPages_StayWithinTheirLimits(int page, int size, int shownPage, int rows)
    {
        World w = await SeedHistoryAsync();
        PagedResult<PayslipRow> found = (await _payslips.SearchAsync(w.SupA, w.CompanyA, page: page, pageSize: size)).Data!.Page;
        Assert.Equal((shownPage, rows, 31), (found.Page, found.Items.Count, found.TotalCount));
    }
}
