param([string]$AuditDir='out\catalog10',[string]$Python='python')
$ErrorActionPreference='Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    $v=(Get-Content -LiteralPath VERSION -Raw).Trim()
    if ($v -notmatch '^\d+\.\d+\.\d+$') { throw "Bad VERSION" }
    $dest="release\$v"
    if(!(Test-Path -LiteralPath "$dest\Mainithm-$v-win.zip")) {throw 'Run pack.ps1 first'}
    $files=@("fonts\Mainithm-MaiMaru-SC.ttf","fonts\Mainithm-MaiNewRodin-SC.ttf","fonts\Mainithm-ChuKaku-SC.ttf","fonts\README-SC.txt","fonts\OFL-NotoSansSC.txt")
    $preview="$dest\Mainithm-Fonts-SC-$v.png"
    $fontZip="$dest\Mainithm-Fonts-SC-$v.zip"
    if((Get-Item out\sc\specimen.png).LastWriteTimeUtc -lt (Get-Item fonts\*.ttf | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).LastWriteTimeUtc) {throw 'Rebuild proof with tools/sc_specimen.py'}
    Copy-Item -LiteralPath out\sc\specimen.png -Destination $preview
    $files+=@($preview)
    Compress-Archive -LiteralPath $files -DestinationPath $fontZip -Force
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $fontZip).Path)
    try {
        if ($zip.Entries.Count -ne $files.Length){throw 'Font ZIP size mismatch'}
        foreach($p in $files) {
            $stream=$zip.GetEntry([IO.Path]::GetFileName($p)).Open()
            try {
                if((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash -LiteralPath $p).Hash){throw "Font ZIP mismatch $p"}
            } finally {$stream.Dispose()}
        }
    } finally {$zip.Dispose()}
    Write-Host "PASS font ZIP ($($files.Count) files)"
    $reports=@("Mainithm-shared-songs.csv","Mainithm-catalog-audit.csv","Mainithm-catalog.md")
    $rows=@(Import-Csv -LiteralPath "$AuditDir\$($reports[0])" -Encoding UTF8)
    $tsv=Get-Content songs.tsv -Encoding UTF8
    if($rows.Length -ne $tsv.Length){throw 'Report size mismatch'}
    foreach($row in $rows){
        $ids=(@($row.'舞萌 STD ID',$row.'舞萌 DX ID') | Where-Object {$_}) -join ','
        if($tsv -cnotcontains ($row.'舞萌曲名'.TrimStart("'")+"`t"+$ids+"`t"+$row.'中二常规 ID')){
            throw ("Check report IDs "+$ids+" - "+$row.'中二常规 ID')
        }
    }
    # Stage-one duration flags are not playability decisions. Publish only
    # the table with full alignment results and the verified list of cuts.
    & $Python "$PSScriptRoot\report_audio.py" $AuditDir $dest
    if($LASTEXITCODE){throw 'Audio report does not match the shipping table'}
    foreach($card in @(@("panel1","CHUNITHM"),@("mai1","maimai"),@("mai8","disabled"))){
        Copy-Item -LiteralPath ("out\"+$card[0]+".png") -Destination ("$dest\Mainithm-"+$card[1]+"-$v.png")
    }
    Write-Host "PASS $($rows.Length) report entries"
    Get-ChildItem -LiteralPath $dest -File | Sort-Object Name | Where-Object Name -ne 'SHA256SUMS.txt' | ForEach-Object {
        (Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()+'  '+$_.Name
    } | Set-Content -LiteralPath "$dest\SHA256SUMS.txt" -Encoding Ascii
} finally {Pop-Location}

