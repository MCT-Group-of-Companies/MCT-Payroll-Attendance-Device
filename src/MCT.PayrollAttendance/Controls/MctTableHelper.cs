using MCT.PayrollAttendance.Configuration;

namespace MCT.PayrollAttendance.Controls;

/// <summary>
/// Shared factory and status tag helpers for AntdUI.Table across all MCT pages and modals.
/// </summary>
public static class MctTableHelper
{
    public static AntdUI.Table CreateTable(int rowHeight = 42, int headerHeight = 38)
    {
        int baseRowHeight = rowHeight;
        var table = new AntdUI.Table
        {
            Dock = DockStyle.Fill,
            Bordered = false,
            RowHeight = rowHeight,
            RowHeightHeader = headerHeight,
            AutoSizeColumnsMode = AntdUI.ColumnsMode.Fill,
            Gap = 4,
            BackColor = AppTheme.Colors.SurfaceWhite,
            RowHoverBg = AppTheme.Colors.SurfaceInput,
            RowSelectedBg = Color.FromArgb(232, 244, 255),
            RowSelectedFore = AppTheme.Colors.TextDark,
            EmptyHeader = true,
            EmptyText = "No data",
            Font = AppTheme.Typography.CreateFont(9f, FontStyle.Regular)
        };

        void FitRows()
        {
            int count = table.RowCount;
            if (count <= 0 || table.Height <= headerHeight + 20)
            {
                return;
            }
            int available = table.Height - headerHeight - 4;
            int maxRowH = Math.Max(30, available / count);
            int target = Math.Min(baseRowHeight, maxRowH);
            if (table.RowHeight != target)
            {
                table.RowHeight = target;
            }
        }

        table.SizeChanged += (_, _) => FitRows();
        table.HandleCreated += (_, _) => FitRows();
        return table;
    }

    public static AntdUI.CellTag CreateStatusTag(string status) => status switch
    {
        "Active" or "Early" or "Approved" or "Released" or "Paid" or "Complete" or "Ready" or "Valid" or "VALID" or "COMMITTED" or "APPLIED"
            => new AntdUI.CellTag(status, AntdUI.TTypeMini.Success),
        "Unconfirmed" or "Incomplete" or "Conflict" or "WARNING_CONFLICT" or "WARNING_INCOMPLETE" or "WARNING_NAME_MATCH" or "PENDING" or "Draft" or "DRAFT"
            => new AntdUI.CellTag(status, AntdUI.TTypeMini.Warn),
        "Late" or "Absent" or "Needs Fix" or "Inactive" or "Resigned" or "Terminated" or "Ended" or "Cancelled" or "CANCELLED" or "Error" or "ERROR"
            => new AntdUI.CellTag(status, AntdUI.TTypeMini.Error),
        "Edited" or "Half Day" or "Projected" or "Overtime Only" or "Reconcile"
            => new AntdUI.CellTag(status, AntdUI.TTypeMini.Primary),
        "Keep" or "Excluded" or "EXCLUDED"
            => new AntdUI.CellTag(status, AntdUI.TTypeMini.Default),
        "Overwrite"
            => new AntdUI.CellTag(status, AntdUI.TTypeMini.Info),
        _ => new AntdUI.CellTag(status, AntdUI.TTypeMini.Info)
    };
}
