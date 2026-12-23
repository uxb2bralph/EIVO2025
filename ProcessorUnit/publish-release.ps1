<#
.SYNOPSIS
    建置 ProcessorUnit 並發佈到 WebHome 站台，執行中的 ProcessorUnit 會自動換版。
.EXAMPLE
    .\publish-release.ps1 -WebHomePath G:\Project\PublishedWeb\EIVO2025
.NOTES
    WebHome 不需重新啟動。若站台改了 ProcessorUnitReleasePath 設定，請以 -ReleasePath 指定該目錄。
#>
[CmdletBinding(DefaultParameterSetName = 'WebHome')]
param(
    [Parameter(Mandatory, ParameterSetName = 'WebHome')]
    [string]$WebHomePath,

    [Parameter(Mandatory, ParameterSetName = 'Release')]
    [string]$ReleasePath,

    # 四段式版本，每段上限 65534；預設為目前時間
    [version]$Version = (Get-Date -Format 'yyyy.M.d.Hmm'),

    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

if ($Version.Revision -lt 0) { throw "版本必須為四段式：$Version" }

if ($WebHomePath) {
    if (-not (Test-Path (Join-Path $WebHomePath 'WebHome.dll'))) {
        throw "$WebHomePath 不是 WebHome 站台目錄（找不到 WebHome.dll）"
    }
    $ReleasePath = Join-Path $WebHomePath 'App_Data\ProcessorUnit'
}
$null = New-Item -ItemType Directory -Force $ReleasePath
$ReleasePath = (Resolve-Path $ReleasePath).ProviderPath

$manifestFile = Join-Path $ReleasePath 'manifest.json'
$previous = $null
if (Test-Path $manifestFile) {
    $previous = Get-Content $manifestFile -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($Version -le [version]$previous.version) {
        throw "版本 $Version 必須大於已發佈的 $($previous.version)，否則不會更新"
    }
}

$work = Join-Path ([IO.Path]::GetTempPath()) "ProcessorUnit-$([guid]::NewGuid().ToString('N'))"
try {
    $output = Join-Path $work 'publish'
    & dotnet publish (Join-Path $PSScriptRoot 'ProcessorUnit.csproj') -c $Configuration -o $output "-p:ProcessorUnitVersion=$Version" -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish 失敗（$LASTEXITCODE）" }

    # 執行期資料與設定（含連線字串）不得進入套件
    foreach ($name in 'App_Data', 'logs', '_update') {
        $path = Join-Path $output $name
        if (Test-Path $path) { Remove-Item $path -Recurse -Force }
    }

    $fileName = "ProcessorUnit-$Version.zip"
    $zip = Join-Path $work $fileName
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($output, $zip)

    $manifest = [ordered]@{
        version     = "$Version"
        fileName    = $fileName
        sha256      = (Get-FileHash $zip -Algorithm SHA256).Hash
        size        = (Get-Item $zip).Length
        publishedAt = (Get-Date).ToString('o')
    } | ConvertTo-Json

    # 套件就位後才更新 manifest；以搬移取代寫入，站台不會讀到不完整的內容
    Copy-Item $zip (Join-Path $ReleasePath $fileName)
    $temp = "$manifestFile.tmp"
    [IO.File]::WriteAllText($temp, $manifest)
    Move-Item $temp $manifestFile -Force
}
finally {
    if (Test-Path $work) { Remove-Item $work -Recurse -Force }
}

# 保留前一版（可能仍在下載），清除更舊的套件
$keep = @($fileName)
if ($previous) { $keep += $previous.fileName }
Get-ChildItem $ReleasePath -Filter 'ProcessorUnit-*.zip' | Where-Object { $keep -notcontains $_.Name } | Remove-Item

Write-Host "已發佈 ProcessorUnit $Version 至 $ReleasePath"
