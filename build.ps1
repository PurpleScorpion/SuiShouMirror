#Requires -Version 7.0
param([string]$Cache=(Join-Path $PSScriptRoot '.build'),[switch]$Test,[switch]$RebuildMouse,[switch]$UseArchivedClient,[switch]$Package)
$ErrorActionPreference='Stop'
if($Test -and $Package){throw 'Package requires a release build'}
$source=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Wizard.cs') -Raw
if($source -notmatch 'AssemblyVersion\("(\d+\.\d+\.\d+)\.\d+"\)'){throw 'Missing assembly version'}
$version=$Matches[1]
$product="随手投屏 v$version"
$Cache=[IO.Path]::GetFullPath($Cache)
Set-Location -LiteralPath $PSScriptRoot
& "$PSScriptRoot\check-languages.ps1"
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$null=New-Item -Path $Cache -ItemType Directory -Force
$zip=Join-Path $Cache 'scrcpy-win64-v5.1.zip'
$qr=Join-Path $Cache 'qr\lib\net40\QRCoder.dll'
$lic=Join-Path $PSScriptRoot 'licenses\QRCoder-MIT.txt'
if(!(Test-Path -LiteralPath $zip)){Invoke-WebRequest 'https://github.com/Genymobile/scrcpy/releases/download/v5.1/scrcpy-win64-v5.1.zip' -OutFile $zip}
if(!(Test-Path -LiteralPath $qr)){
 $qzip=Join-Path $Cache 'qrcoder.zip'
 Invoke-WebRequest 'https://api.nuget.org/v3-flatcontainer/qrcoder/1.7.0/qrcoder.1.7.0.nupkg' -OutFile $qzip
 if((Get-FileHash -LiteralPath $qzip).Hash -ne 'B2CB124014C77F571458D418144109F0F44BB38F3A7220EC5EDAF02FEA336485'){throw 'QRCoder package checksum mismatch'}
 Expand-Archive -LiteralPath $qzip -DestinationPath (Join-Path $Cache 'qr') -Force
}
if((Get-FileHash -LiteralPath $zip).Hash -ne 'c605b06a5875f54dcceecc499dcee0eca0e3102ecfacf738660c12dbcbdc78d4'){throw 'scrcpy checksum mismatch'}
if((Get-FileHash -LiteralPath $qr).Hash -ne '1FCB252A5F758D5F8AF8581A9250BC2114420E15B7FEE61DF22289D8627FADCD'){throw 'QR checksum mismatch'}
$client=Join-Path $Cache 'scrcpy-smooth.exe'
$rebuild=$RebuildMouse -or !(Test-Path -LiteralPath $client)
if($UseArchivedClient){
 if($RebuildMouse){throw 'Do not combine -UseArchivedClient with -RebuildMouse'}
 if(!(Test-Path -LiteralPath $client) -or (Get-FileHash -LiteralPath $client).Hash -ne 'CA07AF6E6C77F2C40DA43548C26C57A04D42A5EFD218F6EB80ACCBEFF05536D7'){
  throw 'The verified v1.10.1 client is required in the build cache'
 }
 $rebuild=$false
}elseif(!$rebuild){
 $built=(Get-Item -LiteralPath $client).LastWriteTimeUtc
 foreach($file in 'local-touch.h','motion.h','build-mouse.ps1'){
  if((Get-Item -LiteralPath (Join-Path $PSScriptRoot $file)).LastWriteTimeUtc -gt $built){$rebuild=$true}
 }
}
if($rebuild){
 & "$PSScriptRoot\build-mouse.ps1" -Cache $Cache
 Set-Location -LiteralPath $PSScriptRoot
}
# Keep the pinned upstream archive in the build cache only. Platform Tools
# come directly from Google or a verified local archive on the user's PC.
$runtime=Join-Path $Cache 'mirror-runtime.zip'
$files=@('scrcpy.exe','scrcpy-server','SDL3.dll','scrcpy.png','disconnected.png','LICENSE.txt',
         'avcodec-63.dll','avformat-63.dll','avutil-61.dll','swresample-7.dll','libusb-1.0.dll')
