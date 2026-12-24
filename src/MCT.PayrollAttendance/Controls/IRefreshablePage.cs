namespace MCT.PayrollAttendance.Controls;

/// <summary>A page that can get newer data while it keeps showing what it already has.</summary>
public interface IRefreshablePage
{
    Task RefreshDataAsync();
}
