# Six sample-game verification (Niantu docs/v3-plan.md M14-M17):
# these layer-3 games live under examples/games/ OUTSIDE Niantu.slnx, keep
# their explicit registration + engine-external project shape, and own the
# behavioral regression line (the engine CI runs this script on both OSes).
# Originally verified out-of-repo (F:\projects\niantu-games) from 2026-12-24,
# migrated back into examples/games/ on 2026-12-26 with zero hash drift.
#
# Usage: powershell -File verify.ps1 (or pwsh on Linux)
# Exit code 0 = every check passed. Prerequisites: all six game projects
# built (dotnet build Platformer/Platformer.csproj, Vn/Vn.csproj,
# Arpg/Arpg.csproj, Party/Party.csproj, LifeSim/LifeSim.csproj,
# Brawler/Brawler.csproj).
#
# Checks per game:
#   1) selftest       -- game-owned guards (`<game>.exe selftest`): the
#                        default action map covers every declared action;
#                        the VN atlas covers every string the script shows
#   2) frozen hashes  -- every determinism case must reproduce its frozen
#                        finalHash byte for byte. Four baseline values moved
#                        over verbatim from the engine-side C# tests that ran
#                        against the built-in twins (platformer idle
#                        600/seed0 + solve 500/seed0; vn idle 300/seed0 +
#                        solve 500/seed0) -- byte-identical values prove the
#                        migration moved the games without drift.
#   3) eval subset    -- the game's own task bank must pass
#   4) replay         -- record + replay must verify
#   5) debug mainline -- debug continue hash must equal the plain run hash
#   6) play smoke      -- the window host bound to this game must reproduce
#                        the frozen hash window-free (play --headless)
#
# Task-input cases are discovered from the game's tasks/ folder; each one
# needs a frozen hash entry here. Missing entries fail the case; entries no
# longer backed by a case fail as stale.
#
# ASCII-only file on purpose: Windows PowerShell 5.1 reads BOM-less UTF-8
# scripts as the ANSI codepage and mangles non-ASCII comments.

param()

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$utf8 = New-Object System.Text.UTF8Encoding($false)
$tmp = Join-Path ([System.IO.Path]::GetTempPath()) 'niantu-verify'
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
# The `play --headless` smoke uses SDL3's dummy video driver. Fix the process
# environment BEFORE spawning any child: some CI runners pre-set SDL_VIDEODRIVER
# to an empty string, which SDL3 reads at native startup and rejects.
if (-not $env:SDL_VIDEODRIVER) { $env:SDL_VIDEODRIVER = 'dummy' }

