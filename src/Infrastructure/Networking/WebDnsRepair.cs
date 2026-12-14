using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace RobloxMultiLab;

internal sealed record DnsRepairResult(string Request, bool Success, bool Changed, bool Owned, string Message, bool NeedsChange = false);
internal static class WebDnsRepair
{
    internal static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobloxMultiLabCSharp", "WebDns");
    internal static string ResultPath(string request)
    {
        if (!Guid.TryParseExact(request, "N", out _)) throw new ArgumentException("Invalid DNS request identity.");
        return Path.Combine(Folder, request + ".json");
    }
    internal static bool ValidAction(string action) => action is "apply" or "restore" or "inspect";
    internal static async Task<DnsRepairResult> RunAsync(string action)
    {
        if (action is not ("apply" or "restore")) throw new ArgumentException("Invalid DNS action.");
        var plan = await RunProcessAsync("inspect", false);
        if (!plan.Success) return plan;
        if (action == "apply" && !plan.NeedsChange) return plan;
        if (action == "restore" && !plan.Owned) return plan with { Message = "Bản này chưa tạo quy tắc cần hoàn tác. Cấu hình DNS có sẵn được giữ nguyên." };
        return await RunProcessAsync(action, true);
    }
    static async Task<DnsRepairResult> RunProcessAsync(string action, bool elevated)
    {
        string request = Guid.NewGuid().ToString("N");
        var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = elevated, WindowStyle = ProcessWindowStyle.Hidden, CreateNoWindow = !elevated };
        if (elevated) info.Verb = "runas";
        info.ArgumentList.Add("--web-dns-repair"); info.ArgumentList.Add(action); info.ArgumentList.Add(request);
        try
        {
            using var helper = Process.Start(info) ?? throw new InvalidOperationException("Chưa mở được trình hỗ trợ DNS.");
            await helper.WaitForExitAsync();
            string path = ResultPath(request);
            if (!File.Exists(path) || new FileInfo(path).Length > 16384) throw new IOException("Chưa nhận được kết quả sửa DNS. Không tự thử lại.");
            var result = JsonSerializer.Deserialize<DnsRepairResult>(await File.ReadAllTextAsync(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (result == null || result.Request != request) throw new IOException("Kết quả DNS không khớp lượt yêu cầu.");
            File.Delete(path); return result;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        { return new(request, false, false, false, "Bạn đã hủy yêu cầu quyền quản trị. Chưa thực hiện sửa DNS."); }
    }
    internal static int RunHelper(string action, string request)
    {
        if (!ValidAction(action) || !Guid.TryParseExact(request, "N", out _)) return 2;
        Directory.CreateDirectory(Folder);
        using var gate = new Mutex(false, "Local\\MultiLabWebDns-" + Process.GetCurrentProcess().SessionId);
        bool held = false;
        try
        {
            try { held = gate.WaitOne(0); } catch (AbandonedMutexException) { held = true; }
            if (!held) throw new InvalidOperationException("Một lượt sửa DNS khác đang chạy. Đợi xong rồi kiểm tra lại.");
            using var identity = WindowsIdentity.GetCurrent();
            if (action != "inspect" && !new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) throw new UnauthorizedAccessException("Windows cần quyền quản trị để sửa quy tắc DNS.");
            using var stream = typeof(WebDnsRepair).Assembly.GetManifestResourceStream("RobloxMultiLab.WebDnsRepair.ps1") ?? throw new IOException("Thiếu thành phần sửa DNS.");
            using var reader = new StreamReader(stream); string script = reader.ReadToEnd();
            var info = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"))
            { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string argument in new[] { "-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) }) info.ArgumentList.Add(argument);
            info.Environment["MULTILAB_DNS_ACTION"] = action; info.Environment["MULTILAB_DNS_REQUEST"] = request;
            using var child = Process.Start(info) ?? throw new IOException("Chưa chạy được thành phần DNS của Windows.");
            var stdout = child.StandardOutput.ReadToEndAsync(); var stderr = child.StandardError.ReadToEndAsync();
            child.WaitForExit(); Task.WhenAll(stdout, stderr).GetAwaiter().GetResult();
            if (!File.Exists(ResultPath(request))) throw new IOException("Windows chưa trả kết quả thao tác DNS.");
            return child.ExitCode;
        }
        catch (Exception ex)
        {
            File.WriteAllText(ResultPath(request), JsonSerializer.Serialize(new DnsRepairResult(request, false, false, false, ex.Message)));
            return 1;
        }
        finally { if (held) gate.ReleaseMutex(); }
    }
}
