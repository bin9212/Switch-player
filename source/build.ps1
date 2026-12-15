$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /win32icon:"$root\SwitchPlayer.ico" /out:"$root\SwitchPlayer.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:"$root\DirectShowLib.dll" "$PSScriptRoot\Player.cs" "$PSScriptRoot\GpuDisplay.cs"
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
