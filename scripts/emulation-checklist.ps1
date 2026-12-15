<#
.SYNOPSIS
    Reads, validates and updates docs/emulation/machine-capabilities-checklist.json.
.DESCRIPTION
    report    what is not "implemented" per machine, plus platformSpecificTodo (design backlog).
    validate  checks the structure and that machines-roadmap.md mentions every machine. Exit code 1 on errors.
    set       changes one capability status of one machine.
    models    replaces the profile ids of one machine (-Models a,b); they must match AvailableProfileIds.
    new       adds a machine skeleton with every capability "missing".
              -Models takes the module's PROFILE IDs (the session's Profiles, e.g. console1802-1mhz),
              never CPU model names; EmulationChecklistTests compares them 1:1 with the loaded module.
    set/new save the file only when the result passes the structural rules.
.EXAMPLE
    pwsh -File scripts/emulation-checklist.ps1
    pwsh -File scripts/emulation-checklist.ps1 report -Machine kaypro
    pwsh -File scripts/emulation-checklist.ps1 validate
    pwsh -File scripts/emulation-checklist.ps1 set -Machine msx -Key localizationPlAndEn -Status implemented -ClearTodo
    pwsh -File scripts/emulation-checklist.ps1 set -Machine msx -Key saveStatesF5F9 -Status partial -Todo "Brak zapisu stanu FDC."
    pwsh -File scripts/emulation-checklist.ps1 new -Machine vic20 -Name "Commodore VIC-20" -Module WpfApp4.Modules.Vic20 -Cpu "MOS 6502" -Models vic20-pal,vic20-ntsc -Formats .prg,.crt
