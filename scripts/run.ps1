param(
    [switch]$UseIsolatedData
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "src\Taoyun.App\Taoyun.App.csproj"

$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue)?.Source
if (-not $dotnet) {
    $fallback = Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"
    if (Test-Path $fallback) { $dotnet = $fallback }
    else { throw "未找到 dotnet SDK，请先安装 .NET 10 SDK 或将其加入 PATH。" }
}

if ($UseIsolatedData) {
    $env:TAOYUN_DATA_DIR = Join-Path $root ".dev-data"
    Write-Host "使用隔离数据目录：$env:TAOYUN_DATA_DIR" -ForegroundColor Yellow
}

& $dotnet run --project $project --nologo
