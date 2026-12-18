param([Parameter(Mandatory=$true)][string[]]$Sample)
$ErrorActionPreference = 'Stop'
$files = @($Sample | ForEach-Object { (Resolve-Path -LiteralPath $_).Path })
Push-Location (Join-Path $PSScriptRoot '..')
try {
    if(Test-Path 'C:\mingw-w64\mingw64\bin\gcc.exe') { $env:PATH="C:\mingw-w64\mingw64\bin;$env:PATH" }
    [void][IO.Directory]::CreateDirectory((Join-Path $PWD 'out'))
    & gcc.exe -m32 -Os -std=c11 -Wall -Wextra -Werror -ffreestanding -fno-strict-aliasing -fno-stack-protector -fno-asynchronous-unwind-tables -c tests\Score.c -o out\score-test.o
    if($LASTEXITCODE){throw 'Score test compile failed'}
    & ld.exe -mi386pe --dll --dynamicbase --nxcompat --no-insert-timestamp --entry 0 -s -o out\ScoreTest.dll out\score-test.o
    if($LASTEXITCODE){throw 'Score test link failed'}
    @'
using System;
using System.IO;
using System.Runtime.InteropServices;
class ScoreTestHost {
    [DllImport("ScoreTest.dll", CallingConvention=CallingConvention.Cdecl)]
    static extern int exerciseScore([In] byte[] exe);
    static int Main(string[] paths) {
        foreach(string path in paths){
            byte[] native=File.ReadAllBytes(path);
            if(native.Length<0x132b400 || BitConverter.ToUInt16(native,0)!=0x5a4d)return 1;
            int line=exerciseScore(native);
            if(line!=0){Console.WriteLine("FAIL Score.c line "+line);return 1;}
            Console.WriteLine("PASS score bindings, chart, grade, FC/AJ/AJC, unplayed, invalid chart, restoration");
        }
        return 0;
    }
}
'@ | Set-Content out\ScoreTestHost.cs -Encoding ascii
    & "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x86 /out:out\ScoreTestHost.exe out\ScoreTestHost.cs
    if($LASTEXITCODE){throw 'Score host compile failed'}
    & .\out\ScoreTestHost.exe @files
    if($LASTEXITCODE){throw 'Score test failed'}
} finally {
    Pop-Location
}
