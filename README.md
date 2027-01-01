# Windows 桌面文件夹美化（Windows Desktop Folder Beautifier）

一套 Windows 原生轻量桌面应用文件夹。使用 .NET Framework、WinForms、WPF 与 Windows Shell，不需要第三方框架、不改造 Explorer，不需要网络、开机自启或常驻服务。默认六类：**AI、游戏、影音创作、网络网盘、通讯办公、系统与开发工具**。分类可通过安装计划自定义。

本项目包含可直接重建的源码和安装工具，**不包含任何真实桌面清单、私人快捷方式、已安装应用图标、迁移备份、截图、编译产物或账号凭据**。所有真实链接与备份只应留在你的电脑。

## 体验

- 每个类别在桌面是独立的圆角复合图标。正常双击，附近展开圆润浅色浮窗；最多四列，较大分类可以分页。
- 空搜索框显示本分类；输入即搜索所有分类。结果显示所属分类，可直接启动或从真实所属分类拖出。搜索只建文本/路径索引，当前页才加载图标。
- Esc、右上角关闭、鼠标点窗外均收起并退出，点击应用后调用原本的 Windows 快捷方式并收起。打开另一分类时，旧分类自动退出，切换稳定后只有一个实例。
- 直接把桌面上的 .lnk 或 .url 拖到**关闭的分类图标**，即可归入分类。也可以从弹窗按住应用图标拖到桌面空白，完成反向移动。
- 支持普通程序、文件夹、网址、已安装的商店 / Shell 应用快捷方式。连接目标和原有启动参数不被改写。
- 不覆盖同名项目。输入不合法、拖出取消、非桌面落点或校验失败时不移走分类内的原件。

### 本次更新

- 普通双击由 `src/FastPanel.cs` 打开浮窗。面板从入口附近缩放淡入，收起时反向淡出。动画复用完整分辨率的画面，静止时按原尺寸显示。
- 后台按需加载当前页图标，翻页和搜索时释放离开页面的位图。已有图标缓存可直接使用，关闭后没有常驻进程。
- 标题和应用名称使用常规字重，按系统 DPI 计算字号并启用文字抗锯齿。
- 重新打开分类时，已确认本地固定磁盘目标缺失的快捷方式会从列表和搜索中隐藏。原链接保留，目标恢复后可再次显示。网址、网络路径及无法确认状态的链接保留显示。

## 1. 离线构建

需要 64 位 Windows 10/11 与该系统的 .NET Framework 4.x（推荐 4.8）。使用系统自带的 64 位 C# 编译器，无需 Visual Studio、NuGet 或额外下载。

在仓库根目录的 PowerShell 中：

    .\build.ps1

默认生成忽略版本控制的 build/AppLibrary.exe 和 build/RestoreTransfers.exe。也可以指定仓库之外的输出目录：

    .\build.ps1 -OutputDirectory (Join-Path $env:TEMP 'PhoneStyleFolders-Build')

## 2. 默认先预览，不动桌面

第一步生成**仅本机保留**的分类计划。脚本只枚举当前用户和公共桌面直接存放的 .lnk/.url，记录原始路径、SHA-256、名称和通用分类建议；不启动目标，不移动文件。

    $plan = Join-Path $env:TEMP ('PhoneStyleFolders-Plan-' + [Guid]::NewGuid().ToString('N') + '.json')
    .\New-DesktopPlan.ps1 -OutputPath $plan

建议不是授权。生成计划中的每个 Action 默认是 Keep。先让用户确认哪些保留桌面、哪些移动、各自目标分类，再由 AI 或用户编辑这份本地 JSON：对已批准移动的项目设 Action 为 Move、Group 为分类名称；其余保持 Keep。只修改这两个字段，勿改 Source / Sha256 等校验字段。

    .\install.ps1 -PlanPath $plan -CreateDesktopShortcuts

上述仍然是预览，不写入安装目录、不创建入口、不移动任何原快捷方式。只有用户确认完整映射之后，才执行：

    .\install.ps1 -PlanPath $plan -CreateDesktopShortcuts -Apply

也可以完全不整理现有桌面，先安装六个空类别：

    .\install.ps1 -CreateDesktopShortcuts
    .\install.ps1 -CreateDesktopShortcuts -Apply

默认安装到当前用户的 LocalAppData 下 PhoneStyleDesktopFolders 独立目录，可传入 -InstallRoot 指定仓库之外的空本地目录。不要选择系统目录、桌面本身、既有软件目录或重解析目录。无需管理员权限；若公共桌面某个链接没有移动权限，程序保留原件并安全回退，不会尝试绕过权限。

