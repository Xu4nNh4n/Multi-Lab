using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace RobloxMultiLab;

internal static class NetworkTests
{
    internal static readonly (string Name, Action Run)[] All =
    [
        ("Connectivity response is not treated as completed CAPTCHA verification", Reachable),
        ("Internal or loopback DNS answers do not receive HTTPS probes", InternalDns),
        ("Network diagnostics distinguish DNS failure, timeout and caller cancellation", Errors),
        ("DNS helper rejects arbitrary actions and result paths", HelperInputs),
        ("Actual embedded DNS policy script is idempotent, respects foreign edits and restores only its rule", PolicyScript)
    ];
    static void Check(bool ok, string reason) { if (!ok) throw new InvalidOperationException(reason); }
    static NetworkCheck Probe(Func<string, CancellationToken, Task<IPAddress[]>> resolve, Func<Uri, CancellationToken, Task<int>> send, CancellationToken cancellation = default)
        => NetworkProbe.CheckAsync(NetworkProbe.Targets[0], resolve, send, cancellation).GetAwaiter().GetResult();
    static void Reachable()
    {
        var result = Probe((_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") }), (_, _) => Task.FromResult(404));
        Check(result.Responded && result.Https == "HTTP 404" && result.Detail.Contains("Chưa xác nhận CAPTCHA"), "root response incorrectly claimed CAPTCHA success");
    }
    static void InternalDns()
    {
        int sends = 0;
        foreach (string address in new[] { "127.0.0.1", "0.0.0.0", "10.1.2.3", "169.254.1.1", "172.16.1.1", "192.168.1.1", "100.64.0.1", "::1", "::ffff:127.0.0.1", "fc00::1", "fe80::1" })
        {
            var result = Probe((_, _) => Task.FromResult(new[] { IPAddress.Parse(address) }), (_, _) => { sends++; return Task.FromResult(200); });
            Check(!result.Responded && result.Dns == "Có địa chỉ nội bộ", "internal DNS was accepted: " + address);
        }
        Check(sends == 0 && NetworkProbe.PublicAddress(IPAddress.Parse("2606:4700:4700::1111")), "probe target classification failed");
    }
    static void Errors()
    {
        var failed = Probe((_, _) => Task.FromException<IPAddress[]>(new SocketException((int)SocketError.HostNotFound)), (_, _) => Task.FromResult(200));
        Check(failed.Dns == "Lỗi phân giải" && !failed.Responded, "DNS failure hidden");
        var timed = Probe((_, _) => Task.FromException<IPAddress[]>(new OperationCanceledException()), (_, _) => Task.FromResult(200));
        Check(timed.Https == "Hết thời gian", "timeout was not classified");
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel(); bool cancelled = false;
        try { Probe((_, token) => Task.FromCanceled<IPAddress[]>(token), (_, _) => Task.FromResult(200), cancellation.Token); }
        catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled, "caller cancellation became a misleading connectivity failure");
    }
    static void HelperInputs()
    {
        Check(WebDnsRepair.RunHelper("anything", Guid.NewGuid().ToString("N")) == 2, "helper accepted arbitrary action");
        Check(WebDnsRepair.RunHelper("apply", "../../other") == 2, "helper accepted invalid identity");
        bool refused = false; try { WebDnsRepair.ResultPath("../test"); } catch (ArgumentException) { refused = true; }
        Check(refused, "arbitrary result file path accepted");
    }
    static void PolicyScript()
    {
        using var stream = typeof(WebDnsRepair).Assembly.GetManifestResourceStream("RobloxMultiLab.WebDnsRepair.ps1")!;
        using var reader = new StreamReader(stream); string script = reader.ReadToEnd();
        // Only the harness changes the storage directory and removes elevation.
        // Every DNS cmdlet below is mocked: no real Windows policy is touched.
        script = script.Replace("$folder = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'RobloxMultiLabCSharp\\WebDns'", "$folder = $env:MULTILAB_DNS_TEST_DIR")
            .Replace("if ($action -ne 'inspect' -and -not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Windows requires administrator approval to change this DNS policy.' }", "# test process uses mocked DNS commands")
            .Replace("if (-not $result.Success) { exit 1 }", "# assertions inspect the result");
        string payload = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        string harness = " $global:payload = [Text.Encoding]::Unicode.GetString([Convert]::FromBase64String('" + payload + "'))\n" + """
            $ErrorActionPreference = 'Stop'
            $global:fakeRules = @(); $global:adds=0; $global:removes=0; $global:badDns=$false; $global:failAdd=$false
            function Get-DnsClientNrptRule { [CmdletBinding()]param(); return $global:fakeRules }
            function Resolve-DnsName { [CmdletBinding()]param($Name,$Type,$Server,[switch]$DnsOnly); [pscustomobject]@{Type='A';IPAddress=$(if($global:badDns){'127.0.0.1'}else{'203.0.113.7'})} }
            function Add-DnsClientNrptRule {
                [CmdletBinding()]param($Namespace,$NameServers,$DisplayName,$Comment,[switch]$PassThru)
                if($global:failAdd){throw 'fixture add failure'}
                $global:adds++; $rule=[pscustomobject]@{Name=[Guid]::NewGuid().ToString('B');Namespace=$Namespace;NameServers=$NameServers;DisplayName=$DisplayName;Comment=$Comment}
                $global:fakeRules+= $rule; return $rule
            }
            function Remove-DnsClientNrptRule { [CmdletBinding()]param($Name,[switch]$Force); $global:removes++; $global:fakeRules=@($global:fakeRules | Where-Object {$_.Name -ne $Name}) }
            function Clear-DnsClientCache { }
            function Assert($ok,$text){if(-not $ok){throw $text}}
            function Run-Case($mode) {
                $env:MULTILAB_DNS_ACTION=$mode; $env:MULTILAB_DNS_REQUEST=[Guid]::NewGuid().ToString('N')
                & ([scriptblock]::Create($global:payload))
                return (Get-Content -LiteralPath (Join-Path $env:MULTILAB_DNS_TEST_DIR ($env:MULTILAB_DNS_REQUEST+'.json')) -Raw | ConvertFrom-Json)
            }
            $a=Run-Case 'inspect'; Assert ($a.Success -and $a.NeedsChange -and $global:adds -eq 0) 'inspect mutated policy'
            $a=Run-Case 'apply'; Assert ($a.Success -and $a.Changed -and $a.Owned -and $global:fakeRules.Count -eq 1) 'apply failed'
            $a=Run-Case 'apply'; Assert ($a.Success -and -not $a.Changed -and $global:adds -eq 1) 'apply duplicated rule'
            $a=Run-Case 'restore'; Assert ($a.Success -and $a.Changed -and $global:fakeRules.Count -eq 0) 'restore failed'
            $global:fakeRules=@([pscustomobject]@{Name='legacy';DisplayName='RobloxMultiLab-www-DNS-repair';Namespace=@('www.roblox.com','css.rbxcdn.com');NameServers='8.8.8.8;8.8.4.4';Comment='old'})
            $before=$global:adds; $a=Run-Case 'inspect'; Assert ($a.Success -and -not $a.NeedsChange -and -not $a.Owned) 'legacy not recognized'
            $a=Run-Case 'apply'; Assert ($a.Success -and -not $a.Changed -and $global:adds -eq $before) 'legacy rule was modified'
            $a=Run-Case 'restore'; Assert ($a.Success -and -not $a.Changed -and $global:fakeRules.Count -eq 1) 'legacy rule was removed'
            $global:fakeRules=@([pscustomobject]@{Name='foreign';DisplayName='organisation';Namespace=@('.roblox.com');NameServers=@('9.9.9.9');Comment='foreign'})
            $a=Run-Case 'apply'; Assert (-not $a.Success -and $global:fakeRules[0].Name -eq 'foreign') 'foreign policy replaced'
            $global:fakeRules=@(); $a=Run-Case 'apply'; Assert $a.Success 'setup failed'
            $global:fakeRules[0].Namespace=@('edited.example'); $before=$global:removes
            $a=Run-Case 'restore'; Assert (-not $a.Success -and $global:removes -eq $before) 'externally edited rule removed'
            Remove-Item -LiteralPath (Join-Path $env:MULTILAB_DNS_TEST_DIR 'owned-rule.json') -Force
            $global:fakeRules=@(); $global:badDns=$true; $before=$global:adds
            $a=Run-Case 'apply'; Assert (-not $a.Success -and $global:adds -eq $before) 'invalid public DNS accepted'
            $global:badDns=$false; $global:failAdd=$true
            $a=Run-Case 'apply'; Assert (-not $a.Success -and $global:fakeRules.Count -eq 0) 'failed Add unexpectedly succeeded'
            $global:failAdd=$false; $a=Run-Case 'apply'; Assert ($a.Success -and $a.Owned -and $global:fakeRules.Count -eq 1) 'pending journal recovery failed'
            $a=Run-Case 'restore'; Assert ($a.Success -and $global:fakeRules.Count -eq 0) 'recovered rule not restored'
            'PASS DNS script scenarios'
            """;
        string folder = Path.Combine(Path.GetTempPath(), "MultiLabDnsTest-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        try
        {
            string harnessPath = Path.Combine(folder, "harness.ps1"); File.WriteAllText(harnessPath, harness);
            var info = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"))
            { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardOutput = true, RedirectStandardError = true };
            info.Environment["MULTILAB_DNS_TEST_DIR"] = folder;
            info.Environment["MULTILAB_DNS_TEST_SCRIPT"] = harnessPath;
            foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-Command", "& ([scriptblock]::Create([IO.File]::ReadAllText($env:MULTILAB_DNS_TEST_SCRIPT)))" }) info.ArgumentList.Add(arg);
            using var process = Process.Start(info)!; var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync();
            Check(process.WaitForExit(20000), "DNS script harness timed out");
            Task.WhenAll(output, error).GetAwaiter().GetResult();
            Check(process.ExitCode == 0 && output.Result.Contains("PASS DNS script scenarios"), "DNS script harness failed: " + error.Result + output.Result);
        }
        finally { foreach (string file in Directory.GetFiles(folder)) File.Delete(file); Directory.Delete(folder); }
    }
}
