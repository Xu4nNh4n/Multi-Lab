namespace RobloxMultiLab;

internal static class NativeClientTests
{
    static void Check(bool value, string reason) { if (!value) throw new Exception(reason); }
    internal static (string Name, Action Run)[] All =>
    [
        ("Native login without owned guard never starts while a Roblox client exists", Existing),
        ("Native login refuses a new client or failed scan and launches only fixed app arguments", Recheck),
        ("Additional native client requires owned guard and refuses guard loss before start", Guarded),
        ("Startup graphics preparation runs only after guard checks and cannot bypass a guard lost during preparation", Preparation),
        ("Roblox trust gate rejects an unsigned file and a valid Microsoft signer without executing either", PlayerSignature)
    ];
    static void Existing()
    {
        int started = 0, resolved = 0;
        bool blocked = false;
        try { NativeClientLogin.OpenChecked(() => 1, () => { resolved++; return "unused"; }, _ => ++started); }
        catch (AccountException ex) { blocked = ex.Code == "NATIVE_LOGIN_CLIENT_RUNNING"; }
        Check(blocked && started == 0 && resolved == 0, "must preserve the existing game before touching launch path");
    }
    static void Recheck()
    {
        int scans = 0, started = 0; bool blocked = false;
        try { NativeClientLogin.OpenChecked(() => scans++ == 0 ? 0 : 1, () => @"C:\Synthetic\RobloxPlayerBeta.exe", _ => ++started); }
        catch (AccountException) { blocked = true; }
        Check(blocked && started == 0, "late appearing client must block startup");
        try { NativeClientLogin.OpenChecked(() => throw new IOException("synthetic scan failure"), () => "unused", _ => ++started); }
        catch (IOException) { }
        Check(started == 0, "scan failure must not mean no clients");
        int pid = NativeClientLogin.OpenChecked(() => 0, () => @"C:\Synthetic\RobloxPlayerBeta.exe", info =>
        {
            Check(!info.UseShellExecute && info.ArgumentList.SequenceEqual(new[] { "-app" }), "only native app argument, no cookie, ticket, logout or game ID");
            return 123;
        });
        Check(pid == 123, "synthetic successful startup result");
    }
    static void Guarded()
    {
        int called = 0;
        int result = NativeClientLogin.OpenChecked(() => 1, () => @"C:\Synthetic\RobloxPlayerBeta.exe", info =>
        {
            called++; Check(info.ArgumentList.SequenceEqual(new[] { "-app" }), "additional native client must not inject account data"); return 321;
        }, () => RunState.Holding);
        Check(called == 1 && result == 321, "owned guard allows a controlled native shell trial");
        int stateReads = 0; bool blocked = false;
        try
        {
            NativeClientLogin.OpenChecked(() => 1, () => @"C:\Synthetic\RobloxPlayerBeta.exe", _ => { called++; return 1; },
                () => ++stateReads <= 2 ? RunState.Holding : RunState.Off);
        }
        catch (AccountException ex) { blocked = ex.Code == "NATIVE_LOGIN_GUARD_CHANGED"; }
        Check(blocked && called == 1, "guard loss must stop actual startup");
    }
    static void Preparation()
    {
        int prepared = 0, started = 0;
        try { NativeClientLogin.OpenChecked(() => 1, () => "unused", _ => ++started, () => RunState.Off, () => prepared++); }
        catch (AccountException) { }
        Check(prepared == 0 && started == 0, "refused launch edited settings");
        RunState state = RunState.Holding;
        try { NativeClientLogin.OpenChecked(() => 1, () => @"C:\Synthetic\RobloxPlayerBeta.exe", _ => ++started, () => state, () => { prepared++; state = RunState.Off; }); }
        catch (AccountException) { }
        Check(prepared == 1 && started == 0, "preparation bypassed a lost guard");
    }
    static void PlayerSignature()
    {
        string path = Path.Combine(Path.GetTempPath(), "MultiLab-Unsigned-" + Guid.NewGuid().ToString("N") + ".exe");
        File.WriteAllBytes(path, [0x4d, 0x5a, 0, 0]);
        try
        {
            foreach (string candidate in new[] { path, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe") })
            {
                bool refused = false;
                try { using var lease = PlayerTrust.RequireRoblox(candidate); }
                catch (AccountException ex) { refused = ex.Code == "NATIVE_LOGIN_UNTRUSTED_PLAYER"; }
                Check(refused, "wrong publisher or unsigned file passed the Roblox gate");
            }
        }
        finally { File.Delete(path); }
    }
}
