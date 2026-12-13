namespace RobloxMultiLab;

// Native checkbox painting preserves Windows input and accessibility behavior.
internal sealed class LabCheckBox : CheckBox
{
    public LabCheckBox()
    {
        FlatStyle = FlatStyle.Flat; UseVisualStyleBackColor = false;
        BackColor = LabTheme.Surface; ForeColor = LabTheme.Text;
        FlatAppearance.BorderColor = LabTheme.Muted;
        FlatAppearance.CheckedBackColor = LabTheme.Raised;
        Cursor = Cursors.Hand;
    }
}
