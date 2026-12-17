# Exercise the published WinExe with an installed CLI and no credentials.
param([Parameter(Mandatory)][string]$Executable)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$desktop = [Environment]::GetFolderPath('DesktopDirectory')
$entry = Join-Path $desktop 'MultiGrokState.exe'
if (Test-Path $entry) { throw "Desktop entry already exists: $entry" }
$env:GROK_HOME = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
$env:GROK_STATE_HOME = $env:GROK_HOME
$env:MULTIGROKSTATE_CLI = $null
$env:GROK_NO_UPDATE_CHECK = '1'
$null = New-Item -ItemType Directory -Path $env:GROK_HOME
$null = New-Item -ItemType Directory -Force -Path $desktop
Copy-Item -LiteralPath $Executable -Destination $entry

# Ignore console windows already owned by the test runner.
function Get-HelperWindow {
    Get-Process -Name cmd, conhost, node, powershell, pwsh, WindowsTerminal, grok -ErrorAction SilentlyContinue |
        Where-Object { $_.MainWindowHandle -ne 0 } | ForEach-Object { $_.Id }
}
$existing = @(Get-HelperWindow)
function Assert-SingleWindow {
    if ($app.HasExited) { throw "Unexpected application exit: $($app.ExitCode)" }
    if (@(Get-Process -Name MultiGrokState -ErrorAction SilentlyContinue).Count -ne 1) {
        throw 'Expected a single application process'
    }
    foreach ($id in Get-HelperWindow) {
        if ($id -notin $existing) { throw "A helper opened a window (PID $id)" }
    }
}
function Find-Control([string]$name) {
    $condition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $name)
    $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
}
function Wait-ForSync([string]$previous) {
    $until = [DateTime]::UtcNow.AddSeconds(30)
    do {
        Assert-SingleWindow
        if (Find-Control 'No archived accounts') {
            $items = $window.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition)
            foreach ($item in $items) {
                $name = $item.Current.Name
                if ($name -like 'Synced *' -and $name -ne $previous) { return $name }
            }
        }
        Start-Sleep -Milliseconds 60
    } while ([DateTime]::UtcNow -lt $until)
    throw 'Did not observe a completed CLI refresh in the dashboard'
}

try {
    $app = Start-Process -FilePath $entry -WorkingDirectory $desktop -PassThru
    $until = [DateTime]::UtcNow.AddSeconds(30)
    do {
        Assert-SingleWindow
        $app.Refresh()
        if ($app.MainWindowHandle -ne 0) { break }
        Start-Sleep -Milliseconds 60
    } while ([DateTime]::UtcNow -lt $until)
    if ($app.MainWindowHandle -eq 0) { throw 'Main window did not open' }
    $window = [Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
    $first = Wait-ForSync ''
    Write-Host "PASS: Desktop startup and installed CLI ($first)"
    # The dashboard clock has one-second resolution.
    Start-Sleep -Milliseconds 1100
    $button = Find-Control 'Refresh'
    $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $second = Wait-ForSync $first
    Write-Host "PASS: Refresh completed ($second) with no helper window detected"
    if (!$app.CloseMainWindow() -or !$app.WaitForExit(10000) -or $app.ExitCode -ne 0) {
        throw 'Application did not close cleanly'
    }
    if (Get-Process -Name MultiGrokState -ErrorAction SilentlyContinue) { throw 'Leftover application process' }
    foreach ($id in Get-HelperWindow) {
        if ($id -notin $existing) { throw "Leftover helper window (PID $id)" }
    }
    Write-Host 'PASS: Normal shutdown with no leftover application or helper windows'
} finally {
    if ($app -and !$app.HasExited) { $app.Kill(); $app.WaitForExit() }
    Remove-Item -LiteralPath $entry
    if (@(Get-ChildItem -Force -LiteralPath $env:GROK_HOME).Count -eq 0) {
        Remove-Item -LiteralPath $env:GROK_HOME
    }
}
