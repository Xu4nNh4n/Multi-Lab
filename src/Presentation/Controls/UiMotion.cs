using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RobloxMultiLab;

// One UI timer per visible, active form. Only controls with an active effect
// repaint. Ambient effects sleep between short pulses; no workers or threads.
internal sealed class UiMotion : IDisposable
{
    sealed record Transition(Control Control, string Channel, long Start, int Duration, Action<float> Update);
    sealed record Ambient(Control Control, Func<long, bool> Tick, Action Reset);
    static readonly ConditionalWeakTable<Form, UiMotion> owners = new();
    static bool preference = true;
    internal static string Level { get; private set; } = "rich";
    internal static bool Expanded => Level != "light";
    static long systemChecked;
    static bool systemAllows;
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SystemParametersInfoW(uint action, uint parameter, [MarshalAs(UnmanagedType.Bool)] out bool result, uint flags);
    static event Action? PreferenceChanged;
    readonly Form owner;
    readonly Func<bool> isActive;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 33 };
    readonly Dictionary<(Control Control, string Channel), Transition> transitions = [];
    readonly Dictionary<Control, Ambient> ambients = [];
    bool disposed;
    internal static bool Allowed
    {
        get
        {
            if (!preference) return false;
            long now = Environment.TickCount64;
            if (now - systemChecked >= 1000)
            {
                systemAllows = SystemParametersInfoW(0x1042, 0, out bool enabled, 0) && enabled && !SystemInformation.HighContrast;
                systemChecked = now;
            }
            return systemAllows;
        }
    }
    internal bool Running => timer.Enabled;
    internal static UiMotion For(Form form) => owners.GetValue(form, value => new UiMotion(value));
    internal static void Forget(Control control)
    { if (control.FindForm() is { } form && owners.TryGetValue(form, out var motion)) motion.Remove(control); }
    internal static void SetPreference(bool enabled)
        => Configure(enabled, Level);
    internal static void Configure(bool enabled, string level)
    {
        if (level is not ("light" or "balanced" or "rich")) throw new ArgumentException("Mức hiệu ứng chưa hợp lệ.");
        if (preference == enabled && Level == level) return;
        preference = enabled; Level = level; systemChecked = 0; PreferenceChanged?.Invoke();
    }
    internal static Color Blend(Color from, Color to, float amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        int Mix(int a, int b) => (int)Math.Round(a + (b - a) * amount);
        return Color.FromArgb(Mix(from.A, to.A), Mix(from.R, to.R), Mix(from.G, to.G), Mix(from.B, to.B));
    }
    internal static void Animate(Control control, Action<float> update, int duration = 160, string channel = "state")
    {
        if (control.FindForm() is not { } form) { update(1); return; }
        For(form).Start(control, update, duration, channel);
    }
    internal UiMotion(Form owner, Func<bool>? isActive = null)
    {
        this.owner = owner; this.isActive = isActive ?? (() => Form.ActiveForm == owner);
        timer.Tick += Tick;
        owner.Shown += OwnerChanged; owner.VisibleChanged += OwnerChanged; owner.Resize += OwnerChanged;
        owner.Activated += OwnerChanged; owner.Deactivate += OwnerChanged; owner.FormClosed += Closed;
        PreferenceChanged += OwnerChanged;
    }
    bool CanRun => !disposed && Allowed && owner.Visible && owner.WindowState != FormWindowState.Minimized && isActive();
    internal void Start(Control control, Action<float> update, int duration = 160, string channel = "state")
    {
        var key = (control, channel); transitions.Remove(key);
        if (!CanRun || !control.Visible || control.IsDisposed) { if (!control.IsDisposed) update(1); return; }
        transitions[key] = new(control, channel, Environment.TickCount64, Math.Clamp(duration, 60, 400), update);
        timer.Interval = 33; timer.Start();
    }
    internal void AddAmbient(Control control, Func<long, bool> tick, Action reset)
    { if (disposed) return; ambients[control] = new(control, tick, reset); Refresh(); }
    internal void Remove(Control control)
    {
        foreach (var key in transitions.Keys.Where(key => key.Control == control).ToArray()) transitions.Remove(key);
        if (ambients.Remove(control, out var ambient)) ambient.Reset();
        Refresh();
    }
    void OwnerChanged(object? sender, EventArgs e) => Refresh();
    void OwnerChanged() => Refresh();
    void Closed(object? sender, FormClosedEventArgs e) => Dispose();
    void Refresh()
    {
        if (disposed) return;
        if (!CanRun)
        {
            timer.Stop();
            foreach (var transition in transitions.Values.ToArray()) if (!transition.Control.IsDisposed) transition.Update(1);
            transitions.Clear();
            foreach (var ambient in ambients.Values.ToArray()) if (!ambient.Control.IsDisposed) ambient.Reset();
            return;
        }
        if (transitions.Count == 0 && ambients.Count == 0) timer.Stop();
        else { timer.Interval = transitions.Count == 0 ? 500 : 33; timer.Start(); }
    }
    void Tick(object? sender, EventArgs e)
    {
        if (!CanRun) { Refresh(); return; }
        long now = Environment.TickCount64;
        foreach (var transition in transitions.Values.ToArray())
        {
            var key = (transition.Control, transition.Channel);
            if (transition.Control.IsDisposed || !transition.Control.Visible)
            {
                transitions.Remove(key);
                if (!transition.Control.IsDisposed) transition.Update(1);
                continue;
            }
            float linear = Math.Clamp((now - transition.Start) / (float)transition.Duration, 0, 1);
            float eased = 1 - MathF.Pow(1 - linear, 3);
            if (linear >= 1) transitions.Remove(key);
            transition.Update(eased);
        }
        bool ambientActive = false;
        foreach (var ambient in ambients.Values.ToArray())
        {
            if (ambient.Control.IsDisposed) { ambients.Remove(ambient.Control); continue; }
            if (ambient.Control.Visible) ambientActive |= ambient.Tick(now);
        }
        if (transitions.Count == 0 && ambients.Count == 0) timer.Stop();
        else timer.Interval = transitions.Count != 0 ? 33 : ambientActive ? Level == "rich" ? 50 : 66 : 500;
    }
    public void Dispose()
    {
        if (disposed) return;
        timer.Stop(); transitions.Clear();
        foreach (var ambient in ambients.Values.ToArray()) if (!ambient.Control.IsDisposed) ambient.Reset();
        ambients.Clear(); disposed = true; timer.Dispose();
        owner.Shown -= OwnerChanged; owner.VisibleChanged -= OwnerChanged; owner.Resize -= OwnerChanged;
        owner.Activated -= OwnerChanged; owner.Deactivate -= OwnerChanged; owner.FormClosed -= Closed;
        PreferenceChanged -= OwnerChanged;
    }
}
