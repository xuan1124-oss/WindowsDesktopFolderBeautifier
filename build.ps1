[CmdletBinding()]
param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'build'))
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw '本项目需要 64 位 Windows。' }
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $csc -PathType Leaf)) { throw '未找到 64 位 .NET Framework C# 编译器。请在支持 .NET Framework 4.8 的 Windows 上构建。' }
$source = Join-Path $PSScriptRoot 'src'
$out = [IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($out) | Out-Null
if ((Get-Item -LiteralPath $out).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw '输出目录不得为重解析点。' }
$references = @('System','System.Core','System.Drawing','System.Windows.Forms','Microsoft.CSharp','System.Web.Extensions') |
    ForEach-Object { "/r:$framework\$_.dll" }
$references += @('PresentationCore','PresentationFramework','WindowsBase','UIAutomationTypes','UIAutomationProvider','UIAutomationClient') |
    ForEach-Object { "/r:$framework\WPF\$_.dll" }
$references += "/r:$framework\System.Xaml.dll"
foreach ($r in $references) { if (!(Test-Path -LiteralPath $r.Substring(3) -PathType Leaf)) { throw "缺少框架程序集: $r" } }
$common = @('/nologo','/target:winexe','/platform:x64','/optimize+',"/win32manifest:$source\app.manifest")
$runtime = @('Icons.cs','Panel.cs','Importer.cs','Transfer.cs','NativeLaunch.cs','FastPanel.cs') | ForEach-Object { Join-Path $source $_ }
& $csc @common /main:FastLauncher "/out:$out\AppLibrary.exe" @references @runtime
if ($LASTEXITCODE -ne 0) { throw "AppLibrary 编译失败 ($LASTEXITCODE)" }
& $csc @common "/out:$out\RestoreTransfers.exe" "/r:$framework\System.Windows.Forms.dll" "/r:$framework\System.Drawing.dll" (Join-Path $source 'Recovery.cs')
if ($LASTEXITCODE -ne 0) { throw "恢复工具编译失败 ($LASTEXITCODE)" }
Get-ChildItem -LiteralPath $out -File | Where-Object Name -in 'AppLibrary.exe','RestoreTransfers.exe' |
    Select-Object Name,Length,@{Name='SHA256';Expression={(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash}}
