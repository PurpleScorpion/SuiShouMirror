#Requires -Version 7.0
# Requires PowerShell 7, Windows x64, TDM-GCC-64 and Windows tar.
param([string]$Cache=(Join-Path $PSScriptRoot '.build'))
$ErrorActionPreference='Stop'
$next=$PSScriptRoot
$stage=[IO.Path]::GetFullPath($Cache)
if ((& gcc.exe -dumpmachine) -notlike 'x86_64*mingw*'){throw 'Windows x64 GCC required'}
$srcdir=Join-Path $stage 'mouse-src'
$null=New-Item -ItemType Directory -Force -Path $srcdir
function Get-VerifiedSource([string]$name,[string]$url,[string]$hash) {
 $file=Join-Path $srcdir $name
 if(!(Test-Path -LiteralPath $file)){Invoke-WebRequest -Uri $url -OutFile $file}
 if((Get-FileHash -LiteralPath $file).Hash -ne $hash){throw "Hash mismatch: $name"}
}
Get-VerifiedSource scrcpy-source.zip 'https://codeload.github.com/Genymobile/scrcpy/zip/refs/tags/v5.1' 50C1BA18BACFB820315E3D16DA8988B2ACA049836100BB79BDA64F588E022AF9
Get-VerifiedSource SDL.tar.gz 'https://codeload.github.com/libsdl-org/SDL/tar.gz/refs/tags/release-3.4.22' 57F2E10625FCC9190E3393D1C28DC9162E86C72414C50FFF679D3E3C3519C349
Get-VerifiedSource ffmpeg.tar.xz 'https://ffmpeg.org/releases/ffmpeg-9.1.tar.xz' 1A4D394AE63D190A526CD052EB4415C156B5C5E2DF37EFAB41A7DE0B8FDE2433
$zip=Join-Path $stage 'scrcpy-win64-v5.1.zip'
if(!(Test-Path -LiteralPath $zip)){Invoke-WebRequest 'https://github.com/Genymobile/scrcpy/releases/download/v5.1/scrcpy-win64-v5.1.zip' -OutFile $zip}
if((Get-FileHash -LiteralPath $zip).Hash -ne 'c605b06a5875f54dcceecc499dcee0eca0e3102ecfacf738660c12dbcbdc78d4'){throw 'scrcpy checksum mismatch'}
Expand-Archive -LiteralPath $zip -DestinationPath $srcdir -Force
$bin=Join-Path $srcdir 'scrcpy-win64-v5.1'
Expand-Archive -LiteralPath "$srcdir\scrcpy-source.zip" -DestinationPath $srcdir -Force
tar.exe -xf "$srcdir\SDL.tar.gz" -C $srcdir SDL-release-3.4.22/include
if($LASTEXITCODE){throw 'SDL headers'}
tar.exe -xf "$srcdir\ffmpeg.tar.xz" -C $srcdir --include 'ffmpeg-9.1/lib*/*.h'
if($LASTEXITCODE){throw 'ffmpeg headers'}
Set-Location -LiteralPath "$srcdir\scrcpy-5.1\app"
@"
#define HAVE_STRDUP 1
#define HAVE_ASPRINTF 1
#define HAVE_VASPRINTF 1
#define SCRCPY_VERSION "5.1"
#define PREFIX "."
#define PORTABLE 1
#define DEFAULT_LOCAL_PORT_RANGE_FIRST 27183
#define DEFAULT_LOCAL_PORT_RANGE_LAST 27199
#define HAVE_D3D11VA 1
"@ | Set-Content -LiteralPath '.\config.h' -Encoding ascii
@"
#define AV_HAVE_BIGENDIAN 0
#define AV_HAVE_FAST_UNALIGNED 1
"@ | Set-Content -LiteralPath "$srcdir\ffmpeg-9.1\libavutil\avconfig.h" -Encoding ascii
$cfg=Get-Content -LiteralPath '.\meson.build' -Raw
$cc=@('-std=gnu11','-O2','-DNDEBUG','-D_GNU_SOURCE','-D_POSIX_C_SOURCE=200809L','-D_XOPEN_SOURCE=700','-D_WIN32_WINNT=0x0A00','-DWINVER=0x0A00','-I.','-Isrc','-I../../ffmpeg-9.1','-I../../SDL-release-3.4.22/include','-w')
$sources=@([regex]::Matches($cfg.Split('feature_test_macros =')[0],"['""]src/[^'""]+\.c['""]") | ForEach-Object {$_.Value.Trim("'")})
$sources+=@('src/util/command.c','src/sys/win/file.c','src/sys/win/process.c','src/interop/interop_d3d11va.c')
$libs=@('avformat-63.dll','avcodec-63.dll','avutil-61.dll','swresample-7.dll','SDL3.dll')|ForEach-Object{Join-Path $bin $_}

