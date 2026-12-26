[CmdletBinding()]
param(
    [string]$OutputPath = (Join-Path ([IO.Path]::GetTempPath()) ('PhoneStyleFolders-DesktopPlan-' + [Guid]::NewGuid().ToString('N').Substring(0,8) + '.json')),
    [string[]]$Categories = @('AI','游戏','影音创作','网络网盘','通讯办公','系统与开发工具')
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($PSScriptRoot).TrimEnd('\')
$output = [IO.Path]::GetFullPath($OutputPath)
if ($output.StartsWith($root + '\',[StringComparison]::OrdinalIgnoreCase) -or $output -eq $root) { throw '桌面清单可能包含个人信息，请将预览计划保存到仓库外。' }
if (Test-Path -LiteralPath $output) { throw '计划文件已存在，未覆盖。' }
function Suggest-Group([string]$name) {
    switch -Regex ($name) {
        '(?i)\bAI\b|人工智能|智能助手|chatbot|copilot|agent' { return 'AI' }
        '(?i)游戏|game|电竞|gaming' { return '游戏' }
        '(?i)剪辑|音乐|视频|摄影|画图|图像|直播|audio|video|photo|editor' { return '影音创作' }
        '(?i)网盘|云盘|下载|浏览器|cloud|drive|browser|transfer' { return '网络网盘' }
        '(?i)文档|办公|通讯|会议|邮件|office|mail|meeting|document' { return '通讯办公' }
        '(?i)驱动|工具|开发|安全|terminal|developer|tool|utility|system|driver' { return '系统与开发工具' }
        default { return '' }
    }
}
$desk = @([Environment]::GetFolderPath('DesktopDirectory'),[Environment]::GetFolderPath('CommonDesktopDirectory')) | Select-Object -Unique
$items = @(
    foreach ($directory in $desk) {
        if (!(Test-Path -LiteralPath $directory -PathType Container)) { continue }
        foreach ($f in Get-ChildItem -LiteralPath $directory -File -Force |
            Where-Object { $_.Extension -in '.lnk','.url' -and !(($_.Attributes -band [IO.FileAttributes]::ReparsePoint)) }) {
            $guess = Suggest-Group $f.BaseName
            if ($guess -notin $Categories) { $guess = '' }
            [pscustomobject]@{
                Name = $f.Name; Source = $f.FullName; Sha256 = (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash
                SuggestedGroup = $guess; Action = 'Keep'; Group = ''
            }
        }
    }
)
$plan = [ordered]@{
    SchemaVersion = 1; CreatedUtc = [DateTime]::UtcNow.ToString('o')
    Categories = @($Categories); Items = @($items)
}
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($output)) | Out-Null
[IO.File]::WriteAllText($output, ($plan | ConvertTo-Json -Depth 6), [Text.UTF8Encoding]::new($true))
$items | Select-Object Name,SuggestedGroup,Action,Group | Format-Table -AutoSize
Write-Host "仅预览，实际快捷方式未移动。计划：$output"
Write-Host "请根据用户确认的分类修改 Action 为 Move、Group 为分类名称。其余 Keep。计划含个人文件路径，禁止提交到 Git。"
