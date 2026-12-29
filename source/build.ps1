# Сборка и установка мода Sorbet Smart Key (My Winter Car + MSCLoader 1.4.x).
# Запуск:  powershell -ExecutionPolicy Bypass -File build.ps1
param(
    [string]$GamePath = "",
    [switch]$NoInstall
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$appId = "4164420"

function Find-Game {
    param([string]$explicit)
    if ($explicit) { return $explicit }
    if ($env:MWC_PATH) { return $env:MWC_PATH }

    $steam = $null
    try { $steam = (Get-ItemProperty "HKCU:\Software\Valve\Steam" -ErrorAction Stop).SteamPath } catch { }
    if ($steam) {
        $libs = @($steam)
        $lf = Join-Path $steam "steamapps\libraryfolders.vdf"
        if (Test-Path $lf) {
            foreach ($m in [regex]::Matches((Get-Content $lf -Raw), '"path"\s+"([^"]+)"')) {
                $libs += ($m.Groups[1].Value -replace '\\\\', '\')
            }
        }
        foreach ($lib in ($libs | Select-Object -Unique)) {
            $acf = Join-Path $lib "steamapps\appmanifest_$appId.acf"
            if (Test-Path $acf) {
                $m = [regex]::Match((Get-Content $acf -Raw), '"installdir"\s+"([^"]+)"')
                if ($m.Success) {
                    $p = Join-Path $lib ("steamapps\common\" + $m.Groups[1].Value)
                    if (Test-Path $p) { return $p }
                }
            }
        }
    }

    foreach ($p in @("C:\Program Files (x86)\Steam\steamapps\common\My Winter Car",
                     "C:\Program Files\Steam\steamapps\common\My Winter Car",
                     "D:\Steam\steamapps\common\My Winter Car",
                     "D:\SteamLibrary\steamapps\common\My Winter Car")) {
        if (Test-Path $p) { return $p }
    }
    return $null
}

if (!(Test-Path $csc)) { throw "csc.exe не найден: $csc" }

$game = Find-Game $GamePath
if (!$game) { throw "My Winter Car не найдена. Укажи путь: .\build.ps1 -GamePath 'D:\Games\My Winter Car'" }
Write-Host "Игра: $game" -ForegroundColor Cyan

$managed = $null
foreach ($c in (Get-ChildItem $game -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -like "*_Data" })) {
    $m = Join-Path $c.FullName "Managed"
    if (Test-Path (Join-Path $m "Assembly-CSharp.dll")) { $managed = $m; break }
}
if (!$managed) { throw "Не найдена *_Data\Managed\Assembly-CSharp.dll в $game" }

$mscLoader = (Get-ChildItem $game -Recurse -Depth 6 -Filter "MSCLoader.dll" -ErrorAction SilentlyContinue | Select-Object -First 1).FullName
if (!$mscLoader) {
    $bundled = Join-Path $root "build\ref\mwcloader\Managed\MSCLoader.dll"
    if (Test-Path $bundled) { $mscLoader = $bundled }
}
if (!$mscLoader) { throw "MSCLoader.dll не найден. Установи MSCLoader 1.4.x для My Winter Car." }

$refs = @()
foreach ($n in @("mscorlib.dll", "System.dll", "System.Core.dll", "UnityEngine.dll", "UnityEngine.UI.dll", "Assembly-CSharp.dll", "PlayMaker.dll")) {
    $p = Join-Path $managed $n
    if (!(Test-Path $p)) { throw "Не найден $p" }
    $refs += "/r:`"$p`""
}
$refs += "/r:`"$mscLoader`""

$outDir = Join-Path $root "build"
New-Item -ItemType Directory -Force $outDir | Out-Null
$outDll = Join-Path $outDir "MwcSorbetKey.dll"
$src = @(Get-ChildItem (Join-Path $root "src") -Filter *.cs | Sort-Object Name | ForEach-Object { "`"$($_.FullName)`"" })
$sounds = Join-Path $root "assets\sounds"
$res = @()
foreach ($wav in @("starline_arm.wav", "starline_single.wav", "starline_disarm.wav")) {
    $wp = Join-Path $sounds $wav
    if (!(Test-Path $wp)) { throw "Не найден звуковой ресурс: $wp" }
    $res += "/resource:`"$wp`",MwcSorbetKey.Resources.$wav"
}

Remove-Item $outDll -Force -ErrorAction SilentlyContinue
$cscArgs = @("/nologo", "/noconfig", "/nostdlib+", "/t:library", "/optimize+", "/langversion:5", "/codepage:65001", "/out:`"$outDll`"") + $refs + $src + $res
& $csc $cscArgs 2>&1 | Where-Object { $_ -notmatch "warning CS1685" } | ForEach-Object { Write-Host $_ }
if ($LASTEXITCODE -ne 0 -or !(Test-Path $outDll)) { throw "Сборка не удалась (см. ошибки выше)" }
Write-Host "Собрано: $outDll ($( [math]::Round((Get-Item $outDll).Length / 1KB, 1) ) КБ)" -ForegroundColor Green

if (!$NoInstall) {
    $mods = Join-Path ([Environment]::GetFolderPath("MyDocuments")) "My Winter Car\Mods"
    if (!(Test-Path $mods)) { throw "Папка модов не найдена: $mods" }
    Copy-Item $outDll (Join-Path $mods "MwcSorbetKey.dll") -Force
    Write-Host "Установлено: $mods\MwcSorbetKey.dll" -ForegroundColor Green
    Write-Host "Конфиг:     $mods\Config\MwcSorbetKey.json (создастся при первом запуске)" -ForegroundColor Green
}

Write-Host ""
Write-Host "Клавиши по умолчанию (переназначаются в игре: Настройки MSCLoader -> Mod Settings -> Sorbet Smart Key): F4 — достать/убрать брелок; F5 — обороты 1500 вкл/выкл; F6 — запуск (удержание — заглушить); F7 — найти машину; F8 — переключить машину; F9 — подогрев двигателя (Webasto)." -ForegroundColor Cyan
