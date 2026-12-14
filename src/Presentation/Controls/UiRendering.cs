using System.Reflection;

namespace RobloxMultiLab;

internal static class UiRendering
{
    static readonly PropertyInfo BufferProperty = typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic)!;
    // Managed containers have separate windows from Form. Buffering only Form
    // leaves those transparent child layouts erasing on the screen separately.
    internal static void BufferTree(Control root)
    {
        if (root is Panel or UserControl or DataGridView or ListView) BufferProperty.SetValue(root, true);
        foreach (Control child in root.Controls) BufferTree(child);
    }
    internal static void UpdateRows(DataGridView grid, IReadOnlyList<(object Identity, object?[] Values, object? Tag)> entries)
    {
        var current = grid.Rows.Cast<DataGridViewRow>().ToArray();
        var wanted = entries.Select(e => e.Identity).ToHashSet();
        foreach (var row in current) if (row.HeaderCell.Tag is not { } key || !wanted.Contains(key)) grid.Rows.Remove(row);
        foreach (var entry in entries)
        {
            var row = grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => Equals(r.HeaderCell.Tag, entry.Identity));
            if (row == null) { int index = grid.Rows.Add(); row = grid.Rows[index]; row.HeaderCell.Tag = entry.Identity; }
            for (int i = 0; i < entry.Values.Length; i++) if (!Equals(row.Cells[i].Value, entry.Values[i])) row.Cells[i].Value = entry.Values[i];
            row.Tag = entry.Tag;
        }
    }
    internal static int UpdateListRows(ListView list, IReadOnlyList<(string Identity, string[] Values, object? Tag, Color Color, string Tooltip)> entries)
    {
        var wanted = entries.Select(entry => entry.Identity).ToHashSet();
        var current = list.Items.Cast<ListViewItem>().ToDictionary(row => row.Name);
        var changes = new List<Action>();
        foreach (var row in current.Values)
            if (!wanted.Contains(row.Name)) changes.Add(() => list.Items.Remove(row));
        foreach (var entry in entries)
        {
            if (!current.TryGetValue(entry.Identity, out var row))
            {
                changes.Add(() => list.Items.Add(new ListViewItem(entry.Values) { Name = entry.Identity, Tag = entry.Tag, ForeColor = entry.Color, ToolTipText = entry.Tooltip }));
                continue;
            }
            row.Tag = entry.Tag;
            for (int i = 0; i < entry.Values.Length; i++)
            {
                int column = i;
                if (row.SubItems[column].Text != entry.Values[column]) changes.Add(() => row.SubItems[column].Text = entry.Values[column]);
            }
            if (row.ForeColor != entry.Color) changes.Add(() => row.ForeColor = entry.Color);
            if (row.ToolTipText != entry.Tooltip) changes.Add(() => row.ToolTipText = entry.Tooltip);
        }
        // WM_SETREDRAW / EndUpdate can repaint the native list even when no row
        // changed. Leave both the list and its selection alone on an idle tick.
        if (changes.Count == 0) return 0;
        list.BeginUpdate();
        try { foreach (var change in changes) change(); }
        finally { list.EndUpdate(); }
        return changes.Count;
    }
}
