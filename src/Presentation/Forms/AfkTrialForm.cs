namespace RobloxMultiLab;

// Explicit diagnostic view of the same integrated panel, used when a previous
// manager must keep its live Roblox session locks. No game/credential guard is
// acquired, released or transferred here. Normal app launch stays one process.
internal sealed class AfkTrialForm : Form
{
    readonly AntiAfkPanel panel = new();
    bool closing, complete;
    internal AfkTrialForm()
    {
        Text = "Multi Lab · thử ESC ×2"; Size = new(1240, 900); MinimumSize = new(1100, 780);
        BackColor = LabTheme.Background; Font = LabTheme.Body; Padding = new(18);
        Controls.Add(panel); UiRendering.BufferTree(this);
        panel.HideRequested += () => WindowState = FormWindowState.Minimized;
        FormClosing += async (_, e) =>
        {
            if (complete) return;
            e.Cancel = true; if (closing) return;
            closing = true; Enabled = false; await panel.ShutdownAsync(); complete = true; BeginInvoke(() => Close());
        };
    }
}
