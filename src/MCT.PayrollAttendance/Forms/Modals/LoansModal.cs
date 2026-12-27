using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Pages;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>Every loan, advance, and cash bond the active company collects, also from people who have left it.</summary>
public sealed class LoansModal : BaseModalForm
{
    /// <summary>True once something changed, so the page behind reloads.</summary>
    public bool HasChanges { get; private set; }

    public LoansModal()
    {
        Size = new Size(1080, 620);
        var loans = new LoanListControl { BackColor = AppTheme.Colors.SurfaceModal };
        loans.Changed += (_, _) => HasChanges = true;

        var body = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceModal, Padding = new Padding(24, 14, 24, 10) };
        body.Controls.Add(loans);
        Controls.Add(body);
        Controls.Add(BuildUnifiedFooter(
            UiKit.Button("Close", AppButtonVariant.SecondaryOutline, Close, 42),
            UiKit.Button("+ Add Loan or Bond", AppButtonVariant.PrimaryStandard, loans.AddAsync, 42)));
        Controls.Add(BuildUnifiedHeader("Loans, Advances, and Cash Bonds"));
    }
}
