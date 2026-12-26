# Builds dist\FragTunes.exe with the C# compiler that ships with Windows. Nothing to install.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$winmd = "$env:WINDIR\System32\WinMetadata"
$null = New-Item -ItemType Directory -Force "$root\dist"

$arguments = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/warn:4',
    '/nowarn:1701,1702',
    "/out:$root\dist\FragTunes.exe",
    "/win32icon:$root\assets\icon.ico",
    "/resource:$root\assets\icon.ico,icon.ico",
    "/resource:$root\ui\Stage.xaml,Stage.xaml",
    "/resource:$root\ui\SettingsWindow.xaml,SettingsWindow.xaml"
)
foreach ($style in Get-ChildItem "$root\ui\styles\*.xaml") {
    $arguments += "/resource:$($style.FullName),style.$($style.Name)"
}
foreach ($r in 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll',
    'System.Xaml.dll', 'WPF\WindowsBase.dll', 'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll',
    'System.Runtime.dll', 'System.Threading.Tasks.dll', 'System.Runtime.InteropServices.WindowsRuntime.dll') {
    $arguments += "/reference:$fw\$r"
}
foreach ($m in 'Windows.Foundation', 'Windows.Media', 'Windows.Storage') { $arguments += "/reference:$winmd\$m.winmd" }
$arguments += (Get-ChildItem "$root\src\*.cs").FullName

& "$fw\csc.exe" $arguments
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
Write-Host "Built $root\dist\FragTunes.exe"