$ErrorActionPreference = "Stop"

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "csc.exe not found at $csc"
}

$appExe = Join-Path $PSScriptRoot "GboardAutocorrect.exe"
$appSources = @(
    (Join-Path $PSScriptRoot "SettingsManager.cs"),
    (Join-Path $PSScriptRoot "GboardEngine.cs"),
    (Join-Path $PSScriptRoot "InputHook.cs"),
    (Join-Path $PSScriptRoot "SuggestionBarForm.cs"),
    (Join-Path $PSScriptRoot "DashboardForm.cs"),
    (Join-Path $PSScriptRoot "InstallerCore.cs"),
    (Join-Path $PSScriptRoot "SetupUninstallForm.cs"),
    (Join-Path $PSScriptRoot "Program.cs")
)

& $csc /nologo /target:winexe /optimize+ /platform:anycpu /out:$appExe $appSources
if ($LASTEXITCODE -ne 0) {
    throw "GboardAutocorrect.exe compilation failed with exit code $LASTEXITCODE"
}

$setupExe = Join-Path $PSScriptRoot "GboardAutocorrectSetup.exe"
$setupSources = @(
    (Join-Path $PSScriptRoot "SettingsManager.cs"),
    (Join-Path $PSScriptRoot "InstallerCore.cs"),
    (Join-Path $PSScriptRoot "SetupUninstallForm.cs"),
    (Join-Path $PSScriptRoot "SetupProgram.cs")
)

& $csc /nologo /target:winexe /optimize+ /platform:anycpu /resource:"$appExe,GboardAutocorrect.exe" /out:$setupExe $setupSources
if ($LASTEXITCODE -ne 0) {
    throw "GboardAutocorrectSetup.exe compilation failed with exit code $LASTEXITCODE"
}

$appInfo = Get-Item $appExe
$setupInfo = Get-Item $setupExe
Write-Host ("Built {0} ({1:N1} KB)" -f $appInfo.FullName, ($appInfo.Length / 1KB))
Write-Host ("Built {0} ({1:N1} KB)" -f $setupInfo.FullName, ($setupInfo.Length / 1KB))
