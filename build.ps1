[CmdletBinding()]
param(
    [switch]$SkipTests,
    [switch]$FrameworkDependent,
    [string]$OutputDir = "dist"
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
Push-Location $root

try {
    if (-not $SkipTests) {
        Write-Host "== Running tests ==" -ForegroundColor Cyan
        dotnet run --project "tests\DualSenseScreenshot.Tests" -c Release
        if ($LASTEXITCODE -ne 0) { throw "Tests failed." }
    }

    Write-Host "== Publishing DualSense Screenshot ==" -ForegroundColor Cyan
    $selfContained = if ($FrameworkDependent) { "false" } else { "true" }
    $publishArgs = @(
        "publish", "src\DualSenseScreenshot", "-c", "Release", "-r", "win-x64",
        "--self-contained", $selfContained,
        "-p:PublishSingleFile=true",
        "-p:DebugType=None",
        "-p:DebugSymbols=false",
        "-o", $OutputDir
    )
    if (-not $FrameworkDependent) {
        # Bundle the WindowsDesktop native libraries too, so dist holds one self-contained exe.
        # Single-file compression is only supported for self-contained builds.
        $publishArgs += @(
            "-p:IncludeNativeLibrariesForSelfExtract=true",
            "-p:EnableCompressionInSingleFile=true"
        )
    }

    dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) { throw "Publish failed." }

    Write-Host ""
    Write-Host "Done: $root\$OutputDir\DualSenseScreenshot.exe" -ForegroundColor Green
    if ($FrameworkDependent) {
        Write-Host "Framework-dependent build: the .NET 8 Desktop Runtime is required." -ForegroundColor Yellow
    }
}
finally {
    Pop-Location
}
