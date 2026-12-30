using System.Net;
using System.Text;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Tests;

/// <summary>
/// Comprehensive unit and integration tests for Attendance & Timekeeping:
/// Card Report streaming, adaptive GZip storage, duplicate detection, staging/cleaning/pruning,
/// overtime interval union, dynamic unconfirmed days, projected reconciliation, Approved reopen,
/// Distributed lock, post-distribution adjustments, and Supervisor/Admin authorization.
/// </summary>
public sealed class AttendanceTimekeepingSpecTests : PayrollTestBase
{
    private readonly InMemorySupabaseStorageClient _storage = new();
    private readonly AttendanceImportService _service;

    public AttendanceTimekeepingSpecTests()
    {
        _service = new AttendanceImportService(_authz, NewDb, _clock, _storage);
    }

    // -------------------------------------------------------------------------
    // AC-1, AC-4, AC-5, AC-6, AC-7, AC-8: Card Report extraction, staging, cleaning, commit, pruning
    // -------------------------------------------------------------------------

    [Fact]
    public async Task CardReport_StreamsOnlyCardSheets_ValidatesCleansCommitsAndPrunesStaging()
    {
        World w = await SeedAsync();
        await SetEmployeeDateHiredAsync(w.EmployeeA, new DateOnly(2026, 1, 1));
        long empA2 = (await _employees.CreateAsync(w.Admin, new CreateEmployeeRequest(
            [w.CompanyA], "EMP-A2", "Carlo Santos", null, "DAILY", 1000m, DateHired: new DateOnly(2026, 1, 1)))).Data!.EmployeeId;

        // Pre-seed one actual day (conflict) and one projected day (auto-reconcile) for EMP-A
        await AddDaysAsync(w.CompanyA, w.EmployeeA, new DateOnly(2026, 12, 16), 1, "PRESENT", 1m);
        await using (var db = NewDb())
        {
            db.AttendanceRecords.Add(new AttendanceEntity
            {
                CompanyId = w.CompanyA,
                EmployeeId = w.EmployeeA,
                AttendanceDate = new DateOnly(2026, 12, 17),
                AttendanceStatus = "PRESENT",
                IsProjected = true,
                DaysWorked = 1m,
                ScheduledMinutes = 480
            });
            await db.SaveChangesAsync();
        }

        string filePath = BuildCardReportWorkbook(wb =>
        {
            // Unused sheets that must be skipped completely
            wb.AddWorksheet("Schedule Infor.").Cell(1, 1).Value = "ShouldBeSkipped";
            wb.AddWorksheet("Att. Stat.").Cell(1, 1).Value = "ShouldBeSkipped";
            wb.AddWorksheet("Att.log report").Cell(1, 1).Value = "ShouldBeSkipped";
            wb.AddWorksheet("Exception Stat.").Cell(1, 1).Value = "ShouldBeSkipped";

            // Card Report sheet "1.2" with 2 populated cards + 1 empty card slot (offset 30)
            var ws = wb.AddWorksheet("1.2");
            ws.Cell(1, 1).Value = "Card Report";

            // Block 0 (offset 0 -> Excel col 1): EMP-A (exact code match)
            WriteCardHeader(ws, colOffset: 0, name: "Ana", id: "EMP-A", dateRange: "2026-12-16 ~ 2026-12-31");
            // Row 12: Dec 16 (conflict with existing actual) + overlapping OT (18:00-20:00 vs pmOut 19:00)
            WriteCardDay(ws, colOffset: 0, excelRow: 12, weekDate: "16 We", amIn: "08:00", amOut: "12:00", pmIn: "13:00", pmOut: "19:00", otIn: "18:00", otOut: "20:00");
            // Row 13: Dec 17 (auto-reconcile projected)
            WriteCardDay(ws, colOffset: 0, excelRow: 13, weekDate: "17 Th", amIn: "08:00", amOut: "12:00", pmIn: "13:00", pmOut: "17:00", otIn: null, otOut: null);
            // Row 14: Dec 18 incomplete punch (missing PM Out)
            WriteCardDay(ws, colOffset: 0, excelRow: 14, weekDate: "18 Fr", amIn: "08:00", amOut: "12:00", pmIn: "13:00", pmOut: null, otIn: null, otOut: null);
            // Row 15: duplicate Dec 17 for EMP-A (should flag ERROR)
            WriteCardDay(ws, colOffset: 0, excelRow: 15, weekDate: "17 Th", amIn: "08:05", amOut: "12:00", pmIn: "13:00", pmOut: "17:00", otIn: null, otOut: null);

            // Block 1 (offset 15 -> Excel col 16): unmatched ID "999" whose name matches active employee "Carlo Santos" -> skipped by strict employee_code filtering
            WriteCardHeader(ws, colOffset: 15, name: "Carlo Santos", id: "999", dateRange: "2026-12-16 ~ 2026-12-31");
            WriteCardDay(ws, colOffset: 15, excelRow: 12, weekDate: "16 We", amIn: "08:00", amOut: "12:00", pmIn: "13:00", pmOut: "17:00", otIn: null, otOut: null);
        });

        try
        {
            var upload = await _service.UploadAndExtractAsync(w.SupA, w.CompanyA, CutoffStart, filePath);
            Ok(upload);
            AttendanceDraftBatchDto draft = upload.Data!;

            // 4 rows matched active company employee_code EMP-A; unmatched ID "999" was skipped before staging
            Assert.Equal(4, draft.ExtractedRowCount);
            Assert.Equal(1, draft.SkippedRowCount);
            Assert.Equal(0, draft.WarningNameMatchCount);
            Assert.False(draft.CanCommit);

            var rConflict = draft.Rows.Single(r => r.RowNumber == 1);
            var rProjected = draft.Rows.Single(r => r.RowNumber == 2);
            var rIncomplete = draft.Rows.Single(r => r.RowNumber == 3);
            var rDuplicate = draft.Rows.Single(r => r.RowNumber == 4);

            Assert.Equal(AttendanceImportService.RowStatusWarningConflict, rConflict.Status);
            Assert.Null(rConflict.ConflictResolution);
            Assert.Equal(AttendanceImportService.RowStatusWarningConflict, rProjected.Status);
            Assert.Equal(AttendanceImportService.ConflictReconcileProjected, rProjected.ConflictResolution);
            Assert.Equal(AttendanceImportService.RowStatusWarningIncomplete, rIncomplete.Status);
            Assert.Equal(AttendanceImportService.RowStatusError, rDuplicate.Status);
            Assert.DoesNotContain(draft.Rows, r => r.Status == AttendanceImportService.RowStatusWarningNameMatch);

            // Cannot commit while unresolved rows exist
            var blockedCommit = await _service.CommitDraftBatchAsync(w.SupA, w.CompanyA, draft.AttendanceFileId);
            Assert.False(blockedCommit.IsSuccess);
            Assert.Equal(ServiceErrorCode.UnresolvedRowsExist, blockedCommit.ErrorCode);

            // Clean row 3 (complete 2nd Timezone Out), exclude duplicate row 4, bulk Overwrite All (preserves RECONCILE_PROJECTED)
            Ok(await _service.UpdateStagedRowAsync(w.SupA, w.CompanyA, draft.AttendanceFileId, new UpdateStagedRowRequest(
                rIncomplete.ImportId, w.EmployeeA, "EMP-A", new DateOnly(2026, 12, 18),
                new TimeOnly(8, 0), new TimeOnly(12, 0), new TimeOnly(13, 0), new TimeOnly(17, 0), null, null, "Fixed punch", false, null)));

            Ok(await _service.UpdateStagedRowAsync(w.SupA, w.CompanyA, draft.AttendanceFileId, new UpdateStagedRowRequest(
                rDuplicate.ImportId, w.EmployeeA, "EMP-A", new DateOnly(2026, 12, 17),
                rDuplicate.AmIn, rDuplicate.AmOut, rDuplicate.PmIn, rDuplicate.PmOut, null, null, null, IsExcluded: true, null)));

            var bulkRes = await _service.ApplyBatchConflictResolutionAsync(w.SupA, w.CompanyA, draft.AttendanceFileId, AttendanceImportService.ConflictOverwrite);
            Ok(bulkRes);
            Assert.True(bulkRes.Data!.CanCommit);
            Assert.Equal(AttendanceImportService.ConflictReconcileProjected, bulkRes.Data.Rows.Single(r => r.RowNumber == 2).ConflictResolution);

            // Commit batch -> prunes attendance_imports and writes attendance with deduplicated OT + reconciled flag
            var commit = await _service.CommitDraftBatchAsync(w.SupA, w.CompanyA, draft.AttendanceFileId);
            Ok(commit);
            Assert.Equal(3, commit.Data!.CommittedCount);
            Assert.Equal(0, commit.Data.KeptCount);
            Assert.Equal(1, commit.Data.ReconciledCount);

            await using var db = NewDb();
            Assert.Equal(0, await db.AttendanceImports.CountAsync(i => i.AttendanceFileId == draft.AttendanceFileId));
            var fileRow = await db.AttendanceFiles.SingleAsync(f => f.AttendanceFileId == draft.AttendanceFileId);
            Assert.Equal("COMMITTED", fileRow.Status);
            Assert.Equal(1, fileRow.SkippedRowCount);
            Assert.NotNull(fileRow.CommittedBy);

            var filesHistory = await _service.ListUploadedFilesAsync(w.SupA, w.CompanyA);
            Ok(filesHistory);
            Assert.Equal(1, Assert.Single(filesHistory.Data!).SkippedRowCount);

            var dec16 = await db.AttendanceRecords.SingleAsync(a => a.EmployeeId == w.EmployeeA && a.AttendanceDate == new DateOnly(2026, 12, 16));
            // Shift 8-17, pmOut 19:00 (2h post-shift) + ot 18:00-20:00 (2h) -> union 17:00-20:00 = 3.00 hrs (NOT 4h!)
            Assert.Equal(3m, dec16.OvertimeHours);
            Assert.Equal(draft.AttendanceFileId, dec16.AttendanceFileId);

            var dec17 = await db.AttendanceRecords.SingleAsync(a => a.EmployeeId == w.EmployeeA && a.AttendanceDate == new DateOnly(2026, 12, 17));
            Assert.False(dec17.IsProjected);
            Assert.True(dec17.ReconciledFromProjected);

            // Source label stays "Excel / CSV Import" even after attendance_imports rows are pruned
            var listed = await _service.ListByCompanyAsync(w.SupA, w.CompanyA);
            Ok(listed);
            Assert.All(listed.Data!, r => Assert.Equal("Excel / CSV Import", r.Source));

            // Original retained file downloads byte-for-byte identically
            string downloadDest = Path.Combine(Path.GetTempPath(), $"mct-download-{Guid.NewGuid():N}.xlsx");
            try
            {
                Ok(await _service.DownloadOriginalFileAsync(w.SupA, w.CompanyA, draft.AttendanceFileId, downloadDest));
                Assert.Equal(await File.ReadAllBytesAsync(filePath), await File.ReadAllBytesAsync(downloadDest));
            }
            finally
            {
                if (File.Exists(downloadDest)) File.Delete(downloadDest);
            }
        }
        finally
        {
            if (File.Exists(filePath)) File.Delete(filePath);
        }
    }

