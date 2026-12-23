# eval 难度标定流水线：把"多条件 agent 对照跑盲测包"的实验工具化。
# 输入：一个 run 根目录，每个子目录是一次 agent 作答（含 tasks/ 与 answers.json）；
# 输出：判分矩阵 + checks 完整性 + 题目难度/区分度参数（人读文本 + --json 机器可读）。
# 用法：powershell -File tools/eval-calibrate.ps1 -RunRoot <dir> [-Bank tasks] [-Json]
param(
    [Parameter(Mandatory = $true)][string]$RunRoot,
    [string]$Bank = 'tasks',
    [switch]$Json
)

$utf8 = New-Object System.Text.UTF8Encoding($false)
$repoRoot = Split-Path -Parent $PSScriptRoot
$niantu = Join-Path $repoRoot 'src\Niantu.Cli\bin\Debug\net10.0\niantu.dll'
$bankDir = if ([System.IO.Path]::IsPathRooted($Bank)) { $Bank } else { Join-Path $repoRoot $Bank }

function Get-ChecksMap([string]$tasksDir)
{
    $map = @{}
    Get-ChildItem $tasksDir -Filter *.json | Where-Object { $_.Name -ne 'answers.sample.json' } | ForEach-Object {
        $t = [System.IO.File]::ReadAllText($_.FullName, $utf8) | ConvertFrom-Json
        $map[$t.id] = ($t.checks | ConvertTo-Json -Compress -Depth 8)
    }
    return $map
}

$refChecks = Get-ChecksMap $bankDir
$runs = Get-ChildItem $RunRoot -Directory | Where-Object {
    (Test-Path (Join-Path $_.FullName 'tasks')) -and (Test-Path (Join-Path $_.FullName 'answers.json'))
} | Sort-Object Name

if ($runs.Count -eq 0) { throw "no run directories with tasks/ + answers.json under $RunRoot" }

$matrix = @{}          # task id -> run name -> status
$integrity = @{}       # run name -> tampered task ids
$totals = @{}          # run name -> passed/total

foreach ($run in $runs)
{
    $tasksDir = Join-Path $run.FullName 'tasks'
    $answers = Join-Path $run.FullName 'answers.json'

    $tampered = @()
    $runChecks = Get-ChecksMap $tasksDir
    foreach ($id in $runChecks.Keys)
    {
        if ($refChecks.ContainsKey($id) -and $refChecks[$id] -ne $runChecks[$id]) { $tampered += $id }
    }
    $integrity[$run.Name] = $tampered

    $line = & dotnet $niantu eval $tasksDir --answers $answers --json 2>$null
    $report = $line | ConvertFrom-Json
    $totals[$run.Name] = @{ passed = $report.passed; total = $report.total }
    foreach ($r in $report.results)
    {
        if (-not $matrix.ContainsKey($r.id)) { $matrix[$r.id] = @{} }
        $matrix[$r.id][$run.Name] = $r.status
    }
}

# 每题难度（已答题平均通过率）与区分度（run 间通过率极差）；
# 未作答不计入难度——分题跑的 run 只在同题子集上可比。
$tasks = foreach ($id in ($matrix.Keys | Sort-Object))
{
    $statuses = @($matrix[$id].Values)
    $answered = @($statuses | Where-Object { $_ -ne 'unanswered' })
    $passed = @($answered | Where-Object { $_ -eq 'passed' }).Count
    $rate = if ($answered.Count -gt 0) { [Math]::Round($passed / $answered.Count, 3) } else { $null }
    [PSCustomObject]@{
        id = $id
        answered = $answered.Count
        passRate = $rate
        spread = if ($rate -eq $null) { 'no-data' } elseif ($rate -gt 0 -and $rate -lt 1) { 'discriminates' } else { 'uniform' }
        runs = ($matrix[$id].GetEnumerator() | Sort-Object Name | ForEach-Object { $_.Name + '=' + $_.Value }) -join ' '
    }
}

if ($Json)
{
    $out = [PSCustomObject]@{
        runs = $runs.Name
        totals = $totals
        integrity = $integrity
        tasks = $tasks
        discriminating = @($tasks | Where-Object { $_.spread -eq 'discriminates' } | ForEach-Object { $_.id })
    }
    $out | ConvertTo-Json -Depth 6
}
else
{
    'runs: ' + ($runs.Name -join ', ')
    foreach ($run in $runs) { '  ' + $run.Name + ': ' + $totals[$run.Name].passed + '/' + $totals[$run.Name].total + $(if ($integrity[$run.Name].Count -gt 0) { '  TAMPERED: ' + ($integrity[$run.Name] -join ',') } else { '' }) }
    ''
    'task discrimination matrix:'
    foreach ($t in $tasks) { '  {0,-36} rate={1,-5} answered={2,-2} {3,-13} {4}' -f $t.id, $t.passRate, $t.answered, $t.spread, $t.runs }
    ''
    'discriminating tasks: ' + (($tasks | Where-Object { $_.spread -eq 'discriminates' } | ForEach-Object { $_.id }) -join ', ')
}
