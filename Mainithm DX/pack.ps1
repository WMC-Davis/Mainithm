param([Parameter(Mandatory=$true)][string]$Package,[switch]$Headless)
$ErrorActionPreference = "Stop"
$Package = (Resolve-Path -LiteralPath $Package).Path
Push-Location -LiteralPath $PSScriptRoot
try {
    & "$PSScriptRoot\build.ps1" -Package $Package -Test -DrawTest -Headless:$Headless
    $version=(Get-Content -Raw "$PSScriptRoot\VERSION").Trim()
    $release = Join-Path $PSScriptRoot "release\$version"
    [void][IO.Directory]::CreateDirectory($release)
    $exe = Join-Path $release "Mainithm-$version.exe"
    $editor = Join-Path $release "Mainithm-Editor-$version.exe"
    $doc = Join-Path $release 'README.md'
    $zip = Join-Path $release "Mainithm-$version-win.zip"
    Copy-Item -LiteralPath "$PSScriptRoot\out\Mainithm.exe" -Destination $exe
    Copy-Item -LiteralPath "$PSScriptRoot\out\Mainithm-Editor.exe" -Destination $editor
    [IO.File]::WriteAllText($doc,[IO.File]::ReadAllText("$PSScriptRoot\README.md"),[Text.UTF8Encoding]::new($true))
    foreach($file in @($exe,$editor)) {
        if ((Get-Item -LiteralPath $file).VersionInfo.ProductVersion -ne $version) {throw "Version mismatch $file"}
    }
    Compress-Archive -LiteralPath $exe,$editor,$doc -DestinationPath $zip -Force
    $csc=Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    & $csc /nologo /codepage:65001 /target:exe /out:out\ReleaseCheck.exe /r:System.IO.Compression.dll tests\ReleaseCheck.cs
    if ($LASTEXITCODE) {throw 'Release check compile failed'}
    $v10=Join-Path $PSScriptRoot 'release\0.10.0\Mainithm-Editor-0.10.0.exe'
    if(Test-Path -LiteralPath $v10) {
        & .\out\ReleaseCheck.exe $zip $v10
        if ($LASTEXITCODE) {throw '0.10 migration check failed'}
    }
    $last=Join-Path $PSScriptRoot 'release\0.9.0\Mainithm-Editor-0.9.0.exe'
    if(Test-Path -LiteralPath $last) {
        & .\out\ReleaseCheck.exe $zip $last
        if ($LASTEXITCODE) {throw '0.9 migration check failed'}
    }
    $prev=Join-Path $PSScriptRoot 'release\0.8.0\Mainithm-Editor-0.8.0.exe'
    if(Test-Path -LiteralPath $prev) {
        & .\out\ReleaseCheck.exe $zip $prev
        if ($LASTEXITCODE) {throw '0.8 migration check failed'}
    }
    $checkArgs=@($zip)
    $legacy=Join-Path $PSScriptRoot 'release\0.7.0\Mainithm-Editor-0.7.0.exe'
    if (Test-Path -LiteralPath $legacy) { $checkArgs+=$legacy }
    & .\out\ReleaseCheck.exe @checkArgs
    if ($LASTEXITCODE) {throw 'Release package verification failed'}
    if(!$Headless){Copy-Item -LiteralPath "$PSScriptRoot\out\Studio200.png" -Destination "$release\Mainithm-Editor-$version.png"}
    Copy-Item -LiteralPath "$PSScriptRoot\out\panel15.png" -Destination "$release\Mainithm-Exit-$version.png"
    Copy-Item -LiteralPath "$PSScriptRoot\out\mai1.png" -Destination "$release\Mainithm-maimai-$version.png"
    Copy-Item -LiteralPath "$PSScriptRoot\out\panel1.png" -Destination "$release\Mainithm-CHUNITHM-$version.png"
    Get-FileHash -LiteralPath $exe,$editor,$zip
} finally {
    Pop-Location
}