gcc.exe @cc "-I$next" "$next\motion-test.c" -o "$stage\motion-test.exe"
if($LASTEXITCODE){throw 'test compilation failed'}
& "$stage\motion-test.exe"
if($LASTEXITCODE){throw 'motion tests failed'}
$folder=(Get-Location).Path
$errors=$sources | ForEach-Object -Parallel {
 Set-Location -LiteralPath $using:folder
 $flags=$using:cc
 $out=$_.Replace('/','_')+'.o'
 $r=& gcc.exe @flags -c $_ -o $out 2>&1
 if($LASTEXITCODE -ne 0){"$_ : $r"}
} -ThrottleLimit 5
if($errors){$errors;throw "compilation errors"}
$code=Get-Content -LiteralPath src\controller.c -Raw -Encoding UTF8
$code=$code.Replace('#include "controller.h"',("#include ""controller.h"""+[Environment]::NewLine+"#include ""motion.h""")).Replace('bool error = false;', 'sc_tick last_motion = 0; bool error = false;').Replace('msg = sc_vecdeque_pop(&controller->queue);','msg = sc_vecdeque_pop(&controller->queue); pace_motion(controller, &msg, &last_motion);')
if (!$code.Contains('pace_motion(controller')){throw 'source mismatch'}
("// Modified by SuiShouMirror for UHID mouse pacing."+[Environment]::NewLine+$code) | Set-Content -LiteralPath controller-paced.c -Encoding utf8NoBOM
gcc.exe @cc "-I$next" -c controller-paced.c -o src_controller.c.o
if($LASTEXITCODE){throw 'mouse compilation failed'}
$mouse=Get-Content -LiteralPath 'src\uhid\mouse_uhid.c' -Raw -Encoding UTF8
$mouse=$mouse.Replace([string][char]13,'')
$mouse=$mouse.Replace('#include "mouse_uhid.h"','#include "uhid/mouse_uhid.h"')
$mouse=$mouse.Replace('static void
sc_mouse_processor_process_mouse_motion', '#include "local-touch.h"

static void
sc_mouse_processor_process_mouse_motion')
foreach($which in 'motion','click','scroll'){
 $needle="struct sc_mouse_uhid *mouse = DOWNCAST(mp);"
 $idx=$mouse.IndexOf($needle,$mouse.IndexOf("sc_mouse_processor_process_mouse_$which("))+$needle.Length
 $mouse=$mouse.Insert($idx," if(local_touch){local_$which(mouse,event);return;}")
}
$mouse=$mouse.Replace('mouse->mouse_processor.relative_mode = true;', 'const char *rot=getenv("SSM_LOCAL_TOUCH"); local_touch=rot!=NULL; initial_rotation=rot?atoi(rot):0; touch_device=mouse; mouse->mouse_processor.relative_mode = !local_touch;')
$mouse=$mouse.Replace('if (!sc_controller_push_msg(controller, &msg)) {','if (local_touch) {msg.uhid_create.name="SSM Touch";msg.uhid_create.report_desc=touch_desc;msg.uhid_create.report_desc_size=sizeof(touch_desc);}
    if (!sc_controller_push_msg(controller, &msg)) {')
if(!$mouse.Contains('#include "local-touch.h"')){throw 'source mismatch'}
("// Modified by SuiShouMirror for local cursor and virtual touch."+[Environment]::NewLine+$mouse)|Set-Content -LiteralPath mouse-local.c -Encoding utf8NoBOM
gcc.exe @cc "-I$next" -c mouse-local.c -o src_uhid_mouse_uhid.c.o
if($LASTEXITCODE){throw 'local touch compilation failed'}
$loop=Get-Content -LiteralPath src\scrcpy.c -Raw -Encoding UTF8
$loop=$loop.Replace([string][char]13,'')
$loop=$loop.Replace('event_loop(struct scrcpy *s, bool has_screen) {','event_loop(struct scrcpy *s, bool has_screen) { extern bool ssm_wait_event(SDL_Event *);')
$loop=$loop.Replace('while (SDL_WaitEvent(&event)) {
        switch (event.type) {
            case SC_EVENT_DEVICE_DISCONNECTED:', 'while (ssm_wait_event(&event)) {
        switch (event.type) {
            case SC_EVENT_DEVICE_DISCONNECTED:')
if(!$loop.Contains('while (ssm_wait_event')){throw 'event loop mismatch'}
("// Modified by SuiShouMirror for drag release and wheel input."+[Environment]::NewLine+$loop)|Set-Content -LiteralPath loop-local.c -Encoding utf8NoBOM
gcc.exe @cc "-I$next" -c loop-local.c -o src_scrcpy.c.o
if($LASTEXITCODE){throw 'loop compilation failed'}
gcc.exe @cc "-I$next" "$next\touch-test.c" "$bin\SDL3.dll" -o "$bin\touch-test.exe"
if($LASTEXITCODE){throw 'touch test compilation failed'}
& "$bin\touch-test.exe"
if($LASTEXITCODE){throw 'touch tests failed'}
windres.exe scrcpy-windows.rc -O coff -o resource.o
if($LASTEXITCODE){throw 'windres failed'}
$objs=$sources | ForEach-Object { $_.Replace('/','_')+'.o' }
gcc.exe -static-libgcc -s -o "$stage\scrcpy-smooth.exe" @objs resource.o @libs -lws2_32 -lole32 -luuid -lgdi32 -limm32 -lversion -lsetupapi -lwinmm
if($LASTEXITCODE){throw 'link failed'}
objdump.exe -p "$stage\scrcpy-smooth.exe" | Select-String 'DLL Name'
