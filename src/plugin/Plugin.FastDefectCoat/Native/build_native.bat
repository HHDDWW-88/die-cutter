@echo off
setlocal
cd /d "%~dp0"
set "VCVARS=D:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat"
if not exist "%VCVARS%" set "VCVARS=C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat"
if not exist "%VCVARS%" set "VCVARS=D:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat"
if not exist "%VCVARS%" set "VCVARS=C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat"
if not exist "%VCVARS%" set "VCVARS=C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat"
if not exist "%VCVARS%" goto novc
call "%VCVARS%" >nul
if not exist bin\x64 mkdir bin\x64
cl /nologo /utf-8 /O2 /arch:AVX2 /fp:fast /MT /EHsc /std:c++17 /DNDEBUG /D_CRT_SECURE_NO_WARNINGS /LD GrayAnomalyCore.cpp /Fe:bin\x64\FastDefectCoatAlgo.dll /link /INCREMENTAL:NO
if errorlevel 1 exit /b 1
del /q GrayAnomalyCore.obj 2>nul
pushd bin\x64
del /q *.lib *.exp 2>nul
popd
echo Built bin\x64\FastDefectCoatAlgo.dll
endlocal
exit /b 0
:novc
echo [skip] MSVC toolchain (vcvars64.bat) not found, skip native dll build, use managed fallback.
endlocal
exit /b 0
