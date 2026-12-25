# 规模基准（docs/requirements-breakdown.md 差距表 #2）：
# 跑 examples/scale-stress 的题组并汇总测量值。输出即
# examples/scale-stress/README.md 基准快照的出处。只读，不改任何文件。
#
#   powershell tools\scale-bench.ps1          # 基准表
#   powershell tools\scale-bench.ps1 -Json    # 原始 eval JSON
param(
    [switch]$Json
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'examples\scale-stress\ScaleStress.csproj'
$tasks = Join-Path $root 'examples\scale-stress\tasks'
$exe = Join-Path $root 'examples\scale-stress\bin\Debug\net10.0\ScaleStress.dll'

if (-not (Test-Path $exe)) {
    dotnet build $project -v q --nologo | Out-Null
}

$report = dotnet $exe eval $tasks --json | ConvertFrom-Json
if ($Json) {
    $report | ConvertTo-Json -Depth 14
    exit 0
}

$perf = $report.results | Where-Object { $_.id -eq 'perf-scalestress' }
if (-not $perf) { throw 'perf-scalestress task not found in the eval report' }

$measurements = @{}
foreach ($check in $perf.checks) {
    if ($null -ne $check.measured) {
        $key = if ($check.type -eq 'frame-stats') { "frame-stats.$($check.field)" } else { $check.type }
        $measurements[$key] = [double]$check.measured
    }
}

# frame-budget（M13，design §9-28）就是合同线口径：measured = 合计/帧
# （均 tick + 帧提交），同一 check 条目带 tickMs / submitMs 分项。
$budget = $perf.checks | Where-Object { $_.type -eq 'frame-budget' }
if (-not $budget) { throw 'frame-budget check not found in the perf task' }
$tickMs = [double]$budget.tickMs
$submitMs = [double]$budget.submitMs
$combined = [double]$budget.measured
$fixture = Get-Item (Join-Path $tasks 'fixtures\scalestress.replay.json')

"Niantu 规模基准（差距表 #2；负载 = 80 怪 + 200 掉落 + 128×128 双层地牢，tick 1200）"
"  均 tick       {0,10:N3} ms（换算吞吐 {1:N0} tick/s）" -f $tickMs, (1000.0 / $tickMs)
"  draw calls   {0,10:N0}" -f $measurements['frame-stats.drawCalls']
"  渲染提交     {0,10:N3} ms" -f $submitMs
"  事件总量     {0,10:N0}" -f $measurements['event-budget']
"  合计/帧      {0,10:N3} ms（合同线 16.6 ms，余量 {1:N1}×）" -f $combined, (16.6 / $combined)
"  快照+回放    {0,10:N0} bytes（fixtures/scalestress.replay.json）" -f $fixture.Length
"  题组状态     {0} 通过 / {1} 失败" -f $report.passed, $report.failed