#>
param(
    [Parameter(Position = 0)]
    [ValidateSet('report', 'validate', 'set', 'models', 'new')]
    [string]$Action = 'report',
    [string]$Machine,
    [string]$Key,
    [string]$Status,
    [string]$Todo,
    [switch]$ClearTodo,
    [string]$Name,
    [string]$Module,
    [string]$Cpu = '',
    [string]$Video = '',
    [string]$Audio = '',
    [string[]]$Models = @(),
    [string[]]$Formats = @(),
    [string]$Path = (Join-Path $PSScriptRoot '..' 'docs' 'emulation' 'machine-capabilities-checklist.json')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$checklist = Get-Content -LiteralPath $Path -Raw -Encoding utf8 | ConvertFrom-Json
$keys = @($checklist.checklistCriteria.core) + @($checklist.checklistCriteria.parity)
$statuses = @($checklist.statusValues.PSObject.Properties.Name)

function Get-ChecklistError {
    $ids = @($checklist.machines | ForEach-Object machineId)
    $ids | Group-Object | Where-Object Count -gt 1 | ForEach-Object { "$($_.Name): duplicate machineId" }
    foreach ($m in $checklist.machines) {
        $id = $m.machineId
        $present = @($m.checklist.PSObject.Properties.Name)
        $keys | Where-Object { $_ -notin $present } | ForEach-Object { "${id}: missing checklist key '$_'" }
        $present | Where-Object { $_ -notin $keys } | ForEach-Object { "${id}: unknown checklist key '$_'" }
        $m.checklist.PSObject.Properties | Where-Object { $_.Value -cnotin $statuses } |
            ForEach-Object { "${id}: '$($_.Name)' has unknown status '$($_.Value)' (allowed: $($statuses -join ', '))" }
        $gaps = @($m.checklist.PSObject.Properties | Where-Object { $_.Value -in 'partial', 'missing' })
        if ($gaps.Count -gt 0 -and @($m.platformSpecificTodo).Count -eq 0) {
            "${id}: has partial/missing capabilities but platformSpecificTodo is empty"
        }
        if (@($m.models).Count -eq 0) { "${id}: 'models' is empty" }
        @($m.mediaFormats) | Where-Object { $_ -notmatch '^\.[a-z0-9]+$' } |
            ForEach-Object { "${id}: media format '$_' must look like '.ext'" }
    }
}

function Get-MachineEntry([string]$id) {
    $entry = $checklist.machines | Where-Object machineId -EQ $id
    if (-not $entry) { throw "Unknown machine '$id'. Known: $(($checklist.machines.machineId) -join ', ')" }
    $entry
}

function Save-Checklist {
    $problems = @(Get-ChecklistError)
    if ($problems.Count -gt 0) {
        throw "Not saved:`n  $($problems -join "`n  ")"
    }
    $json = ($checklist | ConvertTo-Json -Depth 10) -replace "`r?`n", "`r`n"
    Set-Content -LiteralPath $Path -Value $json -Encoding utf8NoBOM
}

switch ($Action) {
    'report' {
        $selected = if ($Machine) { @(Get-MachineEntry $Machine) } else { @($checklist.machines) }
        foreach ($m in $selected) {
            $all = @($m.checklist.PSObject.Properties)
            $done = @($all | Where-Object { $_.Value -in 'implemented', 'n/a' }).Count
            Write-Output "$($m.machineId) ($($m.displayName)): $done/$($all.Count) complete"
            $all | Where-Object { $_.Value -ne 'implemented' } | ForEach-Object { Write-Output "  [$($_.Value)] $($_.Name)" }
            @($m.platformSpecificTodo) | Where-Object { $_ } | ForEach-Object { Write-Output "  todo: $_" }
        }
    }
    'validate' {
        $problems = @(Get-ChecklistError)
        $roadmapPath = Join-Path (Split-Path $Path) 'machines-roadmap.md'
        if (Test-Path -LiteralPath $roadmapPath) {
            $roadmap = Get-Content -LiteralPath $roadmapPath -Raw -Encoding utf8
            $problems += @($checklist.machines | Where-Object { -not $roadmap.Contains("``$($_.machineId)``") } |
                    ForEach-Object { "$($_.machineId): not mentioned in machines-roadmap.md" })
        }
        if ($problems.Count -gt 0) {
            $problems | ForEach-Object { Write-Output "ERROR $_" }
            exit 1
        }
        Write-Output "OK: $(@($checklist.machines).Count) machines, $($keys.Count) capabilities each."
    }
    'set' {
        if (-not ($Machine -and $Key -and $Status)) { throw 'set requires -Machine, -Key and -Status.' }
        $entry = Get-MachineEntry $Machine
        if ($Key -cnotin $keys) { throw "Unknown key '$Key'. Known: $($keys -join ', ')" }
        $entry.checklist.$Key = $Status
        if ($ClearTodo) { $entry.platformSpecificTodo = @() }
        if ($Todo) { $entry.platformSpecificTodo = @(@($entry.platformSpecificTodo) + $Todo) }
        Save-Checklist
        Write-Output "${Machine}: $Key = $Status"
    }
    'models' {
        if (-not ($Machine -and $Models)) { throw 'models requires -Machine and -Models (the complete list, comma separated).' }
        $entry = Get-MachineEntry $Machine
        # `pwsh -File` passes "a,b" as one string, so split it here.
        $entry.models = @($Models | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
        Save-Checklist
        Write-Output "${Machine}: models = $($entry.models -join ', ')"
    }
    'new' {
        if (-not ($Machine -and $Name -and $Module -and $Models)) {
            throw 'new requires -Machine, -Name, -Module and -Models (profile IDs, e.g. console1802-1mhz - not CPU names). Use -Formats only when the machine supports insertable media. -Cpu/-Video/-Audio fill the inventory fields.'
        }
        $capabilities = [ordered]@{}
        $keys | ForEach-Object { $capabilities[$_] = 'missing' }
        # `pwsh -File` passes "a,b" as one string, so split it here.
        $entry = [pscustomobject]@{
            machineId            = $Machine
            displayName          = $Name
            module               = $Module
            cpu                  = $Cpu
            video                = $Video
            audio                = $Audio
            models               = @($Models -split ',')
            mediaFormats         = @($Formats | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
            checklist            = [pscustomobject]$capabilities
            platformSpecificTodo = @('Nowa maszyna: wszystkie funkcje do zaimplementowania.')
        }
        $checklist.machines = @(@($checklist.machines) + $entry)
        Save-Checklist
        Write-Output "Added '$Machine'. Next: pass -Cpu/-Video/-Audio if you skipped them (the entry stays empty otherwise); add the machines-roadmap.md row. EmulationChecklistTests stays red until the module registers the same profile IDs AND the checklist mentions them."
    }
}
