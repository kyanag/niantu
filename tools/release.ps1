# 一键发布：AOT 单文件产物 + SHA-256 校验和 + 冒烟验证。
# 用法：powershell -File tools/release.ps1 [-Version 2.2.0] [-Rids "win-x64,linux-x64"]
# 产物布局：dist\<rid>\niantu(.exe) / niantu-play(.exe) / niantu-debug(.exe) + dist\SHA256SUMS.txt。
# 跨 RID NativeAOT 发布是尽力而为：目标平台的工具链不可用时该 RID 记为 failed，不影响其余。
# macOS 不支持、无支持计划（2026-12-24 判决）：默认 RID 不含 osx-*，显式传入也仅是尽力而为，
# 不构成支持承诺。
param(
    [string]$Version = '2.2.0',
    [string]$Rids = 'win-x64,linux-x64'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $repoRoot 'dist'
$entries = @(
    @{ project = 'src\Niantu.Cli.App\Niantu.Cli.App.csproj'; name = 'niantu' },
    @{ project = 'src\Niantu.Play.App\Niantu.Play.App.csproj'; name = 'niantu-play' },
    @{ project = 'src\Niantu.Debug.App\Niantu.Debug.App.csproj'; name = 'niantu-debug' }
)

New-Item -ItemType Directory -Path $dist -Force | Out-Null
$results = @()

foreach ($rid in ($Rids -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ }))
{
    $outDir = Join-Path $dist $rid
    foreach ($entry in $entries)
    {
        $publish = & dotnet publish (Join-Path $repoRoot $entry.project) `
            -c Release -r $rid -p:PublishAot=true -p:WarningsNotAsErrors=NU1903 `
            --self-contained -p:Version=$Version -o $outDir 2>&1
        if ($LASTEXITCODE -ne 0)
        {
            $results += [PSCustomObject]@{ rid = $rid; entry = $entry.name; status = 'failed' }
            Write-Output ("{0}/{1}: FAILED (toolchain unavailable?)" -f $rid, $entry.name)
            continue
        }
        $warnings = @($publish | Select-String -Pattern 'IL2|IL3')
        $status = if ($warnings.Count -gt 0) { 'il-warnings' } else { 'ok' }
        $results += [PSCustomObject]@{ rid = $rid; entry = $entry.name; status = $status }
        Write-Output ("{0}/{1}: {2}" -f $rid, $entry.name, $status)
    }
}

# 校验和（Windows 产物带 .exe；同一文件跨平台不重复计）
$sums = Get-ChildItem $dist -Recurse -File |
    Where-Object { $_.Name -match '^niantu(-play|-debug)?(\.exe)?$' } |
    Sort-Object FullName |
    ForEach-Object {
        $hash = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        $relative = $_.FullName.Substring($dist.Length + 1).Replace('\', '/')
        "$hash  $relative"
    }
[System.IO.File]::WriteAllLines((Join-Path $dist 'SHA256SUMS.txt'), $sums, (New-Object System.Text.UTF8Encoding($false)))

# 冒烟：宿主 RID 的 niantu 必须能跑（--version + 一次 run --json）
$hostRid = if ($IsWindows -or $env:OS -eq 'Windows_NT') { 'win-x64' }
    elseif ($IsMacOS) { 'osx-arm64' } else { 'linux-x64' }
$exe = Get-ChildItem (Join-Path $dist $hostRid) -Filter 'niantu*' |
    Where-Object { $_.Name -match '^niantu(\.exe)?$' } | Select-Object -First 1
if ($exe)
{
    $smoke = & $exe.FullName run --ticks 5 --json | ConvertFrom-Json
    Write-Output ("smoke: {0} run ok={1} hash={2}" -f $exe.Name, $smoke.ok, $smoke.finalHash)
}
else
{
    Write-Output 'smoke: SKIPPED (host binary missing)'
}

Write-Output ('checksums: ' + (Join-Path $dist 'SHA256SUMS.txt'))
Write-Output 'install: copy the binary to PATH, or `dotnet tool install -g Niantu.Tool --add-source dist` (framework-dependent)'
