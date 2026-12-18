# Build only the offline generator. Does not change the system PATH or regenerate any fonts.
param([string]$Bin = 'C:\mingw-w64\mingw64\bin')
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$Bin=(Resolve-Path -LiteralPath $Bin).Path
foreach($file in 'g++.exe','libgcc_s_seh-1.dll','libgmp-10.dll','libmpc-3.dll','libisl-23.dll') {
    if(!(Test-Path -LiteralPath (Join-Path $Bin $file) -PathType Leaf)){throw "Incomplete MinGW-w64 bin folder. Missing $file in $Bin"}
}
$prior=$env:Path
try {
    $env:Path="$Bin;$prior"
    [void][IO.Directory]::CreateDirectory("$root\out")
    & "$Bin\g++.exe" -std=c++17 -O2 -static "$PSScriptRoot\sc_build.cpp" -o "$root\out\sc_build_local.exe"
    if($LASTEXITCODE){throw 'Font tool build failed'}
    Write-Output 'PASS offline font tool compiled. Existing TTFs unchanged.'
} finally {
    $env:Path=$prior
}
