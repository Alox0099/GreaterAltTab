# Creates dist\GreaterAltTab-Setup-<version>.exe. Requires the .NET 10 SDK and Inno Setup 6 (winget install JRSoftware.InnoSetup).
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-Location $PSScriptRoot
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 not found' }
if (Test-Path dist) { Remove-Item dist -Recurse }
# .NET is included. Native DLLs are not self-extracted: in a temporary folder, they could be replaced.
dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:DebugType=none -o dist\app --nologo -v q
& $iscc /Q "/DVersion=$(([xml](Get-Content GreaterAltTab.csproj)).Project.PropertyGroup.Version)" installer.iss
Get-Item dist\*.exe