安装脚本在任何移动前先校验全部选中源、查重、备份原链接和摘要。成功的分类归入通过运行程序完成；脚本核实每个源移走、目标字节一致。若某一步失败，尽可能回退已完成项，保留完整备份与冲突原件。创建桌面分类入口需明确传入 -CreateDesktopShortcuts，遇到同名文件或文件夹不覆盖。

## 3. 安装目录与自定义

独立安装结构示意（由脚本本机生成，不在仓库内提交这些运行数据）：

    <安装根目录>/
      RestoreTransfers.exe
      InstallManifest.json
      SetupBackup/
      Groups/
        <分类名称>/
          AppLibrary.exe
          GroupName.txt
          SortOrder.txt
          Library.ico
          Apps/
          Icons/
          导入备份/
          拖出备份/

GroupName.txt 是显示名称；SortOrder.txt 可包含要优先显示的快捷方式名称（不带扩展名，每行一个）。后加入的项目仍能正常排序、分页和搜索。安装时首四格由程序使用本机 Shell 实际图标生成，空分类则是空白复合容器。不要从其他电脑复制含有私人快捷方式的 Apps、Icons 或备份目录。安装计划中的 Categories 可指定不同分类（1–12 个唯一合法文件名）；搜索索引按该安装根目录的实际分类目录动态识别。

## 4. 移入/移出与安全机制

直接拖入桌面分类入口时，Windows Shell 会把原快捷方式路径交给 AppLibrary。程序只接受当前用户/公共桌面直接存放的 .lnk、.url；验证格式、Windows Shell 目标（包括已安装的 AppUserModelID），先创建并校验备份，再校验分类副本，最后才归档桌面原件。没有复制或移动软件本体。

从分类拖出时，Windows 原生拖放交给 Explorer 的只是已经校验的临时链接副本。释放时确认落点属于 Windows 真实桌面视图，使用 Explorer 自身的图标格位置排除图标落点；仅允许个人桌面目标。只有 Explorer 返回成功、桌面准确名称的副本与分类原件 SHA-256 / 启动元数据一致，才归档分类原件。重名不覆盖，失败或取消保留原件。临时副本清除，真实源移动均有独立本机记录和已校验备份。

普通浮窗打开期间检测窗外点击并协调单实例，不吞掉普通窗口外点击、不注入 Explorer、不记录输入、不监听键盘文本；收起后退出进程。不会创建服务、计划任务、注册表自启动或长期缓存守护进程。

## 5. 恢复与更新

关闭分类窗口后，运行安装根目录 RestoreTransfers.exe，选择要撤回的“拖入”或“拖出”记录。工具核验归档和当前链接，原位置有冲突时不覆盖，成功则将原件恢复到准确位置。

首次整理的原桌面来源、原件备份、校验记录在 SetupBackup（不入仓库）。需要恢复首次整理布局时，先预览：

    .\Restore-InitialLayout.ps1 -InstallRoot '<安装根目录>'

确认后：

    .\Restore-InitialLayout.ps1 -InstallRoot '<安装根目录>' -Apply

如果还希望收起安装时生成的分类入口，可明确附加 -RemoveDesktopLaunchers。该操作只移走仍与安装记录哈希一致的分类入口，备份及分组数据保留。若某个原链接当前完全不在组中，默认拒绝盲目复原；在用户看清变化后，才可显式使用 -RestoreFromBackupIfMissing。

重新构建、关闭所有分类窗口及恢复工具后，可以预览更新：

    .\build.ps1
    .\install.ps1 -Update -InstallRoot '<安装根目录>'

确认后添加 -Apply。更新只逐项备份并替换程序，不移动快捷方式或覆盖分类数据，也不重建桌面布局。

## 6. 预期验收

默认构建后运行 `.\tests\ShortcutVisibility.ps1`。测试在临时目录模拟本地目标消失和恢复，检查网址仍可见、原链接字节未变，不触碰桌面。

详见 [AI-QUICKSTART.md](AI-QUICKSTART.md) 的完整验收清单。目标是使用独立本机程序、真实 Shell 拖放和快捷方式启动；不要为了更快而常驻或预载其他组位图。性能随机器、系统负载、杀毒软件、远控环境变化，目标点击到视觉反馈尽量低于 1 秒，弹窗关闭后实例数为零。实际用户交互仍需要在目标机器实测。

## 7. 仓库边界

源码和脚本用于复现项目。不要提交实际桌面计划、任何运行数据、截图、缓存、快捷方式、图标、备份、二进制、个人信息或密钥。请勿自行添加授权声明或发布未经批准的材料。项目级自动化规范见 [AGENTS.md](AGENTS.md)。