    // -------------------------------------------------------------------------
    // AC-2: Duplicate file SHA256 detection, CANCELLED ignore, and override
    // -------------------------------------------------------------------------

    [Fact]
    public async Task DuplicateUpload_DetectsSha256_IgnoresCancelled_AndSupportsOverride()
    {
        World w = await SeedAsync();
        await SetEmployeeDateHiredAsync(w.EmployeeA, new DateOnly(2026, 1, 1));

        string csv = WriteTempCsv(
            "EmployeeCode,Date,AmIn,AmOut,PmIn,PmOut,Remarks",
            "EMP-A,2026-12-16,08:00,12:00,13:00,17:00,Gate 1");

        try
        {
            var first = await _service.UploadAndExtractAsync(w.SupA, w.CompanyA, CutoffStart, csv);
            Ok(first);

            // Second upload without override returns DuplicateFileDetected with DuplicateFileInfo
            var dup = await _service.UploadAndExtractAsync(w.SupA, w.CompanyA, CutoffStart, csv, allowDuplicateOverride: false);
            Assert.False(dup.IsSuccess);
            Assert.Equal(ServiceErrorCode.DuplicateFileDetected, dup.ErrorCode);
            Assert.NotNull(dup.Data?.DuplicateInfo);
            Assert.Equal(first.Data!.AttendanceFileId, dup.Data!.DuplicateInfo!.ExistingAttendanceFileId);
            Assert.Equal("DRAFT", dup.Data.DuplicateInfo.Status);

            // Override succeeds and sets DuplicateOverride = true
            var overridden = await _service.UploadAndExtractAsync(w.SupA, w.CompanyA, CutoffStart, csv, allowDuplicateOverride: true);
            Ok(overridden);
            Assert.True(overridden.Data!.DuplicateOverride);

            // Cancel both drafts -> re-uploading identical bytes is no longer flagged duplicate
            Ok(await _service.CancelDraftBatchAsync(w.SupA, w.CompanyA, first.Data.AttendanceFileId));
            Ok(await _service.CancelDraftBatchAsync(w.SupA, w.CompanyA, overridden.Data.AttendanceFileId));

            var afterCancel = await _service.UploadAndExtractAsync(w.SupA, w.CompanyA, CutoffStart, csv, allowDuplicateOverride: false);
            Ok(afterCancel);
            Assert.False(afterCancel.Data!.DuplicateOverride);
        }
        finally
        {
            if (File.Exists(csv)) File.Delete(csv);
        }
    }

    // -------------------------------------------------------------------------
    // AC-3: Adaptive GZip vs NONE, JWT refresh on 401, and compensating delete
    // -------------------------------------------------------------------------

    [Fact]
    public async Task SupabaseStorageClient_HandlesAdaptiveGzip_JwtRefreshOn401_AndAuthExpiry()
    {
        Guid uid = _supabaseAuth.Register("sup@mct.local", "Password123!");
        string currentAccess = "expired-jwt";
        string currentRefresh = $"fake-refresh-{uid:N}";
        int uploadCalls = 0;
        byte[]? uploadedBody = null;
        string? uploadedContentType = null;

        var handler = new StubHttpMessageHandler(async (req, _) =>
        {
            if (req.Method == HttpMethod.Post)
            {
                uploadCalls++;
                string? authHeader = req.Headers.Authorization?.Parameter;
                if (authHeader == "expired-jwt")
                {
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized);
                }
                uploadedBody = await req.Content!.ReadAsByteArrayAsync();
                uploadedContentType = req.Content.Headers.ContentType?.MediaType;
                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            if (req.Method == HttpMethod.Get)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(uploadedBody!)
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var options = new SupabaseStorageOptions
        {
            SupabaseUrl = "https://example.supabase.co",
            PublishableKey = "sb_publishable_test",
            Bucket = "attendance-files",
            MaxBytes = 10 * 1024 * 1024
        };

        var client = new SupabaseStorageClient(
            () => options,
            _supabaseAuth,
            () => currentAccess,
            () => currentRefresh,
            (access, refresh) => { currentAccess = access ?? string.Empty; currentRefresh = refresh ?? string.Empty; },
            new HttpClient(handler));

        // Highly compressible CSV -> should use GZIP, refresh token after 401, and decompress byte-for-byte
        byte[] rawCsv = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("EMP-A,2026-12-16,08:00,12:00,13:00,17:00\n", 50)));
        var up = await client.UploadAdaptiveAsync(1, "report.csv", rawCsv);
        Ok(up);
        Assert.Equal(2, uploadCalls); // 1st 401 + 2nd retry with refreshed JWT
        Assert.StartsWith("fake-jwt-refreshed-", currentAccess);
        Assert.Equal("GZIP", up.Data!.Compression);
        Assert.Equal("application/gzip", uploadedContentType);
        Assert.True(up.Data.StoredSizeBytes < up.Data.OriginalSizeBytes);

        var dl = await client.DownloadAndDecompressAsync(up.Data.Bucket, up.Data.StoragePath, up.Data.Compression);
        Ok(dl);
        Assert.Equal(rawCsv, dl.Data);

        // Uncompressible random/tiny payload -> should fall back to NONE without bloating
        byte[] tiny = [1, 2, 3, 4];
        var upRaw = await client.UploadAdaptiveAsync(1, "tiny.xlsx", tiny);
        Ok(upRaw);
        Assert.Equal("NONE", upRaw.Data!.Compression);
        Assert.Equal("application/octet-stream", uploadedContentType);

        // Failed refresh on 401 returns StorageAuthExpired
        currentAccess = "expired-jwt";
        currentRefresh = "bad-refresh";
        var expired = await client.UploadAdaptiveAsync(1, "report2.csv", rawCsv);
        Assert.False(expired.IsSuccess);
        Assert.Equal(ServiceErrorCode.StorageAuthExpired, expired.ErrorCode);
    }

    // -------------------------------------------------------------------------
    // AC-9: PunchMetrics OT union, night diff, overtime-only, unpaired OT
    // -------------------------------------------------------------------------

    [Fact]
    public void PunchMetrics_ComputesOtUnion_NightMinutes_OvertimeOnly_AndUnpairedOt()
    {
        ShiftTimes dayShift = ShiftTimes.Standard; // 08:00-17:00, break 12:00-13:00
        SettingsSnapshot settings = SettingsSnapshot.Defaults; // Night 22:00-06:00

        // Overlapping post-shift OT (17:00-23:00) + dedicated OT (22:00-23:30) => union 17:00-23:30 = 390 min OT, 90 min Night
        PunchMetrics overlap = PunchMetrics.Compute(
            new TimeOnly(8, 0), new TimeOnly(12, 0), new TimeOnly(13, 0), new TimeOnly(23, 0),
            new TimeOnly(22, 0), new TimeOnly(23, 30),
            dayShift, settings);
        Assert.Equal("PRESENT", overlap.Status);
        Assert.Equal(390, overlap.OvertimeMinutes);
        Assert.Equal(90, overlap.NightMinutes);

        // Dedicated overnight OT (23:00-01:00) after normal shift (08:00-17:00) => 120 min OT, 120 min Night
        PunchMetrics overnightOt = PunchMetrics.Compute(
            new TimeOnly(8, 0), new TimeOnly(12, 0), new TimeOnly(13, 0), new TimeOnly(17, 0),
            new TimeOnly(23, 0), new TimeOnly(1, 0),
            dayShift, settings);
        Assert.Equal(120, overnightOt.OvertimeMinutes);
        Assert.Equal(120, overnightOt.NightMinutes);

        // Overtime-only record (null AM/PM, paired OT 19:00-23:00) => OVERTIME_ONLY, DaysWorked=0, 240 min OT, 60 min Night
        PunchMetrics otOnly = PunchMetrics.Compute(
            null, null, null, null,
            new TimeOnly(19, 0), new TimeOnly(23, 0),
            dayShift, settings);
        Assert.Equal("OVERTIME_ONLY", otOnly.Status);
        Assert.Equal(0m, otOnly.DaysWorked);
        Assert.Equal(240, otOnly.OvertimeMinutes);
        Assert.Equal(60, otOnly.NightMinutes);

        // Unpaired OT punch => UNCONFIRMED
        PunchMetrics unpaired = PunchMetrics.Compute(
            new TimeOnly(8, 0), new TimeOnly(12, 0), new TimeOnly(13, 0), new TimeOnly(17, 0),
            new TimeOnly(18, 0), null,
            dayShift, settings);
        Assert.Equal(PunchMetrics.Unconfirmed, unpaired);
    }

