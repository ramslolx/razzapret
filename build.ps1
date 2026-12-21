$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
if (!(Test-Path ../zap.zip)) {
    Invoke-WebRequest https://github.com/Flowseal/zapret-discord-youtube/releases/download/2.0.0/zapret-discord-youtube-2.0.0.zip -OutFile ../zap.zip
}
if ((Get-FileHash ../zap.zip).Hash -ne 'd684dd566ff286a4c4fc5615e06455058859f01e98142e2853468a9509ac3d70') { throw 'Archive mismatch' }
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
& "$fx\csc.exe" /nologo /target:winexe /platform:x64 /win32manifest:app.manifest /resource:../zap.zip,zap /resource:ui.xaml,ui /resource:Flowseal-LICENSE.txt,license /r:Microsoft.VisualBasic.dll,System.IO.Compression.FileSystem.dll,System.IO.Compression.dll,System.Web.Extensions.dll /r:"$fx\WPF\PresentationFramework.dll" /r:"$fx\WPF\PresentationCore.dll" /r:"$fx\WPF\WindowsBase.dll" /r:System.Xaml.dll /out:../RazZapret.exe App.cs
if ($LASTEXITCODE) {throw 'Build failed'}


