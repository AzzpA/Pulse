param([switch]$Test,[switch]$Stage,[switch]$GlassTest,[switch]$InteractionTest,[switch]$SearchTest)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {throw 'This build needs .NET Framework 4.8 on Windows x64.'}
function Invoke-LightTaskCompile {
    & $compiler /nologo /utf8output /codepage:65001 /platform:x64 /warn:4 /warnaserror+ /optimize+ /debug- /r:Accessibility.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll @args
    if ($LASTEXITCODE -ne 0) {throw 'Compilation failed.'}
}
Push-Location -LiteralPath $PSScriptRoot
try {
    if (-not (Test-Path -LiteralPath 'check')) { New-Item -ItemType Directory -Name 'check' | Out-Null }
    Invoke-LightTaskCompile /target:exe /out:check\MakeIcon.exe tools\MakeIcon.cs
    & .\check\MakeIcon.exe .\check\Pulse.ico .\assets\Pulse.png
    if ($LASTEXITCODE -ne 0) {throw 'Icon compilation failed.'}
    $exe = if ($Stage) { 'check\Pulse.exe' } else { 'Pulse.exe' }
    Invoke-LightTaskCompile /target:winexe /win32manifest:app.manifest /win32icon:check\Pulse.ico "/out:$exe" src\*.cs
    Get-Item -LiteralPath $exe | Select-Object FullName, Length
    if ($SearchTest) {
        Invoke-LightTaskCompile /target:exe /main:SearchChecks /win32manifest:app.manifest /win32icon:check\Pulse.ico /out:check\SearchChecks.exe src\*.cs tests\IsolatedDesktop.cs tests\SearchChecks.cs
        & .\check\SearchChecks.exe
        if ($LASTEXITCODE -ne 0) {throw 'Search checks failed.'}
    }
    if ($InteractionTest) {
        Invoke-LightTaskCompile /target:exe /main:InteractionChecks /win32manifest:app.manifest /win32icon:check\Pulse.ico /out:check\InteractionChecks.exe src\*.cs tests\InteractionChecks.cs
        & .\check\InteractionChecks.exe
        if ($LASTEXITCODE -ne 0) {throw 'Interaction checks failed.'}
    }
    if ($GlassTest) {
        Invoke-LightTaskCompile /target:exe /main:GlassChecks /win32manifest:app.manifest /win32icon:check\Pulse.ico /out:check\GlassChecks.exe src\*.cs tests\GlassChecks.cs
        & .\check\GlassChecks.exe
        if ($LASTEXITCODE -ne 0) {throw 'Glass checks failed.'}
    }
    if ($Test) {
        Invoke-LightTaskCompile /target:exe /out:check\ReaderChecks.exe src\SystemReader.cs src\ProcessOps.cs tests\ReaderChecks.cs
        & .\check\ReaderChecks.exe
        if ($LASTEXITCODE -ne 0) {throw 'Reader checks failed.'}
        Invoke-LightTaskCompile /target:exe /main:UiChecks /win32manifest:app.manifest /win32icon:check\Pulse.ico /out:check\UiChecks.exe src\*.cs tests\UiChecks.cs
        & .\check\UiChecks.exe
        if ($LASTEXITCODE -ne 0) {throw 'UI checks failed.'}
        Invoke-LightTaskCompile /target:exe /main:ToolbarChecks /win32manifest:app.manifest /win32icon:check\Pulse.ico /out:check\ToolbarChecks.exe src\*.cs tests\ToolbarChecks.cs
        & .\check\ToolbarChecks.exe
        if ($LASTEXITCODE -ne 0) {throw 'Toolbar checks failed.'}
        if ($Stage) {
            Invoke-LightTaskCompile /target:exe /win32manifest:app.manifest /out:check\TrayChecks.exe src\TrayHost.cs tests\TrayChecks.cs
            & .\check\TrayChecks.exe
            if ($LASTEXITCODE -ne 0) {throw 'Tray checks failed.'}
        }
    }
} finally { Pop-Location }
