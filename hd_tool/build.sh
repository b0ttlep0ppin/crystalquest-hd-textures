#!/bin/bash
# Builds hdtool.exe (testing) and, when Window.cs exists, "Crystal Quest HD.exe". Uses the .NET Framework that comes with Windows.
cd "$(dirname "$0")"; CSC="/c/Program Files (x86)/Microsoft Visual Studio/2022/BuildTools/MSBuild/Current/Bin/Roslyn/csc.exe"; mkdir -p build
O="-nologo -unsafe -optimize+ -platform:x64 -langversion:7.3 -warn:3 -resource:data/plan.txt,plan.txt"; C="src/Archive.cs src/Picture.cs src/ZoneList.cs src/Engine.cs"
MSYS_NO_PATHCONV=1 "$CSC" $O -target:exe -out:build/hdtool.exe $C src/Cli.cs || exit 1
[ -f src/Window.cs ] && { MSYS_NO_PATHCONV=1 "$CSC" $O -target:winexe -win32manifest:src/app.manifest "-out:build/Crystal Quest HD.exe" $C src/Window.cs || exit 1; }; ls -la build/*.exe
