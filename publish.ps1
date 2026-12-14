<#
  Збирає HiTuneControl.exe (один файл).

  .\publish.ps1                    один exe (~2 МБ), потрібен .NET 10 Desktop Runtime
  .\publish.ps1 -SelfContained     один exe (~70 МБ), працює на будь-якому Windows 10/11 x64 без .NET
  .\publish.ps1 -Install           після збірки встановлює в %LOCALAPPDATA%\Programs\HiTuneControl,
                                   створює ярлик у меню «Пуск» і запускає програму

  Можна комбінувати:  .\publish.ps1 -SelfContained -Install
#>
param([switch]$SelfContained, [switch]$Install)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$out = Join-Path $PSScriptRoot 'publish'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

$dotnetArgs = @(
    'publish', 'src/HiTuneControl/HiTuneControl.csproj', '-c', 'Release', '-r', 'win-x64', '-o', $out,
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:DebugType=none'
)
if ($SelfContained) {
    $dotnetArgs += @('--self-contained', 'true', '-p:EnableCompressionInSingleFile=true')
} else {
    $dotnetArgs += @('--self-contained', 'false')
}

& dotnet @dotnetArgs
if ($LASTEXITCODE -ne 0) { throw 'Збірка не вдалася' }

$exe = Join-Path $out 'HiTuneControl.exe'
$size = [math]::Round((Get-Item $exe).Length / 1MB, 1)
Write-Host ""
Write-Host "Готово: $exe ($size МБ)" -ForegroundColor Green

if ($Install) {
    $dest = Join-Path $env:LOCALAPPDATA 'Programs\HiTuneControl'
    Get-Process HiTuneControl -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 700
    New-Item -ItemType Directory -Force $dest | Out-Null
    Copy-Item $exe $dest -Force

    $lnk = Join-Path ([Environment]::GetFolderPath('Programs')) 'HiTune Control.lnk'
    $shell = New-Object -ComObject WScript.Shell
    $sc = $shell.CreateShortcut($lnk)
    $sc.TargetPath = Join-Path $dest 'HiTuneControl.exe'
    $sc.WorkingDirectory = $dest
    $sc.Description = 'Керування навушниками UGREEN HiTune'
    $sc.Save()

    Start-Process (Join-Path $dest 'HiTuneControl.exe')
    Write-Host "Встановлено в $dest, ярлик додано в меню «Пуск»." -ForegroundColor Green
    Write-Host 'Якщо автозапуск був увімкнений зі старої копії — вимкніть і ввімкніть його знову в панелі.'
}
