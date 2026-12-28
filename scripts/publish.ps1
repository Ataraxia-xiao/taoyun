param(
    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release",
    [switch]$SkipFrameworkDependent,
    [switch]$SkipStandalone
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "src\Taoyun.App\Taoyun.App.csproj"

$candidates = @()
$cmd = Get-Command dotnet -ErrorAction SilentlyContinue
if ($cmd) { $candidates += $cmd.Source }
$candidates += (Join-Path $env:USERPROFILE ".dotnet\dotnet.exe")
$dotnet = $null
foreach ($candidate in ($candidates | Select-Object -Unique)) {
    if (-not (Test-Path $candidate)) { continue }
    $sdks = & $candidate --list-sdks 2>$null
    if ($LASTEXITCODE -eq 0 -and $sdks) { $dotnet = $candidate; break }
}
if (-not $dotnet) { throw "未找到带 SDK 的 dotnet，请先安装 .NET 10 SDK 或将其加入 PATH。" }

Write-Host "使用 dotnet: $dotnet" -ForegroundColor Cyan

if (-not $SkipFrameworkDependent) {
    $out = Join-Path $root "publish\win-x64"
    Write-Host "`n[1/2] 发布框架依赖版本 -> $out" -ForegroundColor Green
    & $dotnet publish $project -c $Configuration -r win-x64 --self-contained false -o $out --nologo
    if ($LASTEXITCODE -ne 0) { throw "框架依赖版本发布失败（exit $LASTEXITCODE）" }
}

if (-not $SkipStandalone) {
    $out = Join-Path $root "publish\win-x64-standalone"
    Write-Host "`n[2/2] 发布自包含单文件版本 -> $out" -ForegroundColor Green
    & $dotnet publish $project -c $Configuration -r win-x64 --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:DebugType=none `
        -o $out --nologo
    if ($LASTEXITCODE -ne 0) { throw "自包含版本发布失败（exit $LASTEXITCODE）" }
}

Write-Host "`n发布完成。" -ForegroundColor Green
Get-ChildItem (Join-Path $root "publish") -Directory -ErrorAction SilentlyContinue | ForEach-Object {
    $exe = Join-Path $_.FullName "Taoyun.App.exe"
    $size = if (Test-Path $exe) { "{0:N1} MB" -f ((Get-Item $exe).Length / 1MB) } else { "未生成" }
    Write-Host ("  {0}  ->  Taoyun.App.exe {1}" -f $_.Name, $size)
}
