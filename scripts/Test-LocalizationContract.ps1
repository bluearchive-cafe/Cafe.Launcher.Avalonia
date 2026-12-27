param(
    [string]$ResourcesDirectory = (Join-Path $PSScriptRoot '../src/Cafe.Launcher.UI/Resources'),
    [ValidateNotNullOrEmpty()]
    [string[]]$SourceDirectories = @(
        (Join-Path $PSScriptRoot '../src/Cafe.Launcher'),
        (Join-Path $PSScriptRoot '../src/Cafe.Launcher.Core'),
        (Join-Path $PSScriptRoot '../src/Cafe.Launcher.UI')
    )
)

. "$PSScriptRoot/ScriptCommon.ps1"
$null = Initialize-RepoScript

& "$PSScriptRoot/Generate-LocalizationCatalog.ps1" -ResourcesDirectory $ResourcesDirectory -Check
if (-not $?) { exit 1 }
$hasErrors = $false

# PROJECT_CONVENTIONS.md §6：检查 C# 字面量，XAML 引用由目录生成器检查。
$sourceFiles = foreach ($directory in $SourceDirectories) {
    $files = @(Get-ChildItem -LiteralPath $directory -Recurse -Filter *.cs -File |
        Where-Object {
            ($_.FullName -notmatch '[\\/](bin|obj)[\\/]') -and
            ($_.FullName -notmatch '[\\/]Constants[\\/]LocalizationKeys\.cs$') -and
            ($_.FullName -notmatch '[\\/]Resources[\\/].+\.Designer\.cs$')
        })
    if ($files.Count -eq 0) {
        throw "未在 $directory 找到可检查的 C# 源文件。"
    }
    $files
}
$rawKeyPatterns = @(
    '(?s)\.[TF]\(\s*"[A-Za-z]',
    '(?s)\.I18n\[\s*"[A-Za-z]'
)
foreach ($file in $sourceFiles) {
    $content = Get-Content -LiteralPath $file.FullName -Raw -Encoding UTF8
    foreach ($rawKeyPattern in $rawKeyPatterns) {
        if ($content -match $rawKeyPattern) {
            Write-Error "$($file.FullName): Raw localization key literal passed to T()/F()/I18n[...]; use Constants/LocalizationKeys instead." -ErrorAction Continue
            $hasErrors = $true
        }
    }
}

if ($hasErrors) {
    exit 1
}
