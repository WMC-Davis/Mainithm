param([Parameter(Mandatory=$true)][string]$Package, [switch]$Test, [switch]$DrawTest, [switch]$Headless)
$ErrorActionPreference = "Stop"
if (Test-Path 'C:\mingw-w64\mingw64\bin\gcc.exe') {
    $env:PATH = "C:\mingw-w64\mingw64\bin;$env:PATH"
}
$Package=(Resolve-Path -LiteralPath $Package).Path
Set-Location -LiteralPath $PSScriptRoot
$dest=Join-Path $PWD 'out'
[void][IO.Directory]::CreateDirectory($dest)
$csc=Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$version=(Get-Content -Raw "$PSScriptRoot\VERSION").Trim()
if($version -notmatch '^\d+\.\d+\.\d+$'){throw 'Invalid VERSION'}
@"
[assembly:System.Reflection.AssemblyVersion("$version.0")]
[assembly:System.Reflection.AssemblyFileVersion("$version.0")]
[assembly:System.Reflection.AssemblyInformationalVersion("$version")]
[assembly:System.Reflection.AssemblyProduct("Mainithm")]
[assembly:System.Reflection.AssemblyTitle("Mainithm")]
namespace Mainithm { internal static class BuildVersion {internal const string Number="$version";} }
"@ | Set-Content out\BuildVersion.cs -Encoding Ascii
('#define MAINITHM_VERSION "'+$version+'"') | Set-Content out\version.h -Encoding Ascii
$compiler=@('/nologo','/optimize+','/codepage:65001','/warnaserror+')
$managed=Join-Path $Package 'Sinmai_Data\Managed'
if((Get-FileHash "$managed\Assembly-CSharp.dll").Hash -ne 'DC0E46A4133D4EE4781BA6DEB2FE30063DD3F82EE91C31A5A8A7E61E644D9446'){throw 'Expected SDEZ 1.70'}
$refs=@("$Package\MelonLoader\net35\0Harmony.dll","$Package\MelonLoader\net35\MelonLoader.dll")+@('Assembly-CSharp','Assembly-CSharp-firstpass','UnityEngine','UnityEngine.UI','Unity.TextMeshPro','UnityEngine.TextCoreModule','UnityEngine.UIModule','UnityEngine.TextRenderingModule','UnityEngine.CoreModule' | ForEach-Object { "$managed\$_.dll" })
$refs=$refs | ForEach-Object { "/r:$_" }
& $csc @compiler /target:library /out:out\Mainithm.Mai.dll /resource:fonts\Mainithm-MaiMaru-SC.ttf,Mainithm.MaiMaru.SC.ttf /resource:fonts\Mainithm-MaiNewRodin-SC.ttf,Mainithm.MaiRodin.SC.ttf /resource:audio.tsv,Mainithm.TrackPolicy.tsv @refs out\BuildVersion.cs shared\Bridge.cs maimai\*.cs
if($LASTEXITCODE) {throw 'maimai compile failed'}
@'
LIBRARY kernel32.dll
EXPORTS
 GetModuleHandleW@4
 CreateFileMappingW@24
 MapViewOfFile@20
 UnmapViewOfFile@4
 CloseHandle@4
 VirtualProtect@16
 FlushInstructionCache@12
 QueryPerformanceCounter@4
 QueryPerformanceFrequency@4
 GetTickCount@0
 GetCurrentProcessId@0