    // -------------------------------------------------------------------------
    // AC-10, AC-11, AC-12, AC-13: Dynamic UNCONFIRMED, Projected, Summary Review, ReleaseAsync Block
    // -------------------------------------------------------------------------

    [Fact]
    public async Task DynamicUnconfirmed_ProjectedAttendance_AndReleaseAsyncBlockWorkEndToEnd()
    {
        World w = await SeedAsync();
        // Employee hired Dec 16, Mon-Fri working days ("0111110"), Christmas Dec 25 is a holiday
        await SetEmployeeDateHiredAsync(w.EmployeeA, new DateOnly(2026, 12, 16));
        Ok(await _config.SaveHolidayAsync(w.SupA, w.CompanyA, new DateOnly(2026, 12, 25), "Christmas", HolidayType.Regular));

        // Working days in Dec 16..31 (Mon-Fri minus Dec 25):
        // Dec 16(We), 17(Th), 18(Fr), 21(Mo), 22(Tu), 23(We), 24(Th), [25 Holiday], 28(Mo), 29(Tu), 30(We), 31(Th) = 11 days
        // With zero saved attendance rows, Summary Review hides EmployeeA and reports them in ActiveEmployeesWithoutAttendance.
        var summaryBefore = await _service.GetAttendanceSummaryAsync(w.SupA, w.CompanyA, CutoffStart);
        Ok(summaryBefore);
        Assert.Empty(summaryBefore.Data!.Employees);
        Assert.Equal(0, summaryBefore.Data.TotalUnconfirmedDays);
        Assert.Equal(w.EmployeeA, Assert.Single(summaryBefore.Data.ActiveEmployeesWithoutAttendance).EmployeeId);

        // Virtual unconfirmed rows appear in ListDailyAttendanceAsync without inserting DB rows
        var daily = await _service.ListDailyAttendanceAsync(w.SupA, w.CompanyA, CutoffStart);
        Ok(daily);
        Assert.Equal(11, daily.Data!.Count);
        Assert.All(daily.Data!, r => Assert.True(r.IsVirtualUnconfirmed));

        // Manual edit on virtual unconfirmed day Dec 16 upserts row cleanly
        Ok(await _service.AdjustDailyAttendanceAsync(w.SupA, w.CompanyA, new AdjustAttendanceRequest(
            "EMP-A", new DateOnly(2026, 12, 16),
            new TimeOnly(8, 0), new TimeOnly(12, 0), new TimeOnly(13, 0), new TimeOnly(17, 0),
            "Manual entry")));

        var summaryAfterOne = await _service.GetAttendanceSummaryAsync(w.SupA, w.CompanyA, CutoffStart);
        Ok(summaryAfterOne);
        Assert.Equal(10, summaryAfterOne.Data!.TotalUnconfirmedDays);
        Assert.Empty(summaryAfterOne.Data.ActiveEmployeesWithoutAttendance);
        var empSum = Assert.Single(summaryAfterOne.Data.Employees);
        Assert.Equal((11, 1m, 0m, 10), (empSum.ScheduledWorkingDays, empSum.ActualDaysWorked, empSum.ProjectedDaysWorked, empSum.UnconfirmedDays));

        // Fill Dec 17, 18, 21 as actual present
        await AddDaysAsync(w.CompanyA, w.EmployeeA, new DateOnly(2026, 12, 17), 2);
        await AddDaysAsync(w.CompanyA, w.EmployeeA, new DateOnly(2026, 12, 21), 1);

        // Approve succeeds, but ReleaseAsync MUST BLOCK while Dec 22..31 are unconfirmed!
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        var blockedRelease = await _runs.ReleaseAsync(w.SupA, w.CompanyA, CutoffStart);
        Assert.False(blockedRelease.IsSuccess);
        Assert.Contains("unconfirmed", blockedRelease.Message, StringComparison.OrdinalIgnoreCase);

        // Reopen and test Projected Attendance: past date (Dec 21 < today Dec 22) rejected
        Ok(await _runs.ReopenAsync(w.SupA, w.CompanyA, CutoffStart));
        var pastProj = await _service.SetProjectedAttendanceAsync(w.SupA, w.CompanyA, new SetProjectedAttendanceRequest(
            CutoffStart, [w.EmployeeA], [new DateOnly(2026, 12, 21)], "PRESENT", "Past"));
        Assert.False(pastProj.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, pastProj.ErrorCode);

        // Declare Projected PRESENT for Dec 22..31 (includes weekend Dec 26-27 + holiday Dec 25 -> skipped automatically!)
        List<DateOnly> futureDates = Enumerable.Range(22, 10).Select(d => new DateOnly(2026, 12, d)).ToList();
        var projRes = await _service.SetProjectedAttendanceAsync(w.SupA, w.CompanyA, new SetProjectedAttendanceRequest(
            CutoffStart, [w.EmployeeA], futureDates, "PRESENT", "Year-end projection"));
        Ok(projRes);
        Assert.Equal(7, projRes.Data!.UpdatedCount); // 22, 23, 24, 28, 29, 30, 31
        Assert.Equal(3, projRes.Data.SkippedNonWorkingCount); // 25 holiday, 26 Sat, 27 Sun

        var summaryAfter = await _service.GetAttendanceSummaryAsync(w.SupA, w.CompanyA, CutoffStart);
        Ok(summaryAfter);
        Assert.Equal(0, summaryAfter.Data!.TotalUnconfirmedDays);
        Assert.Equal((4m, 7m), (summaryAfter.Data.Employees[0].ActualDaysWorked, summaryAfter.Data.Employees[0].ProjectedDaysWorked));

        // Now Approve + ReleaseAsync succeeds because unconfirmed days == 0!
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        Ok(await _runs.ReleaseAsync(w.SupA, w.CompanyA, CutoffStart));
    }

    // -------------------------------------------------------------------------
    // AC-14 & AC-15: Approved full reopen (no 23505 on re-approve), Distributed lock, Post-Dist Adjustments
    // -------------------------------------------------------------------------

