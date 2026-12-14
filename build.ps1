# Builds ControlCenter.exe with the C# compiler that ships with Windows.
#   -Apps     folder holding the four repos: btchat, btpush, vodos-offline, pulse
#   -Node     a signed node.exe of the version in NODE_VERSION (bundled into the full exe)
#   -Version  full version; default is VERSION + ".0"
# Output: ControlCenter.exe (full) and ControlCenter-update-node<ver>.exe (same, without Node)
param([Parameter(Mandatory = $true)][string]$Apps, [string]$Node = "$env:ProgramFiles\nodejs\node.exe", [string]$Version = '')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$Apps = (Resolve-Path $Apps).Path
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$tmp = Join-Path $root 'build'
if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp }
New-Item -ItemType Directory -Force $tmp | Out-Null
if (-not $Version) { $Version = (Get-Content (Join-Path $root 'VERSION') -TotalCount 1).Trim() + '.0' }
if ($Version -notmatch '^\d+\.\d+(\.\d+)?$') { throw "Bad version: $Version" }
$nodeVer = (Get-Content (Join-Path $root 'NODE_VERSION') -TotalCount 1).Trim()
$utf8 = New-Object Text.UTF8Encoding $true
Add-Type -AssemblyName System.Drawing, System.IO.Compression, System.IO.Compression.FileSystem

# BTChat and BTPush engines: their own source, unchanged except for what cannot live in a shared program
function Import-Source($from, $name) {
  $t = [IO.File]::ReadAllText($from)
  $t = [regex]::Replace($t, '(?m)^\[assembly:.*$', '')
  if ($name -eq 'BTChat.cs') {
    # A closed queue makes late callers throw, which would take down the whole program.
    # An empty job wakes the worker instead, and it leaves because running is false.
    if (([regex]::Matches($t, 'jobs\.CompleteAdding\(\);')).Count -ne 1) { throw 'BTChat.cs: Stop() changed, check jobs.CompleteAdding' }
    $t = $t.Replace('jobs.CompleteAdding();', 'jobs.Add(() => { });')
  }
  [IO.File]::WriteAllText("$tmp\$name", $t, $utf8)
}
Import-Source "$Apps\btchat\pc\BTChat.cs" 'BTChat.cs'
Import-Source "$Apps\btpush\pc\Pushim.cs" 'Pushim.cs'

# VODOS and Pulse engines
function Add-File($zip, $file, $name) {
  if (-not (Test-Path -LiteralPath $file)) { throw "missing $file" }
  [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file, $name, 'Optimal')
}
$z = [IO.Compression.ZipFile]::Open("$tmp\engines.zip", 'Create')
Add-File $z "$root\src\host\host.cjs" 'host.cjs'
foreach ($f in 'sync.mjs', 'mtp.ps1', 'status.html', 'logo.gif') { Add-File $z "$Apps\vodos-offline\pc\$f" "vodos/$f" }
Add-File $z "$Apps\pulse\bridge\agent.js" 'pulse/agent.js'
foreach ($d in 'lib', 'ps') { foreach ($f in Get-ChildItem "$Apps\pulse\bridge\$d" -File) { Add-File $z $f.FullName "pulse/$d/$($f.Name)" } }
$z.Dispose()

# Node: only if signed and exactly the expected version
$sig = Get-AuthenticodeSignature $Node
if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'OpenJS Foundation') { throw "node.exe is not properly signed: $($sig.Status)" }
$have = (& $Node -v).TrimStart('v')
if ($have -ne $nodeVer) { throw "node $have, expected $nodeVer" }
$z = [IO.Compression.ZipFile]::Open("$tmp\node.zip", 'Create')
Add-File $z $Node 'node.exe'
Add-File $z "$Apps\vodos-offline\pc\setup\node-license.txt" 'node-license.txt'
$z.Dispose()

# Fonts go into the WPF resource container, so pack:// can find them
$g = Join-Path $tmp 'ControlCenter.g.resources'
$w = New-Object System.Resources.ResourceWriter $g
foreach ($f in 'Rubik-Regular.ttf', 'Rubik-Bold.ttf') {
  $w.AddResource("fonts/$($f.ToLower())", (New-Object IO.MemoryStream (, [IO.File]::ReadAllBytes("$root\fonts\$f"))))
}
$w.Close()

$info = Join-Path $tmp 'Version.cs'
$a = foreach ($x in "AssemblyVersion(`"$Version`")", "AssemblyFileVersion(`"$Version`")", 'AssemblyTitle("Control Center")', 'AssemblyProduct("Control Center")', 'AssemblyCompany("Xnet2")') { "[assembly: System.Reflection.$x]" }
[IO.File]::WriteAllText($info, ($a -join "`n"), $utf8)

function Invoke-Csc($out, $extra) {
  $a = @('/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/codepage:65001', '/utf8output', '/main:ControlCenter.Program', "/out:$out",
    "/win32icon:$root\app.ico", "/win32manifest:$root\src\app.manifest",
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Management.dll', '/r:System.Xml.dll',
    '/r:System.IO.Compression.dll', "/r:$fw\System.Web.Extensions.dll", "/r:$fw\System.Xaml.dll", "/r:$fw\WPF\PresentationCore.dll",
    "/r:$fw\WPF\PresentationFramework.dll", "/r:$fw\WPF\WindowsBase.dll", "/r:$fw\WPF\UIAutomationTypes.dll",
    "/resource:$g,ControlCenter.g.resources", "/resource:$root\src\Main.xaml,Main.xaml", "/resource:$root\services.json,services.json",
    "/resource:$root\NODE_VERSION,NODE_VERSION", "/resource:$root\app.ico,app.ico", "/resource:$root\app.png,app.png", "/resource:$tmp\engines.zip,engines.zip")
  foreach ($i in Get-ChildItem "$root\icons" -Filter *.png) { $a += "/resource:$($i.FullName),icons/$($i.Name)" }
  & "$fw\csc.exe" ($a + $extra) $info (Get-ChildItem "$root\src\*.cs").FullName "$tmp\BTChat.cs" "$tmp\Pushim.cs" | Where-Object { $_ -notmatch 'warning CS' }
  if ($LASTEXITCODE) { throw 'csc failed' }
}
Get-ChildItem $root -Filter 'ControlCenter*.exe' | Remove-Item -Force
Invoke-Csc "$root\ControlCenter.exe" @("/resource:$tmp\node.zip,node.zip")
Invoke-Csc "$root\ControlCenter-update-node$nodeVer.exe" @()

# services.json is compiled in, so check the built program can read it
$chk = Start-Process "$root\ControlCenter.exe" -ArgumentList '/check', "`"$tmp\check.txt`"" -Wait -PassThru
if ($chk.ExitCode) { throw "services.json: $([IO.File]::ReadAllText("$tmp\check.txt"))" }
Get-ChildItem $root -Filter 'ControlCenter*.exe' | ForEach-Object { "$($_.Name)  $Version  $([math]::Round($_.Length / 1MB, 1))MB" }
