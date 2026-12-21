using MCT.PayrollAttendance.Configuration;

namespace MCT.PayrollAttendance.Controls;

/// <summary>
/// Shared helper for opening AntdUI rounded popup menus anchored to buttons or grid cells.
/// </summary>
public static class PopupMenuHelper
{
    public static void Show(Control anchor, Point clientPoint, params (string Label, Action OnClick)[] entries)
    {
        var actionMap = new Dictionary<string, Action>(StringComparer.Ordinal);
        var items = new AntdUI.IContextMenuStripItem[entries.Length];
        for (int i = 0; i < entries.Length; i++)
        {
            string label = entries[i].Label;
            actionMap[label] = entries[i].OnClick;
            items[i] = new AntdUI.ContextMenuStripItem(label);
        }

        var config = new AntdUI.ContextMenuStrip.Config(
            anchor,
            clicked =>
            {
                if (clicked is AntdUI.ContextMenuStripItem item &&
                    item.Text is not null &&
                    actionMap.TryGetValue(item.Text, out var handler))
                {
                    handler();
                }
            },
            items)
        {
            Radius = 10,
            Font = AppTheme.Typography.Body(),
            Location = anchor.PointToScreen(clientPoint)
        };

        AntdUI.ContextMenuStrip.open(config);
    }
}
