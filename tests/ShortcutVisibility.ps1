[CmdletBinding()]
param([string]$BuildDirectory = (Join-Path $PSScriptRoot '..\build'))
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Use a separate process per build. No shortcut is executed or placed on the desktop.
$exe = (Resolve-Path -LiteralPath (Join-Path $BuildDirectory 'AppLibrary.exe')).Path
$load = [Reflection.Assembly]::LoadFile($exe).GetType('Library').GetMethod('Load')
$root = Join-Path ([IO.Path]::GetTempPath()) ('FolderVisibility-' + [Guid]::NewGuid().ToString('N'))
$apps = Join-Path $root 'Apps'
$target = Join-Path $root 'Example.exe'
$linkPath = Join-Path $apps 'Example.lnk'
function Assert-Entries([string]$Expected) {
    $entries = $load.Invoke($null, @([string]$apps))
    $actual = ($entries | ForEach-Object { $_.Name } | Sort-Object) -join ','
    if ($actual -ne $Expected) { throw "Expected [$Expected], found [$actual]" }
}

New-Item -ItemType Directory -Path $root | Out-Null
try {
    New-Item -ItemType Directory -Path $apps | Out-Null
    Set-Content -LiteralPath (Join-Path $root 'GroupName.txt') -Value 'Demo'
    Set-Content -LiteralPath (Join-Path $apps 'Web.url') -Encoding Ascii -Value @(
        '[InternetShortcut]', 'URL=https://example.org/'
    )
    [IO.File]::WriteAllBytes($target, [byte[]]@())
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut($linkPath)
    $link.TargetPath = $target
    $link.Save()
    $original = (Get-FileHash -LiteralPath $linkPath).Hash
    Assert-Entries 'Example,Web'
    Rename-Item -LiteralPath $target -NewName 'Example.off'
    Assert-Entries 'Web'
    Rename-Item -LiteralPath (Join-Path $root 'Example.off') -NewName 'Example.exe'
    Assert-Entries 'Example,Web'
    if ((Get-FileHash -LiteralPath $linkPath).Hash -ne $original) { throw 'Shortcut modified' }
    Write-Output 'Shortcut visibility and recovery passed.'
} finally {
    foreach ($file in @($linkPath, (Join-Path $apps 'Web.url'), $target,
        (Join-Path $root 'Example.off'), (Join-Path $root 'GroupName.txt'))) {
        if (Test-Path -LiteralPath $file -PathType Leaf) { Remove-Item -LiteralPath $file }
    }
    if (Test-Path -LiteralPath $apps) { [IO.Directory]::Delete($apps) }
    [IO.Directory]::Delete($root)
}
