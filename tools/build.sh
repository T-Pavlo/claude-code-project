#!/bin/bash
# Linux build: tools/build.sh SRC OUT [test]
# FX  = .NETFramework/v4.8 folder of the Microsoft.NETFramework.ReferenceAssemblies.net48 package
# CSC = csc.dll of the Microsoft.Net.Compilers.Toolset package (tasks/netcore/bincore)
set -e
S=$1;O=$2;F=${FX:?set FX};C="dotnet exec ${CSC:?set CSC}"
R="-noconfig -nostdlib+ -nologo -platform:x64 -optimize+ -codepage:65001 -langversion:5 -nowarn:1701,1702"
for l in mscorlib System System.Core System.Web.Extensions System.Security System.Net.Http System.Xaml WindowsBase PresentationCore PresentationFramework System.Speech System.Drawing System.Xml System.IO.Compression System.IO.Compression.FileSystem Facades/netstandard Facades/System.Runtime; do R="$R -r:$F/$l.dll"; done
R="$R -r:$O/NAudio.Core.dll -r:$O/NAudio.Wasapi.dll"
for x in $S/*.xaml $S/uk.txt $S/ru.txt $S/en.txt; do R="$R -res:$x,$(basename $x)"; done
SRC=$(ls $S/*.cs | grep -vE 'Tests.cs|VoiceWorker.cs|VoskWorker.cs')
if [ "$3" = test ]; then $C $R -target:exe -main:Prompter.Tests -out:$O/Check.exe $SRC $S/Tests.cs
else $C $R -target:winexe -main:Prompter.Program -out:$O/Sufler.exe -win32icon:$S/app.ico -win32manifest:$S/app.manifest $SRC; fi
mkdir -p $O/Light
$C -noconfig -nostdlib+ -nologo -platform:x64 -optimize+ -codepage:65001 -langversion:5 -r:$F/mscorlib.dll -r:$F/System.dll -r:$F/System.Core.dll -target:exe -out:$O/Light/VoskWorker.exe $S/VoskWorker.cs
