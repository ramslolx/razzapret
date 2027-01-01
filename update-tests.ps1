$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
Add-Type -AssemblyName PresentationFramework,System.Web.Extensions
$a=[Reflection.Assembly]::LoadFrom((Resolve-Path ./RazZapret.exe).Path)
$t=$a.GetType('App')
$flags=[Reflection.BindingFlags]'Static,NonPublic'
$j=New-Object Web.Script.Serialization.JavaScriptSerializer
$m=$t.GetMethod('Candidate',$flags)
function Check-Channel($tags,$launcher,$beta,$installed,$expected){
 $list=foreach($tag in $tags){
  @{tag_name=$tag.TrimStart('*','!');draft=$tag.StartsWith('!');prerelease=$tag.StartsWith('*');assets=@(@{name=$(if($launcher){'RazZapret.exe'}else{'zap.zip'})})}
 }
 $items=$j.Deserialize($j.Serialize(@($list)),$a.GetType('App+Release').MakeArrayType())
 $chosen=$m.Invoke($null,@($items,$launcher,$beta,$installed))
 if([string]$chosen.tag_name -ne $expected){throw "Wrong release $($chosen.tag_name) vs $expected"}
}
$tags=@('*v0.5.0-beta.2','v0.4.1','*v0.5.0-beta.10','!v0.6.0')
Check-Channel $tags $true $true '0.4.0' 'v0.5.0-beta.10'
Check-Channel $tags $true $false '0.4.0' 'v0.4.1'
Check-Channel ($tags+'v0.5.0') $true $true '0.4.0' 'v0.5.0'
Check-Channel @('v0.4.0-beta.1','v0.4.0') $true $true '0.4.0' ''
Check-Channel @('2.0.0-rc3','2.0.0') $false $true '2.0.0-rc2' '2.0.0'
Check-Channel @('2.0.0-rc3','*2.0.1','1.9.9') $false $false '1.9.8' '1.9.9'
Check-Channel @('*2.0.0-rc3','2.0.0-beta.4') $false $true '1.9.8' '2.0.0-rc3'
Check-Channel @('2.0.0') $false $false '2.1.0-beta.1' ''
'8 channel checks passed'
$opt=$t.GetField('opt',$flags).GetValue($null)
if(!$opt.update -or $opt.betaLauncher -or $opt.betaZapret){throw 'defaults'}
if($j.Deserialize('{"update":false}',$opt.GetType()).update){throw 'migration'}
$w=[Windows.Markup.XamlReader]::Load($a.GetManifestResourceStream('ui'))
$t.GetField('win',$flags).SetValue($null,$w)
$t.GetField('file',$flags).SetValue($null,(Join-Path $env:TEMP ('rz-'+[guid]::NewGuid()+'.json')))
$t.GetMethod('SetupBeta',$flags).Invoke($null,@())
$w.Measure([Windows.Size]::new(590,910))
$w.Arrange([Windows.Rect]::new(0,0,590,910))
function Click-Control($n){$w.FindName($n).RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Primitives.ButtonBase]::ClickEvent))}
Click-Control BetaButton
if(!$w.FindName('BetaPanel').IsEnabled){throw 'expand'}
$w.FindName('BetaZapret').IsChecked=$true
Click-Control BetaZapret
Click-Control BetaButton
if($w.FindName('BetaPanel').IsEnabled -or !$opt.betaZapret -or $opt.betaLauncher){throw 'collapse'}
$tempFile=$t.GetField('file',$flags).GetValue($null)
$saved=$j.Deserialize([IO.File]::ReadAllText($tempFile),$opt.GetType())
if(!$saved.betaZapret -or $saved.betaLauncher){throw 'saved channels'}
$logs=$tempFile+'.logs'
$t.GetField('logDir',$flags).SetValue($null,$logs)
$t.GetMethod('SetupLog',$flags).Invoke($null,@())
$log=$t.GetMethod('Log',$flags)
$log.Invoke($null,@('disabled'))
if(Test-Path $logs){throw 'log created without consent'}
Click-Control LogEnabled
$path=$w.FindName('LogPath').Text
$stopLabel=$w.FindName('LogEnabled').Content
if($path -notmatch 'RazZapret-0\.4\.6-\d{4}-\d\d-\d\dT\d\d-\d\d-\d\d\.\d{3}Z\.txt$'){throw 'timestamp'}
$log.Invoke($null,@('first-run'))
$saved=$j.Deserialize([IO.File]::ReadAllText($tempFile),$opt.GetType())
if(!$saved.logSid -or !(Test-Path $path)){throw 'no persistence'}
$t.GetField('opt',$flags).SetValue($null,$saved)
$t.GetField('recording',$flags).SetValue($null,$false)
$w=[Windows.Markup.XamlReader]::Load($a.GetManifestResourceStream('ui'))
$t.GetField('win',$flags).SetValue($null,$w)
$t.GetMethod('SetupLog',$flags).Invoke($null,@())
$log.Invoke($null,@('second-run'))
$t.GetMethod('LogFailure',$flags).Invoke($null,@([Exception]::new('private-value'),'test'))
$body=[IO.File]::ReadAllText($path)
if($stopLabel -ne $w.FindName('LogEnabled').Content -or !$body.Contains('RESUME') -or !$body.Contains('START')){throw 'resume'}
if(!$body.Contains('first-run') -or !$body.Contains('second-run') -or !$body.Contains('Exception') -or $body.Contains('private-value')){throw 'log content'}
[IO.File]::WriteAllText($path,('x'*4194304))
$log.Invoke($null,@('rotated'))
if(!(Test-Path ($path+'.old'))){throw 'rotation'}
Click-Control LogEnabled
$before=[IO.File]::ReadAllText($path)
$log.Invoke($null,@('disabled'))
if($saved.logSid -or $before -ne [IO.File]::ReadAllText($path)){throw 'stop'}
if(!$before.Contains('STOP') -or $stopLabel -eq $w.FindName('LogEnabled').Content){throw 'button'}
Click-Control LogEnabled
$next=$w.FindName('LogPath').Text
if($next -eq $path -or !(Test-Path $next)){throw 'new file'}
Click-Control LogEnabled
$t.GetMethod('DeleteLog',$flags).Invoke($null,@())
if((Test-Path $next) -or [IO.File]::ReadAllText($path) -ne $before){throw 'unexpected deletion'}
$saved.logName=[IO.Path]::GetFileName($path)
$t.GetMethod('DeleteLog',$flags).Invoke($null,@())
if((Test-Path $path) -or (Test-Path ($path+'.old'))){throw 'delete'}
[IO.Directory]::Delete($logs)
'Log default, resume, privacy, rotation, stop and delete passed'
Remove-Item -LiteralPath $tempFile
'UI and settings passed'
$apply=$t.GetMethod('ApplyConnection',$flags)
$interval=$t.GetMethod('PollSeconds',$flags)
function Check-ConnectionState([bool]$youtube,[bool]$online,[bool]$first,[bool]$offline,[int]$seconds,[bool]$checking=$false){
    $apply.Invoke($null,@($youtube,$online,$first))
    if($t.GetField('offline',$flags).GetValue($null) -ne $offline){throw 'Wrong offline status'}
    if($t.GetField('checkingNetwork',$flags).GetValue($null) -ne $checking){throw 'Startup grace period'}
    if(($online -or $offline) -and $t.GetField('youtubeUnavailable',$flags).GetValue($null) -ne ($online -and !$youtube)){throw 'YouTube-only outage'}
    if($interval.Invoke($null,@($online)) -ne $seconds){throw 'Wrong retry interval'}
}
Check-ConnectionState $false $false $true  $false 5 $true
Check-ConnectionState $false $false $false $false 5 $true
Check-ConnectionState $false $false $false $true  5
Check-ConnectionState $true  $true  $false $false 60
Check-ConnectionState $false $false $false $false 5
Check-ConnectionState $false $true  $false $false 60
Check-ConnectionState $false $false $false $false 5
Check-ConnectionState $false $false $false $true 5
Check-ConnectionState $true $true $false $false 60
$recover=$t.GetMethod('CanRecover',$flags)
if(!$recover.Invoke($null,@($true,$true,$false,120.0))){throw 'no recovery'}
if($recover.Invoke($null,@($true,$true,$false,20.0)) -or $recover.Invoke($null,@($true,$false,$false,200.0)) -or $recover.Invoke($null,@($false,$true,$false,200.0)) -or $recover.Invoke($null,@($true,$true,$true,200.0))){throw 'unsafe recovery'}
$child=Start-Process -FilePath "$env:SystemRoot\System32\cmd.exe" -ArgumentList '/d /c exit 37' -PassThru -WindowStyle Hidden
$child.WaitForExit()
if($t.GetMethod('ExitDetail',$flags).Invoke($null,@($child.PSObject.BaseObject)) -notmatch '0x00000025'){throw 'exit code'}
$t.GetField('watched',$flags).SetValue($null,$child.PSObject.BaseObject)
$t.GetField('watchedBat',$flags).SetValue($null,'general.bat')
$t.GetField('watchedStart',$flags).SetValue($null,[long]13)
$saved.activeSince=13
$saved.activeBat='general.bat'
$t.GetField('monitoringNetwork',$flags).SetValue($null,$true)
$t.GetMethod('LostEngine',$flags).Invoke($null,@())
if($t.GetField('recoveryBat',$flags).GetValue($null) -ne 'general.bat'){throw 'unexpected exit not detected'}
if($t.GetField('monitoringNetwork',$flags).GetValue($null)){throw 'stale monitoring'}
$t.GetField('recoveryBat',$flags).SetValue($null,$null)
$err=[Net.WebException]::new('private-value',[Net.WebExceptionStatus]::NameResolutionFailure)
$why=$t.GetMethod('NetworkError',$flags).Invoke($null,@($err))
if($why -notmatch 'DNS' -or $why.Contains('private-value')){throw 'DNS diagnosis'}
'Recovery rules, process exit and DNS passed'
$t.GetMethod('EndMonitoring',$flags).Invoke($null,@())
if($t.GetField('offline',$flags).GetValue($null)){throw 'Stale connection status'}
'Network transitions passed'
$w.Close()
