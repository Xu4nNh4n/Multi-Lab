using System.Reflection;

namespace RobloxMultiLab;

internal static class UiRendering
{
    static readonly PropertyInfo BufferProperty = typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic)!;
    // Managed containers have separate windows from Form. Buffering only Form
    // leaves those transparent child layouts erasing on the screen separately.
    internal static void BufferTree(Control root)
    {
        if (root is Panel or UserControl or DataGridView) BufferProperty.SetValue(root, true);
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
}
