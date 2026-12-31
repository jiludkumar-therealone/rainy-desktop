$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $compiler = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ /unsafe+ /warn:4 `
        /win32manifest:app.manifest /resource:Rain.hlsl,Rain.hlsl /resource:Sample.png,Sample.png /out:RainyDesktop.scr `
        /r:System.dll,System.Core.dll,System.Drawing.dll,System.Windows.Forms.dll `
        Program.cs Settings.cs Contours.cs Taskbar.cs Simulation.cs Renderer.cs Sound.cs
    if ($LASTEXITCODE -ne 0) { throw "Compilation failed ($LASTEXITCODE)" }
    Copy-Item -LiteralPath .\RainyDesktop.scr -Destination .\RainyDesktop.exe -Force
    Write-Host "Built $PSScriptRoot\RainyDesktop.scr and identical .exe for testing"
} finally {
    Pop-Location
}