$original=[IO.Compression.ZipFile]::OpenRead($zip)
try {
 $filtered=[IO.Compression.ZipArchive]::new([IO.File]::Create($runtime),[IO.Compression.ZipArchiveMode]::Create)
 try{
  foreach($name in $files){
   $entry=$original.GetEntry("scrcpy-win64-v5.1/$name")
   if(!$entry){throw "Missing upstream file $name"}
   $dest=$filtered.CreateEntry($name,[IO.Compression.CompressionLevel]::Optimal)
   $dest.LastWriteTime=[DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
   $inputStream=$entry.Open()
   try{
    $outputStream=$dest.Open()
    try{$inputStream.CopyTo($outputStream)}finally{$outputStream.Dispose()}
   }finally{$inputStream.Dispose()}
  }
 }finally{$filtered.Dispose()}
}finally{$original.Dispose()}
$seal=Join-Path $Cache 'RuntimeSeal.cs'
$digest=(Get-FileHash -LiteralPath $runtime).Hash.ToLowerInvariant()
[IO.File]::WriteAllText($seal,('internal static class RuntimeSeal { internal const string Sha256="'+$digest+'"; }'))
$opt=@('/nologo','/platform:x64','/optimize+','/codepage:65001',"/r:$fx\WPF\WindowsBase.dll","/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\PresentationFramework.dll","/r:$fx\System.Xaml.dll","/r:$fx\System.IO.Compression.dll","/r:$fx\System.IO.Compression.FileSystem.dll","/r:$qr","/resource:$qr,qr.dll","/resource:$lic,qr-license","/resource:$runtime,scrcpy.zip",'/resource:Scrollbars.xaml,scrollbars.xaml','/resource:Wizard.xaml,wizard.xaml',"/resource:$client,scrcpy-smooth.exe",'/r:System.Windows.Forms.dll','/r:System.Drawing.dll')
if(Test-Path -LiteralPath '.\Mirror.ico'){$opt+='/win32icon:Mirror.ico'}
$languages=@('Language.cs','LanguageMenu.cs')
foreach($code in 'zh-CN','en'){
 $languages+="/resource:languages\$code.tsv,lang.$code"
}
if($Test){$opt+=@('/define:TEST','/target:exe',"/out:$Cache\Check.exe","Tests.cs","LayoutTests.cs","UpdateTests.cs","LanguageTests.cs","DistributionTests.cs","AdbManagementTests.cs","ProjectionTests.cs","MirrorTests.cs","ShortcutTests.cs","SoundTests.cs")}else{$opt+=@('/target:winexe',"/out:$product.exe")}
$opt+=@($seal,'PlatformTools.cs','AdbSourcePicker.cs','/resource:AdbSource.xaml,adbsource.xaml','WizardTools.cs','ToolsDialog.cs','/resource:Tools.xaml,tools.xaml')
$opt+=$languages
$opt+=@('/r:System.Web.Extensions.dll','/resource:Layouts.xaml,layouts.xaml','/resource:Prompt.xaml,prompt.xaml','/resource:assets\genshin-layout.json,genshin-layout.json','/resource:assets\genshin-1.13.3.json,genshin-1.13.3.json','/resource:assets\genshin-1.13.6.json,genshin-1.13.6.json','AppPrompt.cs','GameBook.cs','GamePad.cs','GameChannel.cs','GameSession.cs','LayoutEditor.cs','Brands.cs','Compatibility.cs','/r:System.Runtime.Serialization.dll','UpdateSource.cs','UpdatePanel.cs','AdbSession.cs','Bridge.cs','Wizard.cs','Help.cs','Notices.cs','/resource:Help.xaml,help.xaml','/resource:packaging\许可与第三方声明.txt,notices.txt','Guide.cs','Home.cs','Sessions.cs','ScreenPower.cs','Devices.cs','Apps.cs','Mouse.cs','Tray.cs')
$opt+=@('/r:Microsoft.CSharp.dll','/r:Microsoft.VisualBasic.dll','Installation.cs','Profile.cs','Storage.cs','OldPackages.cs','Removal.cs','/resource:RemoveWorker.ps1,remove-worker.ps1')
$opt+=@('Upgrade.cs','Shortcuts.cs','/resource:Shortcuts.xaml,shortcuts.xaml')
$opt+=@('/resource:assets\app-names.tsv,app-names.tsv','AppCatalog.cs','Foreground.cs','ProjectionBridge.cs','ProjectionTools.cs','SoundProfile.cs','PhoneSound.cs','SoundEditor.cs','/resource:Sound.xaml,sound.xaml','Navigation.cs','MirrorWindow.cs','WindowTools.cs','/resource:MirrorWindow.xaml,mirror-window.xaml')
$opt+=@('/r:System.Security.dll','FileTransfer.cs','TransferQueue.cs','FileChannel.cs','FileManager.cs','FileDrag.cs','TransferHistory.cs','Resume.cs','/resource:Files.xaml,files.xaml')
if($Test){$opt+='FileTests.cs'}
if($Test){$opt+=@('Setup.cs','/resource:Setup.xaml,setup.xaml','StorageTests.cs')}
if($Test){
 $native=Select-String -LiteralPath ($opt | Where-Object { $_ -like '*.cs' }) -Pattern '\b(MessageBox|TaskDialog|MsgBox)\s*(\.|\()'
 if($native){ throw 'Use AppPrompt for application confirmations and alerts.' }
}
& "$fx\csc.exe" @opt
if($LASTEXITCODE -ne 0){throw 'Compilation failed'}

if($Package){
 & python -B "$PSScriptRoot\third_party.py" "$Cache" "v$version"
 if($LASTEXITCODE -ne 0){throw 'Third-party source packaging failed'}
 # Use a fresh folder and a fixed file list to avoid including stale binaries or personal data.
 $stage=Join-Path $Cache ("package-"+[Guid]::NewGuid().ToString('N'))
 $portable=Join-Path $stage '便携版'
 $null=New-Item -ItemType Directory -Path $portable -Force
 $exe=Join-Path $PSScriptRoot "$product.exe"
 $hash=(Get-FileHash -LiteralPath $exe).Hash
 Copy-Item -LiteralPath $exe -Destination $portable
 Copy-Item -LiteralPath '.\packaging\许可与第三方声明.txt' -Destination $portable
 $readme=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'packaging\使用前请读.txt'))
 $readme=$readme.Replace('{{tag}}',"v$version").Replace('{{sha256}}',$hash)
 if(!$readme.Contains($hash)){throw 'Missing portable SHA-256'}
 [IO.File]::WriteAllText((Join-Path $portable '使用前请读.txt'),$readme)
 $bundle=Join-Path $Cache "$product.zip"
 Compress-Archive -LiteralPath $portable -DestinationPath $bundle -Force
 Write-Output $bundle
 $installer=Join-Path $Cache "$product 安装版.exe"
 $versionSource=Join-Path $Cache 'SetupVersion.cs'
 [IO.File]::WriteAllText($versionSource,('[assembly: System.Reflection.AssemblyVersion("'+$version+'.0")]'))
 $setupOptions=@('/nologo','/platform:x64','/optimize+','/codepage:65001','/target:winexe','/win32icon:Mirror.ico',"/out:$installer",
    "/r:$fx\WPF\WindowsBase.dll","/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\PresentationFramework.dll","/r:$fx\System.Xaml.dll",
    '/r:System.Windows.Forms.dll','/r:Microsoft.CSharp.dll','/resource:Setup.xaml,setup.xaml','/resource:Scrollbars.xaml,scrollbars.xaml',"/resource:$exe,portable.exe",
    "/r:$fx\System.IO.Compression.dll","/r:$fx\System.IO.Compression.FileSystem.dll",
    'Setup.cs','PlatformTools.cs','AdbSourcePicker.cs','/resource:AdbSource.xaml,adbsource.xaml','Installation.cs','Profile.cs','Upgrade.cs',$versionSource)
 $setupOptions+=$languages
 & "$fx\csc.exe" @setupOptions
 if($LASTEXITCODE -ne 0){throw 'Installer compilation failed'}
 Write-Output $installer
}