$games = @(
    @{ Name = 'platformer'; Id = 'niantu.games.platformer'; Dir = (Join-Path $here 'Platformer');
       Exe = 'Platformer.exe'; QueryPath = 'player.Position.Y';
       Explicit = @(
           @{ Label = 'idle-600-s0'; Seed = 0; Ticks = 600; Input = $null },
           @{ Label = 'solve-500-s0'; Seed = 0; Ticks = 500; Input = 'fixtures\creative-script-platformer.inputs.json' },
           @{ Label = 'idle-200-s42'; Seed = 42; Ticks = 200; Input = $null }
       );
       Frozen = @{
           'idle-600-s0' = '49f628000f397cde';
           'solve-500-s0' = '3b68128dd65bc276';
           'idle-200-s42' = '8022fff890632602';
           'answer-platformer-jump-y' = 'b2f6d3e099b9c62f';
           'behavior-platformer-mover-ride' = '67dda78587ea5c0c';
           'behavior-platformer-spike-death' = 'd9988f54e15b0d01';
       } },
    @{ Name = 'vn (starnight)'; Id = 'niantu.games.vn'; Dir = (Join-Path $here 'Vn');
       Exe = 'Vn.exe'; QueryPath = 'state.VnState.Node';
       Explicit = @(
           @{ Label = 'idle-300-s0'; Seed = 0; Ticks = 300; Input = $null },
           @{ Label = 'solve-500-s0'; Seed = 0; Ticks = 500; Input = 'fixtures\creative-script-vn.inputs.json' },
           @{ Label = 'idle-200-s42'; Seed = 42; Ticks = 200; Input = $null }
       );
       Frozen = @{
           'idle-300-s0' = 'd68d2746eacf0c90';
           'solve-500-s0' = 'a35d8d8f94f7bf72';
           'idle-200-s42' = '3357cea8ff522cc5';
           'answer-vn-tap-lines' = '5d341cc5dd4a7c39';
           'behavior-vn-choice-nav' = '49e1a15470b5cb5f';
           'behavior-vn-stargaze-route' = 'd50325c9274666e2';
           'behavior-vn-typewriter' = '5d341cc5dd4a7c39';
       } },
     @{ Name = 'arpg'; Id = 'niantu.games.arpg'; Dir = (Join-Path $here 'Arpg');
        Exe = 'Arpg.exe'; QueryPath = 'player.ArpgHero.Hp';
        Explicit = @(
            @{ Label = 'idle-600-s0'; Seed = 0; Ticks = 600; Input = $null },
            @{ Label = 'solve-200-s0'; Seed = 0; Ticks = 200; Input = 'fixtures\loop.inputs.json' },
            @{ Label = 'idle-200-s42'; Seed = 42; Ticks = 200; Input = $null }
        );
        Frozen = @{
           'idle-600-s0' = '3e5d42efac200e00';
           'solve-200-s0' = '0f9b374a00f44ea0';
           'idle-200-s42' = '59c62c589ff924db';
           'answer-arpg-loop' = '0f9b374a00f44ea0';
           'behavior-arpg-loop' = '0f9b374a00f44ea0';
           'behavior-arpg-mapswitch' = 'a72f048d93b5c342';
           'behavior-arpg-minimap' = '05243f4d0e587aa8';
           'perf-arpg' = 'c72db5904e9af501';
       } },
     @{ Name = 'party'; Id = 'niantu.games.party'; Dir = (Join-Path $here 'Party');
        Exe = 'Party.exe'; QueryPath = 'questStage';
        Explicit = @(
            @{ Label = 'idle-600-s0'; Seed = 0; Ticks = 600; Input = $null },
            @{ Label = 'solve-370-s0'; Seed = 0; Ticks = 370; Input = 'fixtures\loop.inputs.json' },
            @{ Label = 'idle-200-s42'; Seed = 42; Ticks = 200; Input = $null }
        );
        Frozen = @{
           'idle-600-s0' = '3dc6c9ffc74fa4a6';
           'solve-370-s0' = '7fed6183a342774f';
           'idle-200-s42' = '4221107ffe800378';
           'answer-party-quest' = '7fed6183a342774f';
           'behavior-party-loop' = '7fed6183a342774f';
           'behavior-party-backlog' = '1e64e52346fc453b';
           'behavior-party-choice-gate' = 'b7bb7bdd0c011a71';
           'behavior-party-formation' = 'df9699e9212a3454';
       } },
     @{ Name = 'lifesim'; Id = 'niantu.games.lifesim'; Dir = (Join-Path $here 'LifeSim');
        Exe = 'LifeSim.exe'; QueryPath = 'gold';
        Explicit = @(
            @{ Label = 'idle-600-s0'; Seed = 0; Ticks = 600; Input = $null },
            @{ Label = 'solve-545-s0'; Seed = 0; Ticks = 545; Input = 'fixtures\loop.inputs.json' },
            @{ Label = 'idle-200-s42'; Seed = 42; Ticks = 200; Input = $null }
        );
        Frozen = @{
           'idle-600-s0' = '42cb3fd0cf05bf42';
           'solve-545-s0' = 'bab2090a6260e6b9';
           'idle-200-s42' = '9da8cb94b026697c';
           'answer-lifesim-harvest' = 'bab2090a6260e6b9';
           'behavior-lifesim-loop' = 'bab2090a6260e6b9';
           'behavior-lifesim-mapswitch' = 'd11a50109b01adff';
           'behavior-lifesim-crop-stage' = 'bc487dd3988e8afd';
           'behavior-lifesim-day-cycle' = '7120308c273bfecd';
       } },
     @{ Name = 'brawler'; Id = 'niantu.games.brawler'; Dir = (Join-Path $here 'Brawler');
        Exe = 'Brawler.exe'; QueryPath = 'playerHp';
        Explicit = @(
            @{ Label = 'idle-600-s0'; Seed = 0; Ticks = 600; Input = $null },
            @{ Label = 'solve-365-s0'; Seed = 0; Ticks = 365; Input = 'fixtures\loop.inputs.json' },
            @{ Label = 'idle-200-s42'; Seed = 42; Ticks = 200; Input = $null }
        );
        Frozen = @{
           'idle-600-s0' = '584f40e461f8d4ea';
           'solve-365-s0' = '0066ecece97280bb';
           'idle-200-s42' = '92d5463ec2c03637';
           'answer-brawler-score' = '0066ecece97280bb';
           'behavior-brawler-loop' = '0066ecece97280bb';
           'behavior-brawler-combo' = 'b86afbf0c10cdff9';
           'behavior-brawler-lane-front' = 'd658c072798d6b3b';
           'behavior-brawler-lane-back' = 'f36853e222f2c18c';
       } }
)

