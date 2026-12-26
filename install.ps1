[CmdletBinding(SupportsShouldProcess=$true)]
param(
    [string]$InstallRoot = (Join-Path $env:LOCALAPPDATA 'PhoneStyleDesktopFolders'),
    [string]$BuildDirectory = (Join-Path $PSScriptRoot 'build'),
    [string]$PlanPath = '',
    [string[]]$Categories = @('AI','游戏','影音创作','网络网盘','通讯办公','系统与开发工具'),
    [switch]$Apply,
    [switch]$CreateDesktopShortcuts,
    [switch]$Update
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw '仅支持 Windows。' }
$repo = [IO.Path]::GetFullPath($PSScriptRoot).TrimEnd('\')
$root = [IO.Path]::GetFullPath($InstallRoot).TrimEnd('\')
$desktop = [Environment]::GetFolderPath('DesktopDirectory')
$publicDesktop = [Environment]::GetFolderPath('CommonDesktopDirectory')
$desktops = @($desktop,$publicDesktop) | Select-Object -Unique
if ($root -notmatch '^[A-Za-z]:\\.' -or $root -eq $repo -or $root.StartsWith($repo+'\',[StringComparison]::OrdinalIgnoreCase)) { throw '选择仓库之外的独立本地安装目录。' }
foreach ($d in $desktops) { if ($root -eq $d -or $root.StartsWith($d+'\',[StringComparison]::OrdinalIgnoreCase)) { throw '安装目录不能放在桌面内部。' } }
function Hash-File([string]$p) { (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash }
function Assert-Plain([string]$p) {
    $q = [IO.Path]::GetFullPath($p)
    while ($q) {
        if (Test-Path -LiteralPath $q) {
            if ((Get-Item -LiteralPath $q -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "拒绝重解析点: $q" }
        }
        $next = Split-Path -Parent $q
        if (!$next -or $next -eq $q) { break }; $q = $next
    }
}
function Assert-Category([string]$name) {
    if ([string]::IsNullOrWhiteSpace($name) -or $name -ne $name.Trim() -or $name.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0 -or
        $name -match '[\. ]$|^(?i:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\..*)?$' -or $name -in @('.','..')) { throw "无效分类名: $name" }
}
function Verify-Build {
    foreach ($n in 'AppLibrary.exe','RestoreTransfers.exe') {
        if (!(Test-Path -LiteralPath (Join-Path $BuildDirectory $n) -PathType Leaf)) { throw '先运行 build.ps1，再执行安装。' }
    }
}
function Run-Launcher([string]$exe,[string[]]$arguments) {
    $quoted = @($arguments | ForEach-Object { if ($_ -match '"') { throw '参数不能包含引号。' }; '"' + $_ + '"' })
    $p = Start-Process -FilePath $exe -ArgumentList ($quoted -join ' ') -Wait -PassThru -WindowStyle Hidden
    return $p.ExitCode
}
function Ensure-Closed {
    $live = @(Get-Process -Name AppLibrary,RestoreTransfers -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase) })
    if ($live.Count) { throw '请关闭所有本安装目录中的分类窗口及恢复工具后再继续。' }
}
Assert-Plain $root
$manifest = Join-Path $root 'InstallManifest.json'
if ($Update) {
    if (!(Test-Path -LiteralPath $manifest -PathType Leaf)) { throw '该目录不是已记录的安装；不会覆盖未知软件。' }
    $old = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
    if ($old.SchemaVersion -ne 1 -or $old.InstallRoot -ne $root) { throw '安装记录不匹配。' }
    Write-Host "预览更新：$root；只替换程序，不移动链接、数据或桌面入口。"
    if (!$Apply -or !$PSCmdlet.ShouldProcess($root,'备份并更新程序')) { return }
    Verify-Build; Ensure-Closed
    $backup = Join-Path $root ('UpdatesBackup\' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8))
    [IO.Directory]::CreateDirectory($backup) | Out-Null
    $jobs = @([pscustomobject]@{Target=(Join-Path $root 'RestoreTransfers.exe');New=(Join-Path $BuildDirectory 'RestoreTransfers.exe');Name='RestoreTransfers.exe'})
    foreach ($g in @($old.Categories)) {
        Assert-Category $g
        $target = Join-Path $root "Groups\$g\AppLibrary.exe"
        $jobs += [pscustomobject]@{Target=$target;New=(Join-Path $BuildDirectory 'AppLibrary.exe');Name=("$g-AppLibrary.exe")}
    }
    $done = @()
    try {
        foreach ($j in $jobs) {
            if (!(Test-Path -LiteralPath $j.Target -PathType Leaf)) { throw "缺少现有程序: $($j.Target)" }
            Assert-Plain $j.Target
            $prior = Join-Path $backup $j.Name; [IO.File]::Copy($j.Target,$prior,$false)
            if ((Hash-File $prior) -ne (Hash-File $j.Target)) { throw '旧程序备份校验失败。' }
            $tmp = $j.Target + '.new-' + [Guid]::NewGuid().ToString('N')
            [IO.File]::Copy($j.New,$tmp,$false)
            [IO.File]::Replace($tmp,$j.Target,($prior+'.original'))
            $done += [pscustomobject]@{Target=$j.Target;Prior=$prior;NewHash=(Hash-File $j.New)}
            if ((Hash-File $j.Target) -ne (Hash-File $j.New)) { throw '更新校验失败。' }
        }
    } catch {
        foreach ($j in $done) { if ((Hash-File $j.Target) -eq $j.NewHash) { [IO.File]::Copy($j.Prior,$j.Target,$true) } }
        throw
    }
    Write-Host "更新成功，数据、快捷方式、历史备份均未改变。旧程序：$backup"; return
}
if ((Test-Path -LiteralPath $root -PathType Container) -and @(Get-ChildItem -LiteralPath $root -Force).Count) { throw '安装目录非空；请选独立空目录，或使用 -Update。' }
$plan = $null; $selected = @()
if ($PlanPath) {
    $path = [IO.Path]::GetFullPath($PlanPath)
    if ($path.StartsWith($repo+'\',[StringComparison]::OrdinalIgnoreCase)) { throw '实际桌面计划不要保存在仓库内。' }
    $plan = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
    if ($plan.SchemaVersion -ne 1) { throw '计划格式不支持。' }
    $Categories = @($plan.Categories)
    foreach ($i in @($plan.Items)) {
        if ($i.Action -notin 'Move','Keep') { throw '只允许 Move 或 Keep。' }
        if ($i.Action -eq 'Move') { $selected += $i }
    }
}
if ($Categories.Count -lt 1 -or $Categories.Count -gt 12 -or @($Categories | ForEach-Object {$_.ToUpperInvariant()} | Select-Object -Unique).Count -ne $Categories.Count) { throw '分类数量应为1–12个且名称唯一。' }
foreach ($g in $Categories) { Assert-Category $g }
foreach ($d in $desktops) {
    if (!(Test-Path -LiteralPath $d -PathType Container)) { throw "桌面路径不可用: $d" }
    if ($CreateDesktopShortcuts) {
        foreach ($g in $Categories) { foreach ($n in @($g,($g+'.lnk'),($g+'.url'))) { if (Test-Path -LiteralPath (Join-Path $d $n)) { throw "桌面已有同名项目: $g（不会覆盖）" } } }
    }
}
$records = @();$seenSources = @{};$seenDest = @{};$index = 0
foreach ($i in $selected) {
    $p = [IO.Path]::GetFullPath([string]$i.Source);$name=[IO.Path]::GetFileName($p);$group=[string]$i.Group
    if ($p -ne $i.Source -or [IO.Path]::GetDirectoryName($p) -notin $desktops -or [IO.Path]::GetExtension($p) -notin '.lnk','.url' -or $name -ne $i.Name) { throw '计划只能移动当前用户/公共桌面中的直接 .lnk/.url。' }
    if ($group -notin $Categories) { throw "未确认有效分类: $name" }
    if ($seenSources.ContainsKey($p)) { throw '计划包含重复源。' };$seenSources[$p]=$true
    if (!(Test-Path -LiteralPath $p -PathType Leaf)) { throw "源文件不存在: $name" }
    Assert-Plain $p
    $hash=Hash-File $p;if ($hash -ne $i.Sha256) { throw "源文件在预览后改变: $name" }
    $dest=Join-Path $root "Groups\$group\Apps\$name"
    if ($seenDest.ContainsKey($dest)) { throw "目标分类有同名冲突: $name" };$seenDest[$dest]=$true
    $index++;$saved=Join-Path $root ("SetupBackup\OriginalShortcuts\"+$index.ToString('D4')+"\"+$name)
    $records += [pscustomobject]@{Name=$name;Source=$p;Group=$group;Destination=$dest;Backup=$saved;Sha256=$hash}
}
Write-Host "安装预览：$root"
Write-Host ("分类：{0}；经确认 Move 的快捷方式：{1}；其余桌面项目均保留。" -f ($Categories -join '、'),$records.Count)
$records | Select-Object Name,Group | Format-Table -AutoSize
if ($CreateDesktopShortcuts) { Write-Host "将创建 $($Categories.Count) 个个人桌面分类入口。" }
if (!$Apply -or !$PSCmdlet.ShouldProcess($root,'创建独立程序、备份并按确认计划移入快捷方式')) { Write-Host '仅预览，未改变任何文件。审核计划后显式添加 -Apply。'; return }
Verify-Build
foreach ($r in $records) { if ((Run-Launcher (Join-Path $BuildDirectory 'AppLibrary.exe') @('--validate-link',$r.Source)) -ne 0) { throw "快捷方式目标不可验证，安装未开始: $($r.Name)" } }
[IO.Directory]::CreateDirectory($root) | Out-Null
$setup = Join-Path $root 'SetupBackup';[IO.Directory]::CreateDirectory($setup)|Out-Null
$backupManifest = Join-Path $setup 'OriginalShortcuts.json'
[IO.File]::WriteAllText($backupManifest,(ConvertTo-Json -InputObject @($records) -Depth 6),[Text.UTF8Encoding]::new($true))
foreach ($r in $records) {
    if ((Hash-File $r.Source) -ne $r.Sha256) { throw '开始备份前源文件改变。' }
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($r.Backup))|Out-Null
    [IO.File]::Copy($r.Source,$r.Backup,$false)
    if ((Hash-File $r.Backup) -ne $r.Sha256) { throw '原件备份未通过哈希校验，不进行移动。' }
}
$launchers=@()
try {
    [IO.File]::Copy((Join-Path $BuildDirectory 'RestoreTransfers.exe'),(Join-Path $root 'RestoreTransfers.exe'),$false)
    foreach ($g in $Categories) {
        $groupHome=Join-Path $root "Groups\$g";[IO.Directory]::CreateDirectory((Join-Path $groupHome 'Apps'))|Out-Null
        [IO.File]::Copy((Join-Path $BuildDirectory 'AppLibrary.exe'),(Join-Path $groupHome 'AppLibrary.exe'),$false)
        [IO.File]::WriteAllText((Join-Path $groupHome 'GroupName.txt'),$g,[Text.UTF8Encoding]::new($true))
        $order=@($records | Where-Object Group -eq $g | ForEach-Object {[IO.Path]::GetFileNameWithoutExtension($_.Name)})
        [IO.File]::WriteAllLines((Join-Path $groupHome 'SortOrder.txt'),[string[]]$order,[Text.UTF8Encoding]::new($true))
    }
    foreach ($g in $Categories) {
        $groupHome=Join-Path $root "Groups\$g";$exe=Join-Path $groupHome 'AppLibrary.exe';$list=@($records | Where-Object Group -eq $g)
        for ($offset=0;$offset -lt $list.Count;$offset+=12) {
            $chunk=@($list | Select-Object -Skip $offset -First 12)
            foreach ($r in $chunk) {if ((Hash-File $r.Source) -ne $r.Sha256 -or (Test-Path -LiteralPath $r.Destination)) {throw '移入前文件状态变化。'}}
            if ((Run-Launcher $exe @($chunk | ForEach-Object Source)) -ne 0) { throw "分类移入不完整: $g" }
            foreach ($r in $chunk) {if ((Test-Path -LiteralPath $r.Source) -or !(Test-Path -LiteralPath $r.Destination) -or (Hash-File $r.Destination) -ne $r.Sha256) {throw "移入未验证: $($r.Name)"}}
        }
        if ((Run-Launcher $exe @('--refresh-icons')) -ne 0 -or !(Test-Path -LiteralPath (Join-Path $groupHome 'Library.ico'))) { throw "折叠图标生成失败: $g" }
    }
    if ($CreateDesktopShortcuts) {
        $linkStage=Join-Path $setup 'LauncherStage';[IO.Directory]::CreateDirectory($linkStage)|Out-Null
        $ws=New-Object -ComObject WScript.Shell
        foreach ($g in $Categories) {
            $groupHome=Join-Path $root "Groups\$g";$final=Join-Path $desktop ($g+'.lnk')
            if ((Test-Path -LiteralPath $final) -or (Test-Path -LiteralPath (Join-Path $publicDesktop ($g+'.lnk')))) { throw "桌面入口冲突: $g" }
            $temp=Join-Path $linkStage ($g+'.lnk');$link=$ws.CreateShortcut($temp)
            $link.TargetPath=Join-Path $groupHome 'AppLibrary.exe';$link.WorkingDirectory=$groupHome;$link.IconLocation=(Join-Path $groupHome 'Library.ico')+',0';$link.Description=$g;$link.Save()
            $sha=Hash-File $temp;[IO.File]::Move($temp,$final);$launchers += [pscustomobject]@{Path=$final;Sha256=$sha}
            if ((Hash-File $final) -ne $sha) {throw '桌面入口校验失败。'}
        }
    }
    $install=[ordered]@{SchemaVersion=1;InstallRoot=$root;Categories=@($Categories);OriginalBackupManifest=$backupManifest;DesktopLaunchers=@($launchers)}
    [IO.File]::WriteAllText($manifest,($install|ConvertTo-Json -Depth 8),[Text.UTF8Encoding]::new($true))
    Write-Host "安装完成。原始备份保留：$setup；可用 RestoreTransfers.exe 恢复已移入/移出的快捷方式。"
} catch {
    Write-Warning "安装未全部完成，开始安全回退。原始备份不会删除。"
    foreach ($l in $launchers) {
        if ((Test-Path -LiteralPath $l.Path -PathType Leaf) -and (Hash-File $l.Path) -eq $l.Sha256) {
            $t=Join-Path $setup ('回退入口-'+[IO.Path]::GetFileName($l.Path));if (!(Test-Path -LiteralPath $t)) {[IO.File]::Move($l.Path,$t)}
        }
    }
    foreach ($r in $records) {
        try {
            if (!(Test-Path -LiteralPath $r.Source) -and (Test-Path -LiteralPath $r.Backup -PathType Leaf) -and (Hash-File $r.Backup) -eq $r.Sha256) { [IO.File]::Copy($r.Backup,$r.Source,$false) }
            if ((Test-Path -LiteralPath $r.Source -PathType Leaf) -and (Hash-File $r.Source) -eq $r.Sha256 -and
                (Test-Path -LiteralPath $r.Destination -PathType Leaf) -and (Hash-File $r.Destination) -eq $r.Sha256) {
                $park=Join-Path (Split-Path -Parent $r.Backup) ('回退副本-'+$r.Name)
                if (!(Test-Path -LiteralPath $park)) { [IO.File]::Move($r.Destination,$park) }
            }
        } catch { Write-Warning "未覆盖冲突原件: $($r.Name)。可从备份恢复。" }
    }
    throw
}
