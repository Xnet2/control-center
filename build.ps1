# Builds ControlCenter.exe with the C# compiler that ships with Windows. No downloads needed.
param([string]$Out = (Join-Path $PSScriptRoot 'ControlCenter.exe'))
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$tmp = Join-Path $root 'build'
New-Item -ItemType Directory -Force $tmp | Out-Null
$ver = (Get-Content (Join-Path $root 'VERSION') -TotalCount 1).Trim()
if ($ver -notmatch '^\d+\.\d+(\.\d+)?$') { throw "Bad VERSION: $ver" }

# Fonts go into the WPF resource container, so pack:// can find them
Add-Type -AssemblyName System.Drawing
$g = Join-Path $tmp 'ControlCenter.g.resources'
$w = New-Object System.Resources.ResourceWriter $g
foreach ($f in 'Rubik-Regular.ttf', 'Rubik-Bold.ttf') {
  $w.AddResource("fonts/$($f.ToLower())", (New-Object IO.MemoryStream (, [IO.File]::ReadAllBytes("$root\fonts\$f"))))
}
$w.Close()

$info = Join-Path $tmp 'Version.cs'
"[assembly: System.Reflection.AssemblyVersion(`"$ver`")]`n[assembly: System.Reflection.AssemblyFileVersion(`"$ver`")]`n[assembly: System.Reflection.AssemblyTitle(`"Control Center`")]`n[assembly: System.Reflection.AssemblyProduct(`"Control Center`")]" | Out-File $info -Encoding utf8

$a = @('/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/codepage:65001', "/out:$Out",
  "/win32icon:$root\app.ico", "/win32manifest:$root\src\app.manifest",
  '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Management.dll',
  "/r:$fw\System.Web.Extensions.dll", "/r:$fw\System.Xaml.dll", "/r:$fw\WPF\PresentationCore.dll", "/r:$fw\WPF\PresentationFramework.dll",
  "/r:$fw\WPF\WindowsBase.dll", "/r:$fw\WPF\UIAutomationTypes.dll",
  "/resource:$g,ControlCenter.g.resources", "/resource:$root\src\Main.xaml,Main.xaml", "/resource:$root\services.json,services.json",
  "/resource:$root\app.ico,app.ico", "/resource:$root\app.png,app.png")
foreach ($i in Get-ChildItem "$root\icons" -Filter *.png) { $a += "/resource:$($i.FullName),icons/$($i.Name)" }
& "$fw\csc.exe" $a $info "$root\src\Core.cs" "$root\src\App.cs"
if ($LASTEXITCODE) { throw 'csc failed' }

# The bundled services.json must be valid
$chk = Join-Path $tmp 'services.json'
Copy-Item "$root\services.json" $chk -Force
$p = Start-Process $Out -ArgumentList '/check', "`"$chk`"" -Wait -PassThru
if ($p.ExitCode) { throw "services.json: $(Get-Content "$chk.check" -Encoding UTF8)" }
"Built $ver, $((Get-Item $Out).Length) bytes"
