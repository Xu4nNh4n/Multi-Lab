$ErrorActionPreference = 'Stop'
$action = $env:MULTILAB_DNS_ACTION
$request = $env:MULTILAB_DNS_REQUEST
if ($action -notin @('apply','restore','inspect') -or $request -notmatch '^[a-f0-9]{32}$') { exit 2 }
$folder = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'RobloxMultiLabCSharp\WebDns'
[IO.Directory]::CreateDirectory($folder) | Out-Null
$journal = Join-Path $folder 'owned-rule.json'
$resultPath = Join-Path $folder ($request + '.json')
$names = @('www.roblox.com','css.rbxcdn.com')
$servers = @('8.8.8.8','8.8.4.4')
$label = 'RobloxMultiLab-WebDns-v1'
$result = [ordered]@{ Request=$request; Success=$false; Changed=$false; Owned=$false; Message=''; NeedsChange=$false }
function Same-Set($a,$b) { return ((@($a | ForEach-Object { $_.ToString().ToLowerInvariant() } | Sort-Object) -join '|') -eq (@($b | Sort-Object) -join '|')) }
function Rule-Servers($rule) { return @($rule.NameServers | ForEach-Object { $_.ToString().Split([char[]]';, ',[StringSplitOptions]::RemoveEmptyEntries) }) }
function Save-Journal($state) {
    $temporary = $journal + '.tmp'
    [IO.File]::WriteAllText($temporary, ($state | ConvertTo-Json -Compress))
    Move-Item -LiteralPath $temporary -Destination $journal -Force
}
function Overlaps($rule) {
    foreach ($ns in @($rule.Namespace)) {
        $domain = $ns.ToString().ToLowerInvariant().TrimStart('.')
        if ($domain -eq '') { return $true }
        foreach ($name in $names) { if ($name -eq $domain -or $name.EndsWith('.' + $domain) -or $domain.EndsWith('.' + $name)) { return $true } }
    }
    return $false
}
try {
    $principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if ($action -ne 'inspect' -and -not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Windows requires administrator approval to change this DNS policy.' }
    $rules = @(Get-DnsClientNrptRule)
    $state = $null; $owned = @()
    if (Test-Path -LiteralPath $journal) {
        if ((Get-Item -LiteralPath $journal).Length -gt 4096) { throw 'The saved DNS journal is invalid; no policy was changed.' }
        $state = Get-Content -LiteralPath $journal -Raw | ConvertFrom-Json
        if ($state.Version -ne 1 -or $state.Token -notmatch '^[a-f0-9]{32}$') { throw 'The saved DNS identity is invalid; no policy was changed.' }
        $owned = @($rules | Where-Object { $_.DisplayName -eq $label -and $_.Comment -eq ('MultiLab owned DNS ' + $state.Token) })
        if ($owned.Count -gt 1) { throw 'Multiple matching DNS policies were found; no policy was changed.' }
        if ($owned.Count -eq 1 -and (-not (Same-Set $owned[0].Namespace $names) -or -not (Same-Set (Rule-Servers $owned[0]) $servers))) {
            throw 'The saved DNS policy was edited outside the tool; no policy was changed or removed.'
        }
    }
    $conflicts = @($rules | Where-Object { Overlaps $_ })
    $legacy = @($conflicts | Where-Object { $_.DisplayName -eq 'RobloxMultiLab-www-DNS-repair' -and (Same-Set $_.Namespace $names) -and (Same-Set (Rule-Servers $_) $servers) })
    if ($action -eq 'inspect') {
        if ($owned.Count -eq 1) { $result.Owned = $true; $result.Message = 'Quy tắc DNS của tool đã bật. Không cần áp dụng lại.' }
        elseif ($conflicts.Count -eq 1 -and $legacy.Count -eq 1) { $result.Message = 'Máy đã có đúng cấu hình DNS từ lần sửa trước. Giữ nguyên, không cần thiết lập lại.' }
        elseif ($conflicts.Count -gt 0) { throw 'Existing DNS policy overlaps Roblox. The tool will not replace another policy.' }
        else { $result.NeedsChange = $true; $result.Message = 'Chưa có quy tắc DNS Roblox; Windows sẽ hỏi quyền quản trị để thêm.' }
    } elseif ($action -eq 'restore') {
        if ($owned.Count -eq 1) {
            Remove-DnsClientNrptRule -Name $owned[0].Name -Force
            $result.Changed = $true
            $result.Message = 'Đã gỡ quy tắc DNS do bản này tạo. DNS mạng và các quy tắc khác được giữ nguyên.'
            Clear-DnsClientCache
        } else { $result.Message = 'Không có quy tắc DNS của bản này cần hoàn tác. Thiết lập có sẵn được giữ nguyên.' }
        if ($state) { Remove-Item -LiteralPath $journal -Force }
    } elseif ($owned.Count -eq 1) {
        $result.Owned = $true
        $result.Message = 'Quy tắc DNS của tool đã bật. Bấm Kiểm tra kết nối để xem kết quả; chưa xác nhận CAPTCHA.'
    } else {
        if ($conflicts.Count -eq 1 -and $legacy.Count -eq 1) {
            $result.Message = 'Máy đã có đúng cách sửa DNS từ lần trước. Không tạo thêm hoặc thay đổi quy tắc. Bấm Kiểm tra kết nối để kiểm chứng.'
        } else {
            if ($conflicts.Count -gt 0) { throw 'Existing DNS policy overlaps Roblox. The tool will not replace another policy.' }
            foreach ($name in $names) {
                $answers = @(Resolve-DnsName -Name $name -Type A -Server '8.8.8.8' -DnsOnly -ErrorAction Stop | Where-Object { $_.Type -eq 'A' })
                if ($answers.Count -eq 0) { throw 'Google DNS did not return a usable answer; no policy was added.' }
                foreach ($answer in $answers) {
                    $bytes = ([Net.IPAddress]::Parse($answer.IPAddress)).GetAddressBytes()
                    if ($bytes[0] -eq 0 -or $bytes[0] -eq 10 -or $bytes[0] -eq 127 -or $bytes[0] -ge 224 -or ($bytes[0] -eq 169 -and $bytes[1] -eq 254) -or ($bytes[0] -eq 172 -and $bytes[1] -ge 16 -and $bytes[1] -le 31) -or ($bytes[0] -eq 192 -and $bytes[1] -eq 168) -or ($bytes[0] -eq 100 -and $bytes[1] -ge 64 -and $bytes[1] -le 127)) { throw 'Public DNS validation failed; no policy was added.' }
                }
            }
            if (-not $state) { $state = [pscustomobject]@{ Version=1; Token=[Guid]::NewGuid().ToString('N'); RuleName=$null } }
            # Save the ownership token first so a crash after Add is recoverable.
            Save-Journal $state
            $rule = Add-DnsClientNrptRule -Namespace $names -NameServers $servers -DisplayName $label -Comment ('MultiLab owned DNS ' + $state.Token) -PassThru
            $state.RuleName = $rule.Name; Save-Journal $state
            $result.Changed = $true; $result.Owned = $true
            $result.Message = 'Đã bật Google DNS riêng cho www.roblox.com và css.rbxcdn.com, giữ IP hiện tại. Hãy tải lại trang và tự kiểm tra CAPTCHA.'
            Clear-DnsClientCache
        }
    }
    $result.Success = $true
} catch { $result.Message = $_.Exception.Message }
finally { [IO.File]::WriteAllText($resultPath, ($result | ConvertTo-Json -Compress)) }
if (-not $result.Success) { exit 1 }
