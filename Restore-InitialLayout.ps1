[CmdletBinding(SupportsShouldProcess=$true)]
param(
    [string]$InstallRoot = (Join-Path $env:LOCALAPPDATA 'PhoneStyleDesktopFolders'),
    [switch]$Apply,
    [switch]$RemoveDesktopLaunchers,
    [switch]$RestoreFromBackupIfMissing
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath($InstallRoot).TrimEnd('\')
$manifest=Join-Path $root 'InstallManifest.json'
if (!(Test-Path -LiteralPath $manifest -PathType Leaf)) { throw '找不到本项目的安装记录，不会改动文件。' }
$install=Get-Content -LiteralPath $manifest -Raw|ConvertFrom-Json
if ($install.SchemaVersion -ne 1 -or $install.InstallRoot -ne $root) { throw '安装记录路径不匹配。' }
$backupPath=Join-Path $root 'SetupBackup\OriginalShortcuts.json'
if ($install.OriginalBackupManifest -ne $backupPath -or !(Test-Path -LiteralPath $backupPath -PathType Leaf)) { throw '首次整理备份记录不匹配。' }
$desktop=[Environment]::GetFolderPath('DesktopDirectory');$public=[Environment]::GetFolderPath('CommonDesktopDirectory')
function Sha([string]$p){(Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash}
function Plain([string]$p){$q=[IO.Path]::GetFullPath($p);while($q){if((Test-Path -LiteralPath $q) -and ((Get-Item -LiteralPath $q -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "拒绝重解析点 $q"};$n=Split-Path -Parent $q;if(!$n -or $n -eq $q){break};$q=$n}}
Plain $root
$records=@(Get-Content -LiteralPath $backupPath -Raw|ConvertFrom-Json)
$plan=@()
foreach($r in $records){
    if(!$r){continue}
    $name=[IO.Path]::GetFileName($r.Source);$dir=[IO.Path]::GetDirectoryName($r.Source)
    if($r.Source -ne [IO.Path]::GetFullPath($r.Source) -or $dir -notin @($desktop,$public) -or $name -ne $r.Name -or [IO.Path]::GetExtension($name) -notin '.lnk','.url' -or
       !([IO.Path]::GetFullPath($r.Backup).StartsWith((Join-Path $root 'SetupBackup\OriginalShortcuts')+'\',[StringComparison]::OrdinalIgnoreCase))){throw '备份记录不属于允许范围。'}
    Plain $r.Backup
    if(!(Test-Path -LiteralPath $r.Backup -PathType Leaf) -or (Sha $r.Backup) -ne $r.Sha256){throw "原始备份不可验证: $name"}
    $current=$null;$state='Ready'
    if(Test-Path -LiteralPath $r.Source){
        if((Test-Path -LiteralPath $r.Source -PathType Leaf) -and (Sha $r.Source) -eq $r.Sha256){$state='AlreadyRestored'}else{$state='Conflict'}
    }else{
        $matches=@(foreach($g in Get-ChildItem -LiteralPath (Join-Path $root 'Groups') -Directory -Force){$p=Join-Path $g.FullName "Apps\$name";if(Test-Path -LiteralPath $p -PathType Leaf){Plain $p;if((Sha $p) -eq $r.Sha256){$p}}})
        if($matches.Count -eq 1){$current=$matches[0]}elseif($matches.Count -gt 1){$state='Ambiguous'}elseif(!$RestoreFromBackupIfMissing){$state='MissingCurrent'}else{$state='RestoreBackup'}
    }
    $plan += [pscustomobject]@{Name=$name;Source=$r.Source;Backup=$r.Backup;Hash=$r.Sha256;Current=$current;State=$state}
}
$plan|Select-Object Name,State|Format-Table -AutoSize
if($RemoveDesktopLaunchers){Write-Host '预览：仅移走安装时生成且哈希仍匹配的桌面分类入口；程序及分类数据保留。'}
if(!$Apply -or !$PSCmdlet.ShouldProcess($root,'从经过验证的首次整理备份恢复快捷方式')){Write-Host '仅预览，未改变文件。';return}
if(@($plan|Where-Object State -in 'Conflict','Ambiguous','MissingCurrent').Count){throw '存在冲突/不确定项目，未开始恢复。请审阅，若确实希望恢复目前缺失的原快捷方式，可显式添加 -RestoreFromBackupIfMissing。'}
if(@(Get-Process AppLibrary,RestoreTransfers -ErrorAction SilentlyContinue|Where-Object {$_.Path -and $_.Path.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)}).Count){throw '请关闭所有分类窗口及恢复工具。'}
$park=Join-Path $root ('SetupBackup\RestoredLayout-'+(Get-Date -Format yyyyMMdd-HHmmss)+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
[IO.Directory]::CreateDirectory($park)|Out-Null
$i=0
foreach($r in $plan){
    if($r.State -eq 'AlreadyRestored'){continue};$i++
    if(Test-Path -LiteralPath $r.Source){throw '原桌面位置发生变化，不覆盖。'}
    if((Sha $r.Backup) -ne $r.Hash){throw '备份文件已变化。'}
    if($r.Current -and (!(Test-Path -LiteralPath $r.Current) -or (Sha $r.Current) -ne $r.Hash)){throw '分类内文件已变化。'}
    [IO.File]::Copy($r.Backup,$r.Source,$false)
    if((Sha $r.Source) -ne $r.Hash){throw '桌面恢复文件校验失败。'}
    if($r.Current){[IO.File]::Move($r.Current,(Join-Path $park ($i.ToString('D4')+'-'+$r.Name)))}
}
if($RemoveDesktopLaunchers){
    foreach($l in @($install.DesktopLaunchers)){
        if(!$l){continue}
        if([IO.Path]::GetDirectoryName($l.Path) -ne $desktop -or [IO.Path]::GetExtension($l.Path) -ne '.lnk'){throw '入口记录不匹配。'}
        if(Test-Path -LiteralPath $l.Path){
            if((Sha $l.Path) -ne $l.Sha256){Write-Warning "入口已改动，保留: $($l.Path)";continue}
            [IO.File]::Move($l.Path,(Join-Path $park ('分类入口-'+[IO.Path]::GetFileName($l.Path))))
        }
    }
}
foreach($g in @($install.Categories)){
    if([string]::IsNullOrWhiteSpace($g) -or $g.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0 -or $g -in '.','..'){continue}
    $exe=Join-Path $root "Groups\$g\AppLibrary.exe"
    if(Test-Path -LiteralPath $exe -PathType Leaf){$p=Start-Process -FilePath $exe -ArgumentList '--refresh-icons' -Wait -PassThru -WindowStyle Hidden;if($p.ExitCode){Write-Warning "暂未更新分类图标: $g"}}
}
Write-Host "首次整理的快捷方式已恢复或此前已还原。原始备份仍保留，回收的分类副本：$park"
