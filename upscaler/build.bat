@call "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat" >nul
@cd /d "%~dp0"
@cl /nologo /O2 /LD /fp:fast texkit.c /Fe:texkit.dll