'@ | Set-Content out\kernel.def -Encoding Ascii
& dlltool.exe -m i386 --as-flags=--32 -k -d out\kernel.def -l out\kernel.a
if($LASTEXITCODE) {throw 'dlltool failed'}
& gcc.exe -m32 -Os -std=c11 -Wall -Wextra -Werror -ffreestanding -fno-stack-protector -fno-asynchronous-unwind-tables -c chunithm\Surface.c -o out\Surface.o
if($LASTEXITCODE) {throw 'CHUNITHM surface compile failed'}
function Build-ChuModule([string]$Name,[string[]]$Flags) {
    & gcc.exe -m32 -Os -std=c11 -Wall -Wextra -Werror -ffreestanding -fno-strict-aliasing -fno-stack-protector -fno-asynchronous-unwind-tables @Flags -c chunithm\Link.c -o "out\$Name.o"
    if($LASTEXITCODE) {throw 'CHUNITHM compile failed'}
    $extra=@()
    if($Name -eq 'TestChu'){
        & gcc.exe -m32 -Os -std=c11 -Wall -Wextra -Werror -ffreestanding -fno-stack-protector -fno-asynchronous-unwind-tables -c tests\Draw.c -o out\Draw.o
        if($LASTEXITCODE){throw 'D3D test compile failed'}
        & gcc.exe -m32 -Os -std=c11 -Wall -Werror -ffreestanding -fno-stack-protector -fno-asynchronous-unwind-tables -c tests\Soft.c -o out\Soft.o
        if($LASTEXITCODE){throw 'Software test compile failed'}
        $extra+='out\Draw.o'
        $extra+='out\Soft.o' 
    }
    & ld.exe -mi386pe --dll --dynamicbase --nxcompat --no-insert-timestamp --entry 0 -s -o "out\$Name.dll" "out\$Name.o" out\Surface.o @extra out\kernel.a
    if($LASTEXITCODE) {throw 'CHUNITHM link failed'}
}
Build-ChuModule 'Mainithm.Chu' @()
$style=@('/resource:fonts\OFL-Round.txt,Mainithm.OFL-Round.txt','/resource:fonts\Mainithm-Round.ttf,Mainithm.Mainithm-Round.ttf','/resource:fonts\Mainithm-Round-Bold.ttf,Mainithm.Mainithm-Round-Bold.ttf','/r:System.IO.Compression.dll','/resource:fonts\OFL-NotoSansSC.txt,Mainithm.FontNotice.txt','skins\*.cs')
$fontDir=Join-Path $PSScriptRoot 'fonts'
foreach ($font in 'Mainithm-MaiMaru-SC.ttf','Mainithm-MaiNewRodin-SC.ttf','Mainithm-ChuKaku-SC.ttf') {
    $fontPath=Join-Path $fontDir $font
    if (!(Test-Path -LiteralPath $fontPath)) { throw "Missing project font: $fontPath" }
    $style+="/resource:$fontPath,Mainithm.$font"
}
$resources=@('/resource:fonts\Mainithm-Round.woff2,Mainithm.Round.woff2','/resource:fonts\Mainithm-Round-Bold.woff2,Mainithm.Round-Bold.woff2','/r:System.Security.dll','/resource:web\admin.html,Mainithm.Admin.html','/r:System.Web.Extensions.dll','/r:System.Web.dll','/resource:web\index.html,Mainithm.Phone.html','/resource:out\Mainithm.Mai.dll,Mainithm.Mai.dll','/resource:out\Mainithm.Chu.dll,Mainithm.Chu.dll','/resource:aliases.builtin.tsv,Mainithm.Aliases.tsv','/resource:songs.tsv,songs.tsv','/resource:audio.tsv,audio.tsv')
& $csc @compiler /target:winexe /platform:anycpu /win32icon:launcher\Mainithm.ico /win32manifest:launcher\app.manifest /out:out\Mainithm.exe @resources @style out\BuildVersion.cs shared\Bridge.cs launcher\*.cs
if($LASTEXITCODE) {throw 'Launcher compile failed'}
(Get-Content out\BuildVersion.cs -Raw).Replace('AssemblyTitle("Mainithm")','AssemblyTitle("Mainithm Editor")') | Set-Content out\EditorVersion.cs -Encoding Ascii
& $csc @compiler /target:winexe /platform:anycpu /win32manifest:editor\editor.manifest /win32icon:launcher\Mainithm.ico /out:out\Mainithm-Editor.exe @style out\EditorVersion.cs editor\*.cs
if($LASTEXITCODE) {throw 'Editor compile failed'}
if($Test -or $DrawTest) {
    & $csc @compiler /target:exe /out:out\DetailChecks.exe tests\DetailChecks.cs maimai\SelectionDetail.cs
    if($LASTEXITCODE) {throw 'Detail test compile failed'}
    & .\out\DetailChecks.exe
    if($LASTEXITCODE) {throw 'Detail visibility tests failed'}
    & $csc @compiler /target:exe /out:out\CheckIL.exe "/r:$Package\MelonLoader\net35\0Harmony.dll" "/r:$Package\MelonLoader\net35\Mono.Cecil.dll" tests\CheckIL.cs tests\InviteChecks.cs tests\MaiPhoneChecks.cs
    if($LASTEXITCODE) {throw 'IL test compile failed'}
    & .\out\CheckIL.exe $Package
    if($LASTEXITCODE) {throw 'IL pattern check failed'}
    Build-ChuModule 'TestChu' @('-DTEST_HOST')
    & $csc @compiler /target:exe /platform:x86 /define:TEST_HOST /main:Mainithm.Checks /win32icon:launcher\Mainithm.ico /win32manifest:launcher\app.manifest /out:out\Checks.exe @resources @style out\BuildVersion.cs shared\Bridge.cs launcher\*.cs editor\*.cs tests\Checks.cs tests\Draw.cs tests\SkinBookChecks.cs tests\StyleChecks.cs tests\PhoneChecks.cs tests\PeerChecks.cs tests\CatalogChecks.cs tests\AliasChecks.cs tests\GestureChecks.cs tests\DiagnosticChecks.cs tests\ChuPhoneChecks.cs tests\DashboardChecks.cs tests\ChoiceChecks.cs tests\GridChecks.cs tests\AdapterChecks.cs
    if($LASTEXITCODE) {throw 'Test compile failed'}
    if($DrawTest) {
        & .\out\Checks.exe draw
        if($LASTEXITCODE){throw 'Draw test failed'}
    }
    if(!$Test){return}
    if($Headless) {
        & .\out\Checks.exe dashboard
        if($LASTEXITCODE){throw 'Dashboard layout regression'}
        & .\out\Checks.exe headless
    }else{& .\out\Checks.exe}
    if($LASTEXITCODE) {throw 'Checks failed'}
}