$failures = 0
function Check([string]$label, [bool]$ok) {
    if ($ok) { Write-Output "PASS  $label" }
    else { Write-Output "FAIL  $label"; $script:failures++ }
}

function Read-Json([string]$path) {
    Get-Content $path -Raw -Encoding UTF8 | ConvertFrom-Json
}

foreach ($g in $games) {
    # Linux apphosts have no .exe suffix; use forward slashes so Join-Path
    # works on Windows PowerShell 5.1 and pwsh on Ubuntu alike.
    $exeName = if ($env:OS -eq 'Windows_NT') { $g.Exe } else { [System.IO.Path]::GetFileNameWithoutExtension($g.Exe) }
    $exe = Join-Path $g.Dir ('bin/Debug/net10.0/' + $exeName)
    $out = Join-Path $g.Dir 'out'
    New-Item -ItemType Directory -Force -Path $out | Out-Null

    # 1) Game-owned self-check (action map coverage, VN charset).
    & $exe selftest
    Check ($g.Name + ' selftest exit=0') ($LASTEXITCODE -eq 0)

    # 2) Frozen determinism: explicit baselines plus every task that carries
    #    an input script (discovered from the game's own task bank).
    $cases = @()
    foreach ($c in $g.Explicit) {
        $inputPath = $null
        if ($null -ne $c.Input) { $inputPath = Join-Path $g.Dir ('tasks/' + ($c.Input -replace '\\', '/')) }
        $cases += @{ Label = $c.Label; Seed = $c.Seed; Ticks = $c.Ticks; InputPath = $inputPath }
    }
    foreach ($taskFile in Get-ChildItem (Join-Path $g.Dir 'tasks') -Filter '*.json') {
        if ($taskFile.Name -eq 'answers.sample.json') { continue }
        $task = Read-Json $taskFile.FullName
        if ($task.inputs) {
            if ($task.inputs -is [string]) {
                # Task references a fixtures/ file relative to the game dir.
                $inputPath = Join-Path $g.Dir ('tasks/' + ($task.inputs -replace '\\', '/'))
            }
            else {
                $inputPath = Join-Path $tmp ($g.Name + '-' + $task.id + '.inputs.json')
                $json = @{ events = $task.inputs } | ConvertTo-Json -Depth 6
                [System.IO.File]::WriteAllText($inputPath, $json, $utf8)
            }
            $cases += @{ Label = $task.id; Seed = [int]$task.seed; Ticks = [int]$task.untilTick; InputPath = $inputPath }
        }
    }

    $seen = @{}
    foreach ($c in $cases) {
        $seen[$c.Label] = $true
        $inputArgs = @()
        if ($null -ne $c.InputPath) { $inputArgs = @('--input', $c.InputPath) }
        $h = ((& $exe run --ticks $c.Ticks --seed $c.Seed --json @inputArgs) | ConvertFrom-Json).finalHash
        $expected = $g.Frozen[$c.Label]
        Check ($g.Name + ' frozen [' + $c.Label + '] ' + $h + ' == ' + $expected) `
            ([bool]$expected -and [bool]$h -and $h -eq $expected)
    }
    foreach ($key in $g.Frozen.Keys) {
        Check ($g.Name + ' frozen entry still has a case [' + $key + ']') ([bool]$seen[$key])
    }

    # 3) Eval subset: every task of this game's own bank must pass.
    $eval = (& $exe eval (Join-Path $g.Dir 'tasks') --answers (Join-Path $g.Dir 'tasks/answers.sample.json') --json | ConvertFrom-Json)
    Check ($g.Name + ' eval subset ' + $eval.passed + '/' + $eval.total + ' failed=' + $eval.failed) `
        ($eval.failed -eq 0 -and $eval.passed -eq $eval.total -and $eval.errors -eq 0 -and $eval.unanswered -eq 0)

    # 4) Replay check: record, replay, the recorded hash must verify.
    $replayFile = Join-Path $out 'parity.replay.json'
    & $exe run --ticks 200 --seed 42 --record $replayFile --json | Out-Null
    $replay = (& $exe replay $replayFile --json | ConvertFrom-Json)
    Check ($g.Name + ' replay hashMatches=' + $replay.hashMatches) ([bool]$replay.hashMatches)

    # 5) Debug mainline (stdio JSON-RPC): start -> continue -> query; the
    #    continue hash must equal a plain run at the same seed and tick (and
    #    the frozen idle-200-s42 baseline). Responses are matched by request
    #    id (robust against blank lines).
    $refHash = ((& $exe run --ticks 200 --seed 42 --json) | ConvertFrom-Json).finalHash
    $reqs = @(
        ('{"jsonrpc":"2.0","id":1,"method":"debug/start","params":{"gameId":"' + $g.Id + '","seed":42}}'),
        ('{"jsonrpc":"2.0","id":2,"method":"debug/continue","params":{"untilTick":200}}'),
        ('{"jsonrpc":"2.0","id":3,"method":"debug/query","params":{"path":"' + $g.QueryPath + '"}}')
    )
    $resp = @($reqs | & $exe debug-server 2>&1) | Where-Object { $_ -and ([string]$_).Trim() }
    $continueLine = $resp | Where-Object { ([string]$_) -match '"id":2' } | Select-Object -First 1
    $queryLine = $resp | Where-Object { ([string]$_) -match '"id":3' } | Select-Object -First 1
    $continueHash = $null
    $queryValue = $null
    if ($continueLine) { $continueHash = ($continueLine | ConvertFrom-Json).result.hash }
    if ($queryLine) { $queryValue = ($queryLine | ConvertFrom-Json).result.value }
    Check ($g.Name + ' debug continue hash ' + $continueHash + ' == run ' + $refHash + ' (responses=' + @($resp).Count + ')') `
        ([bool]$continueHash -and $continueHash -eq $refHash)
    Check ($g.Name + ' debug run hash matches frozen idle-200-s42') ($refHash -eq $g.Frozen['idle-200-s42'])
    Check ($g.Name + ' debug query ' + $g.QueryPath + ' -> ' + $queryValue) ($null -ne $queryValue)

    # 6) Play smoke (window-free): the real-time host bound to this game must
    #    reproduce the frozen hash for the same seed and ticks.
    $playOut = @(& $exe play --headless --ticks 200 --seed 42 --json 2>&1)
    $playCode = $LASTEXITCODE
    $playLine = @($playOut) | Where-Object { ([string]$_) -match '^\s*\{' } | Select-Object -Last 1
    $playHash = if ($playLine) { ($playLine | ConvertFrom-Json).finalHash } else { $null }
    $playOk = [bool]$playHash -and $playHash -eq $g.Frozen['idle-200-s42']
    Check ($g.Name + ' play --headless hash ' + $playHash + ' == frozen idle-200-s42') $playOk
    if (-not $playOk) {
        $playRaw = [string]::Join(' ', @($playOut))
        Write-Output ("  DIAG  exit=" + $playCode + " sdl=[" + $env:SDL_VIDEODRIVER + "] raw=" + $playRaw.Substring(0, [Math]::Min(200, $playRaw.Length)))
    }
}

Write-Output ''
if ($failures -eq 0) {
    Write-Output 'ALL CHECKS PASSED'
    exit 0
}
else {
    Write-Output ("$failures check(s) FAILED")
    exit 1
}
