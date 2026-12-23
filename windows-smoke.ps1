$ErrorActionPreference="Stop"
Add-Type -AssemblyName PresentationFramework
$a=[Reflection.Assembly]::LoadFile((Resolve-Path RazZapret.exe).Path)
$t=$a.GetType("App")
$w=[Windows.Markup.XamlReader]::Load($a.GetManifestResourceStream("ui"))
$t.GetField("win",[Reflection.BindingFlags]"NonPublic,Static").SetValue($null,$w)

$flags=[Reflection.BindingFlags]"NonPublic,Static"
function Invoke-LauncherTest([string]$method,[object[]]$parameters){
    $t.GetMethod($method,$flags).Invoke($null,$parameters)
}
Invoke-LauncherTest WindowSetup
Invoke-LauncherTest Editor
Invoke-LauncherTest Status

$context=[Windows.Threading.DispatcherSynchronizationContext]::new()
[Threading.SynchronizationContext]::SetSynchronizationContext($context)
function Advance-Dispatcher {
    $timer=[Windows.Threading.DispatcherTimer]::new()
    $timer.Interval=[TimeSpan]::FromMilliseconds(160)
    $frame=[Windows.Threading.DispatcherFrame]::new()
    $timer.Add_Tick({$timer.Stop();$frame.Continue=$false})
    $timer.Start()
    [Windows.Threading.Dispatcher]::PushFrame($frame)
}
function Respond([bool]$value){
    $t.GetField("answer",$flags).GetValue($null).TrySetResult($value)
}

$tmp=(New-Item -ItemType Directory -Path (Join-Path $env:RUNNER_TEMP ("test 014-"+[guid]::NewGuid()))).FullName
$t.GetField("root",$flags).SetValue($null,$tmp)
$t.GetField("file",$flags).SetValue($null,"$tmp/settings.json")
$t.GetField("data",$flags).SetValue($null,$tmp)
$opt=$t.GetField("opt",$flags).GetValue($null)

Invoke-LauncherTest MakeShortcut @($tmp,$a.Location)
$link=(New-Object -ComObject WScript.Shell).CreateShortcut("$tmp\RazZapret.lnk")
if($link.TargetPath -ne $a.Location -or $link.WorkingDirectory -ne [IO.Path]::GetDirectoryName($a.Location)){throw "bad shortcut"}
$link.IconLocation
Invoke-LauncherTest MakeShortcut @($tmp,$a.Location)
Invoke-LauncherTest StartupControls
Invoke-LauncherTest Page @("Setup")
$job=Invoke-LauncherTest OfferShortcut
for($i=0;$i -lt 6;$i++){Advance-Dispatcher}
$w.FindName("TitleText").Text
Respond $false
for($i=0;$i -lt 3;$i++){Advance-Dispatcher}
if(!$job.IsCompleted -or !$opt.shortcutAsked){throw "skip failed"}
$opt.close=$true
$t.GetField("keepOpen",$flags).SetValue($null,$true)
Invoke-LauncherTest ScheduleClose
if($w.FindName("Stay").Visibility -ne "Collapsed"){throw "Unexpected auto-close"}
$t.GetField("keepOpen",$flags).SetValue($null,$false)
Invoke-LauncherTest ScheduleClose
if($w.FindName("Stay").Visibility -ne "Visible"){throw "Missing countdown"}
$w.FindName("Stay").RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
if($w.FindName("Stay").Visibility -ne "Collapsed"){throw "Unexpected auto-close"}

New-Item -ItemType Directory -Path "$tmp/bin" | Out-Null
Add-Type -TypeDefinition @"
using System;
using System.IO;
using System.Runtime.InteropServices;
class ConsoleTest {
    [DllImport("kernel32.dll")] static extern IntPtr GetConsoleWindow();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    public static void Main(string[] args) {
        File.WriteAllText("result.txt",IsWindowVisible(GetConsoleWindow()).ToString()+" "+args.Length);
    }
}
"@ -OutputAssembly "$tmp\bin\ConsoleTest.exe" -OutputType ConsoleApplication
Expand-Archive -Path ../zap.zip -DestinationPath "$tmp/profiles"
$profiles=Get-ChildItem "$tmp/profiles/*/general*.bat"
if(!$profiles){throw "No profiles to test"}
$tested=0
foreach($file in $profiles){
    $source=[IO.File]::ReadAllText($file.FullName)
    $script=Invoke-LauncherTest BackgroundProfile @($source)
    if($script.Contains("/min") -or !$script.Contains("start "+[char]34+[char]34+" /b ")){throw $file.Name}
    if($tested -lt 3){
        $mock=$script.Replace("winws2.exe","ConsoleTest.exe") -replace "(?m)^call service.bat .*$",""
        $job=Invoke-LauncherTest RunProfile @($mock)
        for($i=0;$i -lt 20 -and !$job.IsCompleted;$i++){Advance-Dispatcher}
        for($i=0;$i -lt 15 -and !(Test-Path "$tmp/bin/result.txt");$i++){Advance-Dispatcher}
        if($job.Status -ne "RanToCompletion"){throw "BAT launch failed: $($job.Exception)"}
        $result=Get-Content "$tmp/bin/result.txt"
        $result
        if($result -notmatch "^False [1-9]"){throw "visible or empty"}
        Rename-Item "$tmp/bin/result.txt" "result-$tested.txt"
    }
    $tested++
}
"Checked $tested profiles"
if(Get-ChildItem "$tmp/*.cmd"){throw "temporary script remains"}

if($w.FindName('AddPhasmo')){throw 'Unexpected Steam game shortcut button'}
if($w.FindName('Viewport').VerticalScrollBarVisibility -ne 'Hidden'){throw 'Viewport scrollbar'}
if((Invoke-LauncherTest TelegramLink @('127.0.0.1:1080')) -ne 'tg://socks?server=127.0.0.1&port=1080'){throw 'Telegram URI'}
foreach($addr in @('wrong','a:0','a:65536','a:123?extra','user:pass@address:123')){
    $bad=$false
    try{Invoke-LauncherTest TelegramLink @($addr)}catch{$bad=$true}
    if(!$bad){throw 'bad address'}
}