    [Fact]
    public async Task ApprovedReopen_CleansSchedulesWithoutCollision_AndDistributedCutoffSupportsAdjustments()
    {
        World w = await SeedAsync();
        await SetEmployeeDateHiredAsync(w.EmployeeA, new DateOnly(2026, 12, 16));
        Ok(await _loans.CreateAsync(w.SupA, w.CompanyA, new CreateLoanRequest(w.EmployeeA, "LOAN", "Loan 1", 1000m, 200m, false)));

        // Fill all working days in Dec 16..31 so we can later release
        for (int d = 16; d <= 31; d++)
        {
            var date = new DateOnly(2026, 12, d);
            if (date.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday)
            {
                await AddDaysAsync(w.CompanyA, w.EmployeeA, date, 1, "PRESENT", 1m);
            }
        }

        // Approve payroll (creates payroll_items and SCHEDULED deduction_schedules + persists daily_rate = 1000)
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));

        // Manual edit without confirmReopenApproved returns ApprovedCutoffConfirmationRequired
        var needConfirm = await _service.AdjustDailyAttendanceAsync(w.SupA, w.CompanyA, new AdjustAttendanceRequest(
            "EMP-A", new DateOnly(2026, 12, 16),
            new TimeOnly(8, 0), new TimeOnly(12, 0), new TimeOnly(13, 0), new TimeOnly(18, 0),
            "Added 1h OT", ConfirmReopenApproved: false));
        Assert.False(needConfirm.IsSuccess);
        Assert.Equal(ServiceErrorCode.ApprovedCutoffConfirmationRequired, needConfirm.ErrorCode);

        // Confirm reopen -> saves edit, flips APPROVED -> FOR_REVIEW, deletes payroll_items & SCHEDULED deduction_schedules
        var confirmed = await _service.AdjustDailyAttendanceAsync(w.SupA, w.CompanyA, new AdjustAttendanceRequest(
            "EMP-A", new DateOnly(2026, 12, 16),
            new TimeOnly(8, 0), new TimeOnly(12, 0), new TimeOnly(13, 0), new TimeOnly(18, 0),
            "Added 1h OT", ConfirmReopenApproved: true));
        Ok(confirmed);
        Assert.Single(confirmed.Data!.ReopenedPeriods);

        await using (var db = NewDb())
        {
            var p = await db.Payrolls.SingleAsync(x => x.CompanyId == w.CompanyA);
            Assert.Equal("FOR_REVIEW", p.Status);
            Assert.Null(p.ApprovedBy);
            Assert.Null(p.ApprovedAt);
            Assert.Empty(await db.PayrollItems.ToListAsync());
            Assert.Empty(await db.DeductionSchedules.ToListAsync());
        }

        // Re-approving succeeds with ZERO 23505 collision on deduction_schedules, then Release!
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        Ok(await _runs.ReleaseAsync(w.SupA, w.CompanyA, CutoffStart));

        // Verify daily_rate was persisted on payroll_details; now raise employee salary to 2000 to prove adjustment uses historical 1000!
        await using (var db = NewDb())
        {
            var detail = await db.PayrollDetails.SingleAsync(d => d.EmployeeId == w.EmployeeA);
            Assert.Equal(1000m, detail.DailyRate);
            await db.EmployeeSalaries.Where(s => s.EmployeeId == w.EmployeeA)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.BasicSalary, 2000m));
        }

        // Distributed cutoff hard-blocks direct attendance edit
        var lockedEdit = await _service.AdjustDailyAttendanceAsync(w.SupA, w.CompanyA, new AdjustAttendanceRequest(
            "EMP-A", new DateOnly(2026, 12, 17),
            new TimeOnly(8, 0), new TimeOnly(12, 0), new TimeOnly(13, 0), new TimeOnly(19, 0),
            "Late fix", ConfirmReopenApproved: true));
        Assert.False(lockedEdit.IsSuccess);
        Assert.Equal(ServiceErrorCode.DistributedCutoffLocked, lockedEdit.ErrorCode);

        // Zero-delta adjustment rejected
        var zeroDelta = await _service.CreatePostDistributionAdjustmentAsync(w.SupA, w.CompanyA, new CreatePostDistributionAdjustmentRequest(
            CutoffStart, w.EmployeeA, new DateOnly(2026, 12, 17),
            CorrectedDaysWorked: 1m, CorrectedOvertimeHours: 0m, CorrectedUndertimeHours: 0m,
            CorrectedLateMinutes: 0, CorrectedNightMinutes: 0, Reason: "No change"));
        Assert.False(zeroDelta.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, zeroDelta.ErrorCode);

        // Create adjustment: Dec 17 had 1.0d / 0h OT -> corrected to 1.0d / 2.0h OT
        // Historical daily_rate = 1000, scheduled = 480m (8h) => hourly = 125, OT mult = 1.25 => +2 * 125 * 1.25 = +312.50!
        var created = await _service.CreatePostDistributionAdjustmentAsync(w.SupA, w.CompanyA, new CreatePostDistributionAdjustmentRequest(
            CutoffStart, w.EmployeeA, new DateOnly(2026, 12, 17),
            CorrectedDaysWorked: 1m, CorrectedOvertimeHours: 2m, CorrectedUndertimeHours: 0m,
            CorrectedLateMinutes: 0, CorrectedNightMinutes: 0, Reason: "Missed 2h OT punch"));
        Ok(created);
        Assert.Equal(312.50m, created.Data!.Amount);
        Assert.Equal(1000m, created.Data.DailyRateUsed);
        Assert.Equal("PENDING", created.Data.Status);

        // Duplicate PENDING adjustment for same employee + date is rejected
        var dupAdj = await _service.CreatePostDistributionAdjustmentAsync(w.SupA, w.CompanyA, new CreatePostDistributionAdjustmentRequest(
            CutoffStart, w.EmployeeA, new DateOnly(2026, 12, 17),
            CorrectedDaysWorked: 1m, CorrectedOvertimeHours: 3m, CorrectedUndertimeHours: 0m,
            CorrectedLateMinutes: 0, CorrectedNightMinutes: 0, Reason: "Duplicate"));
        Assert.False(dupAdj.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, dupAdj.ErrorCode);

        // Void pending adjustment with required reason
        var voided = await _service.VoidAdjustmentAsync(w.SupA, w.CompanyA, created.Data.AdjustmentId, "Entered on wrong date");
        Ok(voided);
        Assert.Equal("CANCELLED", voided.Data!.Status);
        Assert.Equal("Entered on wrong date", voided.Data.VoidReason);
    }

    // -------------------------------------------------------------------------
    // AC-16: Supervisor-only company isolation (Admin and cross-company Supervisor denied)
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Authorization_BlocksAdminAndOtherCompanySupervisorAcrossAllAttendanceEndpoints()
    {
        World w = await SeedAsync();
        foreach (string token in new[] { w.Admin, w.SupB })
        {
            Assert.Equal(ServiceErrorCode.Forbidden, (await _service.ListDraftBatchesAsync(token, w.CompanyA)).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _service.ListDailyAttendanceAsync(token, w.CompanyA, CutoffStart)).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _service.GetAttendanceSummaryAsync(token, w.CompanyA, CutoffStart)).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _service.ListUploadedFilesAsync(token, w.CompanyA)).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _service.ListAdjustmentsAsync(token, w.CompanyA)).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _service.SetProjectedAttendanceAsync(
                token, w.CompanyA, new SetProjectedAttendanceRequest(CutoffStart, [w.EmployeeA], [new DateOnly(2026, 12, 22)], "PRESENT", null))).ErrorCode);
        }
    }

    // -------------------------------------------------------------------------
    // Daily Attendance Supabase-only display vs Summary Review separation
    // -------------------------------------------------------------------------

    [Fact]
    public async Task DailyAttendance_IncludeUnconfirmedFalse_ShowsOnlyPersistedRows_WhileSummaryTracksMissingDays()
    {
        World w = await SeedAsync();
        await SetEmployeeDateHiredAsync(w.EmployeeA, new DateOnly(2026, 12, 16));
        Ok(await _config.SaveHolidayAsync(w.SupA, w.CompanyA, new DateOnly(2026, 12, 25), "Christmas", HolidayType.Regular));

        // Zero persisted rows -> Daily Attendance with includeUnconfirmed: false returns 0 rows
        var emptyDaily = await _service.ListDailyAttendanceAsync(w.SupA, w.CompanyA, CutoffStart, includeUnconfirmed: false);
        Ok(emptyDaily);
        Assert.Empty(emptyDaily.Data!);

        // Zero persisted rows -> Summary Review hides EmployeeA and lists them under ActiveEmployeesWithoutAttendance
        var emptySummary = await _service.GetAttendanceSummaryAsync(w.SupA, w.CompanyA, CutoffStart);
        Ok(emptySummary);
        Assert.Empty(emptySummary.Data!.Employees);
        Assert.Equal(0, emptySummary.Data.TotalUnconfirmedDays);
        Assert.Equal(w.EmployeeA, Assert.Single(emptySummary.Data.ActiveEmployeesWithoutAttendance).EmployeeId);

        // Unconfirmed status filter with includeUnconfirmed: false returns zero virtual rows
        var unconfirmedOnly = await _service.ListDailyAttendanceAsync(
            w.SupA, w.CompanyA, CutoffStart, statusFilter: "Unconfirmed", includeUnconfirmed: false);
        Ok(unconfirmedOnly);
        Assert.Empty(unconfirmedOnly.Data!);

        // Record one late attendance row -> Daily Attendance returns strictly that 1 persisted row with LateMinutes
        Ok(await _service.AdjustDailyAttendanceAsync(w.SupA, w.CompanyA, new AdjustAttendanceRequest(
            "EMP-A", new DateOnly(2026, 12, 16),
            new TimeOnly(8, 20), new TimeOnly(12, 0), new TimeOnly(13, 0), new TimeOnly(17, 0),
            "Traffic delay")));

        var populatedDaily = await _service.ListDailyAttendanceAsync(w.SupA, w.CompanyA, CutoffStart, includeUnconfirmed: false);
        Ok(populatedDaily);
        var single = Assert.Single(populatedDaily.Data!);
        Assert.False(single.IsVirtualUnconfirmed);
        Assert.NotNull(single.AttendanceId);
        Assert.Equal(20, single.LateMinutes);

        // Now Summary Review shows EmployeeA with 10 remaining unconfirmed working days
        var populatedSummary = await _service.GetAttendanceSummaryAsync(w.SupA, w.CompanyA, CutoffStart);
        Ok(populatedSummary);
        Assert.Equal(10, populatedSummary.Data!.TotalUnconfirmedDays);
        Assert.Empty(populatedSummary.Data.ActiveEmployeesWithoutAttendance);
        Assert.Equal(w.EmployeeA, Assert.Single(populatedSummary.Data.Employees).EmployeeId);
    }

    // -------------------------------------------------------------------------
    // Strict active-company employee_code filtering and zero-match pre-Storage rejection
    // -------------------------------------------------------------------------

    [Fact]
    public async Task UploadAndExtract_FiltersStrictlyByActiveCompanyEmployeeCode_AndRejectsZeroMatchBeforeStorage()
    {
        World w = await SeedAsync();
        await SetEmployeeDateHiredAsync(w.EmployeeA, new DateOnly(2026, 1, 1));
        await SetEmployeeDateHiredAsync(w.EmployeeB, new DateOnly(2026, 1, 1));

        // Create an INACTIVE employee in Company A
        long inactiveId = (await _employees.CreateAsync(w.Admin, new CreateEmployeeRequest(
            [w.CompanyA], "EMP-INACT", "Inactive Person", null, "DAILY", 900m, DateHired: new DateOnly(2026, 1, 1)))).Data!.EmployeeId;
        await using (var db = NewDb())
        {
            await db.Employees.Where(e => e.EmployeeId == inactiveId)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, "INACTIVE"));
        }

        // Mixed workbook: 1 active Company A employee (case/whitespace variant), 1 Company B employee,
        // 1 inactive Company A employee, 1 Supervisor code, 1 unmatched ID with matching Company A employee name, 1 blank ID.
        string mixedPath = BuildCardReportWorkbook(wb =>
        {
            var ws1 = wb.AddWorksheet("1.2");
            ws1.Cell(1, 1).Value = "Card Report";
            WriteCardHeader(ws1, colOffset: 0, name: "Ana", id: "  emp-a  ", dateRange: "2026-12-16 ~ 2026-12-31");
            WriteCardDay(ws1, colOffset: 0, excelRow: 12, weekDate: "16 We", amIn: "08:00", amOut: "12:00", pmIn: "13:00", pmOut: "17:00", otIn: null, otOut: null);

            WriteCardHeader(ws1, colOffset: 15, name: "Ben", id: "EMP-B", dateRange: "2026-12-16 ~ 2026-12-31");
            WriteCardDay(ws1, colOffset: 15, excelRow: 12, weekDate: "16 We", amIn: "08:00", amOut: "12:00", pmIn: "13:00", pmOut: "17:00", otIn: null, otOut: null);

            WriteCardHeader(ws1, colOffset: 30, name: "Inactive Person", id: "EMP-INACT", dateRange: "2026-12-16 ~ 2026-12-31");
            WriteCardDay(ws1, colOffset: 30, excelRow: 12, weekDate: "16 We", amIn: "08:00", amOut: "12:00", pmIn: "13:00", pmOut: "17:00", otIn: null, otOut: null);

            var ws2 = wb.AddWorksheet("3.4");
            ws2.Cell(1, 1).Value = "Card Report";
            WriteCardHeader(ws2, colOffset: 0, name: "Sup A", id: "SUP-A", dateRange: "2026-12-16 ~ 2026-12-31");
            WriteCardDay(ws2, colOffset: 0, excelRow: 12, weekDate: "16 We", amIn: "08:00", amOut: "12:00", pmIn: "13:00", pmOut: "17:00", otIn: null, otOut: null);

            WriteCardHeader(ws2, colOffset: 15, name: "Ana", id: "99999", dateRange: "2026-12-16 ~ 2026-12-31");
            WriteCardDay(ws2, colOffset: 15, excelRow: 12, weekDate: "16 We", amIn: "08:00", amOut: "12:00", pmIn: "13:00", pmOut: "17:00", otIn: null, otOut: null);

            WriteCardHeader(ws2, colOffset: 30, name: "Blank Code", id: "", dateRange: "2026-12-16 ~ 2026-12-31");
            WriteCardDay(ws2, colOffset: 30, excelRow: 12, weekDate: "16 We", amIn: "08:00", amOut: "12:00", pmIn: "13:00", pmOut: "17:00", otIn: null, otOut: null);
        });

        string otherCompanyOnlyPath = BuildCardReportWorkbook(wb =>
        {
            var ws = wb.AddWorksheet("1.2");
            ws.Cell(1, 1).Value = "Card Report";
            WriteCardHeader(ws, colOffset: 0, name: "Ben", id: "EMP-B", dateRange: "2026-12-16 ~ 2026-12-31");
            WriteCardDay(ws, colOffset: 0, excelRow: 12, weekDate: "16 We", amIn: "08:00", amOut: "12:00", pmIn: "13:00", pmOut: "17:00", otIn: null, otOut: null);
            WriteCardDay(ws, colOffset: 0, excelRow: 13, weekDate: "17 Th", amIn: "08:00", amOut: "12:00", pmIn: "13:00", pmOut: "17:00", otIn: null, otOut: null);
        });

        try
        {
            // Zero-match file rejected BEFORE Storage upload and before any DB insert
            int uploadsBefore = _storage.UploadCount;
            var zeroRes = await _service.UploadAndExtractAsync(w.SupA, w.CompanyA, CutoffStart, otherCompanyOnlyPath);
            Assert.False(zeroRes.IsSuccess);
            Assert.Equal(ServiceErrorCode.ValidationError, zeroRes.ErrorCode);
            Assert.Contains("2 row(s) skipped", zeroRes.Message);
            Assert.Equal(uploadsBefore, _storage.UploadCount);

            await using (var db = NewDb())
            {
                Assert.Empty(await db.AttendanceFiles.ToListAsync());
                Assert.Empty(await db.AttendanceImports.ToListAsync());
            }

            // Mixed file stages only EMP-A and records SkippedRowCount = 5
            var mixedRes = await _service.UploadAndExtractAsync(w.SupA, w.CompanyA, CutoffStart, mixedPath);
            Ok(mixedRes);
            AttendanceDraftBatchDto draft = mixedRes.Data!;
            Assert.Equal(1, draft.ExtractedRowCount);
            Assert.Equal(5, draft.SkippedRowCount);
            Assert.Equal(0, draft.WarningNameMatchCount);
            Assert.Single(draft.Rows);
            Assert.Equal(w.EmployeeA, draft.Rows[0].MatchedEmployeeId);
            Assert.Equal(uploadsBefore + 1, _storage.UploadCount);

            await using (var db = NewDb())
            {
                var audit = await db.AuditLogs.SingleAsync(a => a.Action == "UPLOAD_DRAFT" && a.RecordId == draft.AttendanceFileId);
                Assert.Contains("\"skipped_row_count\":5", audit.NewValues);
            }
        }
        finally
        {
            if (File.Exists(mixedPath)) File.Delete(mixedPath);
            if (File.Exists(otherCompanyOnlyPath)) File.Delete(otherCompanyOnlyPath);
        }
    }

    // -------------------------------------------------------------------------
    // Live staged metrics, TotalPresent/TotalAbsent, stale metric reset, KEEP, and flat CSV LateMinutes
    // -------------------------------------------------------------------------

    [Fact]
    public async Task StagedImport_ComputesLiveMetricsAndTotals_ClearsStaleMetrics_RespectsKeep_AndCommitsCsvLate()
    {
        World w = await SeedAsync();
        await SetEmployeeDateHiredAsync(w.EmployeeA, new DateOnly(2026, 12, 16));
        Ok(await _config.SaveHolidayAsync(w.SupA, w.CompanyA, new DateOnly(2026, 12, 25), "Christmas", HolidayType.Regular));
        // Scheduled working days in Dec 16..31 (Mon-Fri minus Dec 25) = 11

        // Pre-seed Dec 16 (non-conflicting committed actual = 1.0) and Dec 17 (conflicting committed actual = 1.0)
        await AddDaysAsync(w.CompanyA, w.EmployeeA, new DateOnly(2026, 12, 16), 2, "PRESENT", 1m);

        string csv = WriteTempCsv(
            "EmployeeCode,Date,AmIn,AmOut,PmIn,PmOut,OtIn,OtOut,Remarks",
            "EMP-A,2026-12-17,08:00,12:00,,,,,Conflict half day 0.5",
            "EMP-A,2026-12-18,08:15,12:00,13:00,18:00,,,Full day late 15m + 1h OT",
            "EMP-A,2026-12-21,08:00,12:00,,,,,Half day 0.5",
            "EMP-A,2026-12-22,08:00,12:00,13:00,,,,Incomplete punch");

        string csvBlankPunchLate = WriteTempCsv(
            "EmployeeCode,Date,DaysWorked,LateMinutes,Remarks",
            "EMP-A,2026-12-23,1,25,Summary CSV with 25m late");

        try
        {
            var up = await _service.UploadAndExtractAsync(w.SupA, w.CompanyA, CutoffStart, csv);
            Ok(up);
            AttendanceDraftBatchDto draft = up.Data!;

            var dec17 = draft.Rows.Single(r => r.AttendanceDate == new DateOnly(2026, 12, 17));
            var dec18 = draft.Rows.Single(r => r.AttendanceDate == new DateOnly(2026, 12, 18));
            var dec21 = draft.Rows.Single(r => r.AttendanceDate == new DateOnly(2026, 12, 21));
            var dec22 = draft.Rows.Single(r => r.AttendanceDate == new DateOnly(2026, 12, 22));

            Assert.Equal(0, dec17.LateMinutes);
            Assert.Equal(0.5m, dec17.DaysWorked);
            Assert.Equal(15, dec18.LateMinutes);
            Assert.Equal(1m, dec18.OvertimeHours);
            Assert.Equal(0.5m, dec21.DaysWorked);
            Assert.Equal(AttendanceImportService.RowStatusWarningIncomplete, dec22.Status);
            Assert.Null(dec22.LateMinutes);
            Assert.Null(dec22.DaysWorked);
            Assert.Null(dec22.OvertimeHours);
            Assert.Null(dec22.UndertimeHours);

            // Persisted attendance_imports.late_minutes matches computed raw late minutes
            await using (var db = NewDb())
            {
                var persisted18 = await db.AttendanceImports.SingleAsync(i => i.ImportId == dec18.ImportId);
                Assert.Equal(15, persisted18.LateMinutes);
                var persisted22 = await db.AttendanceImports.SingleAsync(i => i.ImportId == dec22.ImportId);
                Assert.Null(persisted22.LateMinutes);
            }

            // Unresolved conflict on Dec 17 preserves existing 1.0 day:
            // Dec 16 (existing 1.0) + Dec 17 (existing 1.0) + Dec 18 (valid 1.0) + Dec 21 (valid 0.5) = 3.5 present, 7.5 absent
            Assert.Equal(3.5m, dec18.TotalPresent);
            Assert.Equal(7.5m, dec18.TotalAbsent);

            // KEEP on Dec 17 continues preserving existing 1.0 day -> 3.5 present
            var kept = await _service.ApplyBatchConflictResolutionAsync(w.SupA, w.CompanyA, draft.AttendanceFileId, AttendanceImportService.ConflictKeep);
            Ok(kept);
            Assert.Equal(3.5m, kept.Data!.Rows[0].TotalPresent);
            Assert.Equal(7.5m, kept.Data.Rows[0].TotalAbsent);

            // OVERWRITE on Dec 17 replaces existing 1.0 with staged 0.5 -> 3.0 present, 8.0 absent
            var overwritten = await _service.ApplyBatchConflictResolutionAsync(w.SupA, w.CompanyA, draft.AttendanceFileId, AttendanceImportService.ConflictOverwrite);
            Ok(overwritten);
            Assert.Equal(3.0m, overwritten.Data!.Rows[0].TotalPresent);
            Assert.Equal(8.0m, overwritten.Data.Rows[0].TotalAbsent);

            // Fixing incomplete Dec 22 to full day adds 1.0 -> 4.0 present, 7.0 absent
            var fixed22 = await _service.UpdateStagedRowAsync(w.SupA, w.CompanyA, draft.AttendanceFileId, new UpdateStagedRowRequest(
                dec22.ImportId, w.EmployeeA, "EMP-A", new DateOnly(2026, 12, 22),
                new TimeOnly(8, 0), new TimeOnly(12, 0), new TimeOnly(13, 0), new TimeOnly(17, 0), null, null, "Fixed", false, null));
            Ok(fixed22);
            Assert.Equal(4.0m, fixed22.Data!.Rows[0].TotalPresent);
            Assert.Equal(7.0m, fixed22.Data.Rows[0].TotalAbsent);

            // Excluding Dec 21 clears its preview metrics and subtracts 0.5 -> 3.5 present, 7.5 absent
            var excluded21 = await _service.UpdateStagedRowAsync(w.SupA, w.CompanyA, draft.AttendanceFileId, new UpdateStagedRowRequest(
                dec21.ImportId, w.EmployeeA, "EMP-A", new DateOnly(2026, 12, 21),
                dec21.AmIn, dec21.AmOut, null, null, null, null, null, IsExcluded: true, null));
            Ok(excluded21);
            var dec21After = excluded21.Data!.Rows.Single(r => r.ImportId == dec21.ImportId);
            Assert.Null(dec21After.DaysWorked);
            Assert.Null(dec21After.LateMinutes);
            Assert.Equal(3.5m, excluded21.Data.Rows[0].TotalPresent);
            Assert.Equal(7.5m, excluded21.Data.Rows[0].TotalAbsent);

            // Assigning an employee outside active company is rejected
            var badEmp = await _service.UpdateStagedRowAsync(w.SupA, w.CompanyA, draft.AttendanceFileId, new UpdateStagedRowRequest(
                dec22.ImportId, w.EmployeeB, "EMP-B", new DateOnly(2026, 12, 22),
                new TimeOnly(8, 0), new TimeOnly(12, 0), new TimeOnly(13, 0), new TimeOnly(17, 0), null, null, null, false, null));
            Assert.False(badEmp.IsSuccess);
            Assert.Equal(ServiceErrorCode.ValidationError, badEmp.ErrorCode);

            // Flat CSV with blank punches preserves LateMinutes through staging and commit
            var csvUp = await _service.UploadAndExtractAsync(w.SupA, w.CompanyA, CutoffStart, csvBlankPunchLate);
            Ok(csvUp);
            Assert.Equal(25, Assert.Single(csvUp.Data!.Rows).LateMinutes);
            Ok(await _service.CommitDraftBatchAsync(w.SupA, w.CompanyA, csvUp.Data.AttendanceFileId));

            await using (var db = NewDb())
            {
                var dec23 = await db.AttendanceRecords.SingleAsync(a => a.EmployeeId == w.EmployeeA && a.AttendanceDate == new DateOnly(2026, 12, 23));
                Assert.Equal(25, dec23.LateMinutes);
                Assert.Equal(1m, dec23.DaysWorked);
            }
        }
        finally
        {
            if (File.Exists(csv)) File.Delete(csv);
            if (File.Exists(csvBlankPunchLate)) File.Delete(csvBlankPunchLate);
        }
    }

    // -------------------------------------------------------------------------
    // Manual attendance insert guard for inactive employees vs existing row edit
    // -------------------------------------------------------------------------

    [Fact]
    public async Task AdjustDailyAttendance_BlocksNewInsertForInactiveEmployee_ButAllowsEditingExistingRow()
    {
        World w = await SeedAsync();
        long inactiveId = (await _employees.CreateAsync(w.Admin, new CreateEmployeeRequest(
            [w.CompanyA], "EMP-RES", "Resigned Staff", null, "DAILY", 900m, DateHired: new DateOnly(2026, 1, 1)))).Data!.EmployeeId;
        await AddDaysAsync(w.CompanyA, inactiveId, new DateOnly(2026, 12, 16), 1, "PRESENT", 1m);

        await using (var db = NewDb())
        {
            await db.Employees.Where(e => e.EmployeeId == inactiveId)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, "INACTIVE"));
        }

        // New insert for inactive employee is rejected
        var newInsert = await _service.AdjustDailyAttendanceAsync(w.SupA, w.CompanyA, new AdjustAttendanceRequest(
            "EMP-RES", new DateOnly(2026, 12, 17),
            new TimeOnly(8, 0), new TimeOnly(12, 0), new TimeOnly(13, 0), new TimeOnly(17, 0),
            "Attempted new entry"));
        Assert.False(newInsert.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, newInsert.ErrorCode);

        // Editing an existing persisted row for the inactive employee still succeeds
        var editExisting = await _service.AdjustDailyAttendanceAsync(w.SupA, w.CompanyA, new AdjustAttendanceRequest(
            "EMP-RES", new DateOnly(2026, 12, 16),
            new TimeOnly(8, 10), new TimeOnly(12, 0), new TimeOnly(13, 0), new TimeOnly(17, 0),
            "Historical correction"));
        Ok(editExisting);
        Assert.Equal(10, editExisting.Data!.Record.LateMinutes);
    }

    // -------------------------------------------------------------------------
    // Pre-hire dates accepted cleanly without cancelling post-hire absences
    // -------------------------------------------------------------------------

    [Fact]
    public async Task PreHireDates_StageAsValidWithoutError_CommitCleanly_AndDoNotCancelPostHireAbsences()
    {
        World w = await SeedAsync();
        // Employee hired mid-cutoff on Dec 21, Mon-Fri working days, Dec 25 holiday.
        // Post-hire scheduled working days in Dec 16..31: Dec 21, 22, 23, 24, 28, 29, 30, 31 = 8 days.
        await SetEmployeeDateHiredAsync(w.EmployeeA, new DateOnly(2026, 12, 21));
        Ok(await _config.SaveHolidayAsync(w.SupA, w.CompanyA, new DateOnly(2026, 12, 25), "Christmas", HolidayType.Regular));

        string csv = WriteTempCsv(
            "EmployeeCode,Date,AmIn,AmOut,PmIn,PmOut,OtIn,OtOut,Remarks",
            "EMP-A,2026-12-16,08:15,12:00,13:00,17:00,,,Pre-hire day 1",
            "EMP-A,2026-12-17,08:00,12:00,13:00,17:00,,,Pre-hire day 2",
            "EMP-A,2026-12-21,08:00,12:00,13:00,17:00,,,First post-hire day",
            "EMP-A,2026-12-22,,,,,,,Post-hire absence");

        try
        {
            var up = await _service.UploadAndExtractAsync(w.SupA, w.CompanyA, CutoffStart, csv);
            Ok(up);
            AttendanceDraftBatchDto draft = up.Data!;
            Assert.True(draft.CanCommit);
            Assert.Equal(4, draft.ValidCount);
            Assert.Equal(0, draft.ErrorCount);

            var dec16 = draft.Rows.Single(r => r.AttendanceDate == new DateOnly(2026, 12, 16));
            var dec17 = draft.Rows.Single(r => r.AttendanceDate == new DateOnly(2026, 12, 17));
            Assert.Equal(AttendanceImportService.RowStatusValid, dec16.Status);
            Assert.Null(dec16.ErrorMessage);
            Assert.Equal(1m, dec16.DaysWorked);
            Assert.Equal(15, dec16.LateMinutes);
            Assert.Equal(AttendanceImportService.RowStatusValid, dec17.Status);
            Assert.Null(dec17.ErrorMessage);

            // TotalPresent includes pre-hire worked days (Dec 16 + Dec 17 + Dec 21 = 3.0),
            // while TotalAbsent counts strictly against post-hire scheduled days (8 - 1 worked = 7.0).
            Assert.Equal(3m, dec16.TotalPresent);
            Assert.Equal(7m, dec16.TotalAbsent);

            var commit = await _service.CommitDraftBatchAsync(w.SupA, w.CompanyA, draft.AttendanceFileId);
            Ok(commit);
            Assert.Equal(4, commit.Data!.CommittedCount);

            await using var db = NewDb();
            var saved16 = await db.AttendanceRecords.SingleAsync(a => a.EmployeeId == w.EmployeeA && a.AttendanceDate == new DateOnly(2026, 12, 16));
            Assert.Equal(1m, saved16.DaysWorked);
            Assert.Equal(15, saved16.LateMinutes);
        }
        finally
        {
            if (File.Exists(csv)) File.Delete(csv);
        }
    }

    // -------------------------------------------------------------------------
    // Per-date TotalPresent deduplication and flat CSV LateMinutes preservation
    // -------------------------------------------------------------------------

    [Fact]
    public async Task StagedTotals_DeduplicatePerDateWithDuplicateErrors_AndPreserveFlatCsvLateAcrossReloadAndRemoval()
    {
        World w = await SeedAsync();
        await SetEmployeeDateHiredAsync(w.EmployeeA, new DateOnly(2026, 12, 16));
        long empA2 = (await _employees.CreateAsync(w.Admin, new CreateEmployeeRequest(
            [w.CompanyA], "EMP-A2", "Carlo Santos", null, "DAILY", 1000m, DateHired: new DateOnly(2026, 12, 16)))).Data!.EmployeeId;

        // Pre-seed Dec 16 persisted actual row (1.0) and Dec 23 persisted projected row (1.0)
        await AddDaysAsync(w.CompanyA, w.EmployeeA, new DateOnly(2026, 12, 16), 1, "PRESENT", 1m);
        Ok(await _service.SetProjectedAttendanceAsync(w.SupA, w.CompanyA, new SetProjectedAttendanceRequest(
            CutoffStart, [w.EmployeeA], [new DateOnly(2026, 12, 23)], "PRESENT", "Projected")));

        string csv = WriteTempCsv(
            "EmployeeCode,Date,DaysWorked,LateMinutes,Remarks",
            "EMP-A,2026-12-16,1,0,Conflict row 1",
            "EMP-A,2026-12-16,1,0,Duplicate error row 2",
            "EMP-A,2026-12-17,1,25,Flat CSV blank punches with 25m late",
            "EMP-A2,2026-12-18,1,5,Sibling employee row");

        try
        {
            var up = await _service.UploadAndExtractAsync(w.SupA, w.CompanyA, CutoffStart, csv);
            Ok(up);
            AttendanceDraftBatchDto draft = up.Data!;

            // Dec 16 persisted actual (1.0) counted ONCE despite duplicate ERROR row + Dec 17 valid (1.0) = 2.0
            // Non-reconciled projected Dec 23 stays excluded from actual TotalPresent.
            var empARows = draft.Rows.Where(r => r.MatchedEmployeeId == w.EmployeeA).ToList();
            Assert.Equal(2m, empARows[0].TotalPresent);
            Assert.Equal(25, empARows.Single(r => r.AttendanceDate == new DateOnly(2026, 12, 17)).LateMinutes);

            // Draft reload preserves flat CSV LateMinutes
            var reloaded = await _service.GetDraftBatchAsync(w.SupA, w.CompanyA, draft.AttendanceFileId);
            Ok(reloaded);
            Assert.Equal(25, reloaded.Data!.Rows.Single(r => r.AttendanceDate == new DateOnly(2026, 12, 17)).LateMinutes);

            // Removing sibling employee triggers ValidateStagedRows and still preserves flat CSV LateMinutes
            var afterSiblingRemoval = await _service.RemoveStagedEmployeeAsync(
                w.SupA, w.CompanyA, draft.AttendanceFileId, empA2, "EMP-A2", "Carlo Santos");
            Ok(afterSiblingRemoval);
            Assert.Equal(25, afterSiblingRemoval.Data!.Rows.Single(r => r.AttendanceDate == new DateOnly(2026, 12, 17)).LateMinutes);
        }
        finally
        {
            if (File.Exists(csv)) File.Delete(csv);
        }
    }

    // -------------------------------------------------------------------------
    // Staged employee removal (matched, unmatched, zero-row draft, audit, auth, conflict)
    // -------------------------------------------------------------------------

    [Fact]
    public async Task RemoveStagedEmployee_DeletesMatchedAndUnmatchedRows_Audits_AllowsZeroRowReupload_AndEnforcesGuards()
    {
        World w = await SeedAsync();
        await SetEmployeeDateHiredAsync(w.EmployeeA, new DateOnly(2026, 1, 1));
        long empA2 = (await _employees.CreateAsync(w.Admin, new CreateEmployeeRequest(
            [w.CompanyA], "EMP-A2", "Carlo Santos", null, "DAILY", 1000m, DateHired: new DateOnly(2026, 1, 1)))).Data!.EmployeeId;

        string csv = WriteTempCsv(
            "EmployeeCode,Date,AmIn,AmOut,PmIn,PmOut,OtIn,OtOut,Remarks",
            "EMP-A,2026-12-16,08:00,12:00,13:00,17:00,,,A day 1",
            "EMP-A,2026-12-17,08:00,12:00,13:00,17:00,,,A day 2",
            "EMP-A2,2026-12-16,08:00,12:00,13:00,17:00,,,A2 day 1",
            "EMP-A2,2026-12-17,08:00,12:00,13:00,17:00,,,A2 day 2");

        try
        {
            var up = await _service.UploadAndExtractAsync(w.SupA, w.CompanyA, CutoffStart, csv);
            Ok(up);
            long fileId = up.Data!.AttendanceFileId;

            // Inject a legacy unmatched staged row to verify (EmployeeCode, RawEmployeeName) deletion path
            await using (var db = NewDb())
            {
                db.AttendanceImports.Add(new AttendanceImportEntity
                {
                    AttendanceFileId = fileId,
                    RowNumber = 99,
                    EmployeeCode = "LEGACY-9",
                    RawEmployeeName = "Legacy Staff",
                    MatchedEmployeeId = null,
                    AttendanceDate = new DateOnly(2026, 12, 18),
                    Status = AttendanceImportService.RowStatusError,
                    ErrorMessage = "Unmatched",
                    UpdatedAt = _clock.GetUtcNow()
                });
                var file = await db.AttendanceFiles.SingleAsync(f => f.AttendanceFileId == fileId);
                file.ExtractedRowCount = 5;
                await db.SaveChangesAsync();
            }

            // Cross-company Supervisor and Admin are denied
            Assert.Equal(ServiceErrorCode.Forbidden, (await _service.RemoveStagedEmployeeAsync(w.SupB, w.CompanyA, fileId, empA2, "EMP-A2", "Carlo Santos")).ErrorCode);
            Assert.Equal(ServiceErrorCode.Forbidden, (await _service.RemoveStagedEmployeeAsync(w.Admin, w.CompanyA, fileId, empA2, "EMP-A2", "Carlo Santos")).ErrorCode);

            // Remove unmatched row using trimmed case-insensitive (EmployeeCode, RawEmployeeName)
            var remLegacy = await _service.RemoveStagedEmployeeAsync(w.SupA, w.CompanyA, fileId, null, "  legacy-9 ", " legacy staff ");
            Ok(remLegacy);
            Assert.Equal(4, remLegacy.Data!.ExtractedRowCount);
            Assert.DoesNotContain(remLegacy.Data.Rows, r => r.MatchedEmployeeId == null);

            // Remove matched employee EMP-A2 -> deletes both rows, updates extracted_row_count, writes audit log
            var remA2 = await _service.RemoveStagedEmployeeAsync(w.SupA, w.CompanyA, fileId, empA2, "EMP-A2", "Carlo Santos");
            Ok(remA2);
            Assert.Equal(2, remA2.Data!.ExtractedRowCount);
            Assert.All(remA2.Data.Rows, r => Assert.Equal(w.EmployeeA, r.MatchedEmployeeId));
            Assert.True(remA2.Data.CanCommit);

            await using (var db = NewDb())
            {
                var audit = await db.AuditLogs
                    .OrderByDescending(a => a.AuditId)
                    .FirstAsync(a => a.Action == "REMOVE_STAGED_EMPLOYEE" && a.RecordId == fileId);
                Assert.Equal("attendance_files", audit.TableName);
                Assert.Contains($"\"employee_id\":{empA2}", audit.NewValues);
                Assert.Contains("\"deleted_row_count\":2", audit.NewValues);
            }

            // Removing non-existent employee returns NotFound
            var notFound = await _service.RemoveStagedEmployeeAsync(w.SupA, w.CompanyA, fileId, empA2, "EMP-A2", "Carlo Santos");
            Assert.Equal(ServiceErrorCode.NotFound, notFound.ErrorCode);

            // Remove last employee EMP-A -> 0 rows remain, CanCommit becomes false
            var remA = await _service.RemoveStagedEmployeeAsync(w.SupA, w.CompanyA, fileId, w.EmployeeA, "EMP-A", "Ana");
            Ok(remA);
            Assert.Equal(0, remA.Data!.ExtractedRowCount);
            Assert.Empty(remA.Data.Rows);
            Assert.False(remA.Data.CanCommit);

            // Re-uploading the exact same file succeeds without triggering DuplicateFileDetected
            var reupload = await _service.UploadAndExtractAsync(w.SupA, w.CompanyA, CutoffStart, csv);
            Ok(reupload);
            Assert.Equal(4, reupload.Data!.ExtractedRowCount);

            // Removing from a cancelled draft returns Conflict
            Ok(await _service.CancelDraftBatchAsync(w.SupA, w.CompanyA, reupload.Data.AttendanceFileId));
            var conflict = await _service.RemoveStagedEmployeeAsync(w.SupA, w.CompanyA, reupload.Data.AttendanceFileId, w.EmployeeA, "EMP-A", "Ana");
            Assert.Equal(ServiceErrorCode.Conflict, conflict.ErrorCode);
        }
        finally
        {
            if (File.Exists(csv)) File.Delete(csv);
        }
    }

    // -------------------------------------------------------------------------
    // Saved-only Summary Review, ActiveEmployeesWithoutAttendance, inactive rules, and advance Projected Days
    // -------------------------------------------------------------------------

    [Fact]
    public async Task SummaryReview_ShowsSavedEmployeesOnly_TracksMissingActiveRoster_AndAdvanceProjectedFeedsPayroll()
    {
        World w = await SeedAsync();
        await SetEmployeeDateHiredAsync(w.EmployeeA, new DateOnly(2026, 12, 16));
        Ok(await _config.SaveHolidayAsync(w.SupA, w.CompanyA, new DateOnly(2026, 12, 25), "Christmas", HolidayType.Regular));

        long empA2 = (await _employees.CreateAsync(w.Admin, new CreateEmployeeRequest(
            [w.CompanyA], "EMP-A2", "Carlo Santos", null, "DAILY", 1000m, DateHired: new DateOnly(2026, 12, 16)))).Data!.EmployeeId;
        long inactiveId = (await _employees.CreateAsync(w.Admin, new CreateEmployeeRequest(
            [w.CompanyA], "EMP-INACT", "Inactive Person", null, "DAILY", 900m, DateHired: new DateOnly(2026, 12, 16)))).Data!.EmployeeId;

        // EmployeeA has 1 PRESENT day; Inactive Person has 1 PRESENT + 1 explicit UNCONFIRMED row; EmployeeA2 has 0 saved rows
        await AddDaysAsync(w.CompanyA, w.EmployeeA, new DateOnly(2026, 12, 16), 1, "PRESENT", 1m);
        await AddDaysAsync(w.CompanyA, inactiveId, new DateOnly(2026, 12, 16), 1, "PRESENT", 1m);
        await AddDaysAsync(w.CompanyA, inactiveId, new DateOnly(2026, 12, 17), 1, PunchMetrics.Unconfirmed.Status, 0m);

        await using (var db = NewDb())
        {
            await db.Employees.Where(e => e.EmployeeId == inactiveId)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, "INACTIVE"));
        }

        var summary = await _service.GetAttendanceSummaryAsync(w.SupA, w.CompanyA, CutoffStart);
        Ok(summary);

        // Displayed rows include ONLY EmployeeA and Inactive Person (EmployeeA2 is hidden)
        Assert.Equal(2, summary.Data!.Employees.Count);
        Assert.DoesNotContain(summary.Data.Employees, e => e.EmployeeId == empA2);

        var rowA = summary.Data.Employees.Single(e => e.EmployeeId == w.EmployeeA);
        var rowInactive = summary.Data.Employees.Single(e => e.EmployeeId == inactiveId);
        Assert.Equal(10, rowA.UnconfirmedDays); // 11 scheduled - 1 saved
        Assert.Equal(0, rowInactive.ScheduledWorkingDays);
        Assert.Equal(1, rowInactive.UnconfirmedDays); // explicit UNCONFIRMED only, no virtual days
        Assert.Equal(11, summary.Data.TotalUnconfirmedDays); // 10 + 1 across displayed employees only

        // Missing active roster banner data lists strictly EmployeeA2
        var missingEmp = Assert.Single(summary.Data.ActiveEmployeesWithoutAttendance);
        Assert.Equal(empA2, missingEmp.EmployeeId);

        // CountUnconfirmedAttendanceAsync STILL counts all active employees (10 for A + 11 for A2 + 1 explicit for inactive = 22)
        await using (var db = NewDb())
        {
            SettingHistory hist = await SettingHistory.LoadAsync(db, w.CompanyA, CancellationToken.None);
            PayrollPeriod period = PaySchedule.ForDate(CutoffStart, hist);
            int totalBlocking = await AttendanceUnconfirmedHelper.CountUnconfirmedAttendanceAsync(db, w.CompanyA, period, CancellationToken.None);
            Assert.Equal(22, totalBlocking);
        }

        // Advance Projected Attendance for EmployeeA2 on future working day Dec 31 (today is Dec 22)
        var proj = await _service.SetProjectedAttendanceAsync(w.SupA, w.CompanyA, new SetProjectedAttendanceRequest(
            CutoffStart, [empA2], [new DateOnly(2026, 12, 31)], "PRESENT", "Advance payroll declaration"));
        Ok(proj);
        Assert.Equal(1, proj.Data!.UpdatedCount);

        // EmployeeA2 now appears in Summary Review with 1.0 projected day and leaves ActiveEmployeesWithoutAttendance
        var summaryAfterProj = await _service.GetAttendanceSummaryAsync(w.SupA, w.CompanyA, CutoffStart);
        Ok(summaryAfterProj);
        var rowA2 = summaryAfterProj.Data!.Employees.Single(e => e.EmployeeId == empA2);
        Assert.Equal(1m, rowA2.ProjectedDaysWorked);
        Assert.Empty(summaryAfterProj.Data.ActiveEmployeesWithoutAttendance);

        // AttendanceRecalculator preserves projected rows and PayrollRunService includes them in advance payroll
        await using (var db = NewDb())
        {
            CompanyShifts shifts = await CompanyShifts.LoadAsync(db, w.CompanyA, CancellationToken.None);
            ShiftEntity defaultShift = shifts.For(null);
            RecalculationResult recalc = await AttendanceRecalculator.RunAsync(
                db, w.CompanyA, defaultShift, [empA2], w.EmployeeA, _clock.GetUtcNow(), CancellationToken.None);
            Assert.True(recalc.DaysChanged >= 0);
            var savedProj = await db.AttendanceRecords.SingleAsync(a => a.EmployeeId == empA2 && a.AttendanceDate == new DateOnly(2026, 12, 31));
            Assert.True(savedProj.IsProjected);
            Assert.Equal(1m, savedProj.DaysWorked);
        }

        var sheet = await _runs.GetAsync(w.SupA, w.CompanyA, CutoffStart);
        Ok(sheet);
        var a2PayRow = sheet.Data!.Rows.Single(r => r.Employee.EmployeeId == "EMP-A2");
        Assert.False(a2PayRow.HasNoAttendance);
        Assert.Equal(1000m, a2PayRow.Pay.BasicEarned);
        Assert.Equal(1000m, a2PayRow.Pay.BasicPay);
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private async Task SetEmployeeDateHiredAsync(long employeeId, DateOnly hired)
    {
        await using var db = NewDb();
        await db.Employees.Where(e => e.EmployeeId == employeeId)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.DateHired, hired));
    }

    private static string BuildCardReportWorkbook(Action<XLWorkbook> build)
    {
        string path = Path.Combine(Path.GetTempPath(), $"mct-card-{Guid.NewGuid():N}.xlsx");
        using var wb = new XLWorkbook();
        build(wb);
        wb.SaveAs(path);
        return path;
    }

    private static void WriteCardHeader(IXLWorksheet ws, int colOffset, string name, string id, string dateRange)
    {
        int c = colOffset + 1; // ClosedXML is 1-based
        ws.Cell(3, c + 9).Value = name;
        ws.Cell(4, c + 1).Value = dateRange;
        ws.Cell(4, c + 9).Value = id;
    }

    private static void WriteCardDay(
        IXLWorksheet ws,
        int colOffset,
        int excelRow,
        string weekDate,
        string? amIn,
        string? amOut,
        string? pmIn,
        string? pmOut,
        string? otIn,
        string? otOut)
    {
        int c = colOffset + 1;
        ws.Cell(excelRow, c + 0).Value = weekDate;
        if (amIn is not null) ws.Cell(excelRow, c + 1).Value = amIn;
        if (amOut is not null) ws.Cell(excelRow, c + 3).Value = amOut;
        if (pmIn is not null) ws.Cell(excelRow, c + 6).Value = pmIn;
        if (pmOut is not null) ws.Cell(excelRow, c + 8).Value = pmOut;
        if (otIn is not null) ws.Cell(excelRow, c + 10).Value = otIn;
        if (otOut is not null) ws.Cell(excelRow, c + 12).Value = otOut;
    }

    private static string WriteTempCsv(params string[] lines)
    {
        string path = Path.Combine(Path.GetTempPath(), $"mct-csv-{Guid.NewGuid():N}.csv");
        File.WriteAllLines(path, lines);
        return path;
    }

    private sealed class InMemorySupabaseStorageClient : ISupabaseStorageClient
    {
        private readonly Dictionary<string, (byte[] Bytes, string Compression)> _objects = new();

        public long MaxAllowedBytes => 10L * 1024 * 1024;
        public int UploadCount { get; private set; }
        public int DeleteCount { get; private set; }

        public Task<ServiceResult<StorageUploadOutcome>> UploadAdaptiveAsync(
            long companyId, string fileName, ReadOnlyMemory<byte> rawBytes, CancellationToken ct = default)
        {
            UploadCount++;
            byte[] compressed = SupabaseStorageClient.CompressGzip(rawBytes.Span);
            bool useGzip = compressed.Length < rawBytes.Length;
            byte[] payload = useGzip ? compressed : rawBytes.ToArray();
            string comp = useGzip ? "GZIP" : "NONE";
            string path = $"{companyId}/{Guid.NewGuid():N}_{SupabaseStorageClient.SanitizeFileNameBase(Path.GetFileNameWithoutExtension(fileName))}{(useGzip ? ".gz" : Path.GetExtension(fileName))}";
            _objects[path] = (payload, comp);
            return Task.FromResult(ServiceResult<StorageUploadOutcome>.Ok(new StorageUploadOutcome(
                "attendance-files",
                path,
                comp,
                SupabaseStorageClient.ResolveOriginalContentType(fileName),
                rawBytes.Length,
                payload.Length)));
        }

        public Task<ServiceResult<byte[]>> DownloadAndDecompressAsync(
            string bucket, string storagePath, string compression, CancellationToken ct = default)
        {
            if (!_objects.TryGetValue(storagePath, out var obj))
            {
                return Task.FromResult(ServiceResult<byte[]>.Fail(ServiceErrorCode.NotFound, "Not found"));
            }

            byte[] result = string.Equals(compression, "GZIP", StringComparison.OrdinalIgnoreCase)
                ? SupabaseStorageClient.DecompressGzip(obj.Bytes)
                : obj.Bytes;
            return Task.FromResult(ServiceResult<byte[]>.Ok(result));
        }

        public Task<ServiceResult<bool>> DeleteObjectAsync(string bucket, string storagePath, CancellationToken ct = default)
        {
            DeleteCount++;
            _objects.Remove(storagePath);
            return Task.FromResult(ServiceResult<bool>.Ok(true));
        }
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }
}
