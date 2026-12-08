# VS Code 便携版安装器 + 更新器

[![build](https://github.com/Be-QF/VSCodeUpdater/actions/workflows/build.yml/badge.svg)](https://github.com/Be-QF/VSCodeUpdater/actions/workflows/build.yml)
[![release](https://img.shields.io/github/v/release/Be-QF/VSCodeUpdater?color=blue)](https://github.com/Be-QF/VSCodeUpdater/releases/latest)
[![license](https://img.shields.io/github/license/Be-QF/VSCodeUpdater)](LICENSE)
[![platform](https://img.shields.io/badge/platform-Windows%2010%2F11-lightgrey)](https://github.com/Be-QF/VSCodeUpdater)

> 下载：到 [Releases](https://github.com/Be-QF/VSCodeUpdater/releases/latest) 拿 `VSCodeUpdater.exe`（约 150 KB，免安装、无运行时依赖），
> 也可以直接取仓库里的 [bin/VSCodeUpdater.exe](bin/VSCodeUpdater.exe)。

一个 Windows 小工具：**能一键装好 VS Code，也能常驻后台自动更新**，更新时完整保留 `data` 目录
（便携版的用户设置、扩展、缓存都在里面）。

- **安装**：选个空目录（或还不存在的目录），一键下载官方包装好；自动创建 `data` 目录、桌面快捷方式
- 打开后常驻系统托盘，**关掉窗口也不退出**，继续在后台定时检查
- 有新版自动弹窗（15 秒倒计时），倒计时结束自动下载并替换，`data` 一个字节都不动
- 也支持手动：主界面里「检查更新」→「开始更新」
- 只从官方接口 `update.code.visualstudio.com` 下载，带 SHA256 / 文件大小校验
- **可以接 Gopeed**：把下载交给本机的 Gopeed（API 令牌、进度同步、失败自动回退）
- 更新时先把旧程序文件移到 `<目录>.backup-<旧版本>-<时间>`，写完校验版本，失败自动回滚
- 支持 稳定版 / 预览版、x64 / arm64；不需要安装任何运行时（只用系统自带的 .NET Framework 4.8）
- 一个 exe，双击即用；附带命令行模式和开机自启

## 全新安装

1. 双击 `bin\VSCodeUpdater.exe`
2. 在「VS Code 安装目录」里填一个想装到的位置，例如 `D:\Tools\VSCode`
   —— 目录可以还不存在，父目录在就行；也可以点「浏览…」选一个空文件夹
3. 这个目录里没有 VS Code 时，「当前版本」会显示 **未安装**，主按钮变成 **安装 VS Code**：

![未安装状态](docs/install-state.png)

4. 点它 → 确认安装选项 → 开始安装：

![安装对话框](docs/install-dialog.png)

安装过程会显示下载进度：

![安装进度](docs/install-progress.png)

装好后：

![安装完成](docs/install-done.png)

安装选项：

- **创建 data 目录（便携模式）**：默认勾选。有了它，设置和扩展都存在程序目录里，换机器整个文件夹拷走即可
- **在桌面创建快捷方式**：默认勾选，指向新装的 `Code.exe`
- **安装完成后启动 VS Code**：装完直接打开

装好之后同一个按钮就自动变成「开始更新」，进入下面的更新模式。想再装一份到别处，
把路径改成一个新的空目录，按钮又会变回「安装 VS Code」。

目录里**已经有 `data` 目录**（比如你提前放了配置）时，安装只会补上程序文件，`data` 原样保留。

离线/内网安装：先用任意方式拿到官方 `VSCode-win32-x64-<版本>.zip`，然后

```
VSCodeUpdater.exe --install --path "D:\Tools\VSCode" --zip "D:\downloads\VSCode-win32-x64-1.148.0.zip"
```

## 用 Gopeed 下载（可选的下载加速）

程序默认自己下载官方包；如果你装了 [Gopeed](https://gopeed.com)，可以把下载交给它，走它的多线程/镜像能力。

用法：

1. 打开 Gopeed → 设置 → 高级 → **通讯协议选 TCP**，记下端口（默认 `9999`）；建议顺手设一个 **API 令牌**
2. 本程序主界面点 **下载设置…**，勾上「把下载交给 Gopeed」，填地址（`http://127.0.0.1:9999`）和令牌
3. 点 **测试连接**，显示 `连接成功：Gopeed x.y.z` 即可

![下载设置](docs/gopeed-dialog.png)

之后不管是安装还是自动更新，都会先在 Gopeed 里建一个下载任务，进度同步显示在本程序里；
下载完成后程序会校验文件大小、解压、替换文件，最后把这条任务从 Gopeed 列表里移除（文件已被程序接管）。

- **失败自动回退**：默认勾选。Gopeed 没启动、令牌不对、任务出错时会自动改用内置下载，并写一行警告
- 想强制只用 Gopeed（不回退），把那个勾去掉即可；这时 Gopeed 有问题会直接报错
- 下载方式只影响"从哪拿安装包"，安装/更新的逻辑完全相同

![Gopeed 模式的主界面](docs/gopeed-main.png)
## 更新

1. 已经装过 VS Code（工具自动识别）时，选好目录
2. 勾上「有新版时自动弹窗并更新」，需要开机就盯着的再勾「开机自动启动」
3. 之后**直接关窗口**就行 —— 程序退到托盘继续工作，有新版本会自己弹窗

托盘图标：左键/双击打开界面，右键有「打开界面」「安装 VS Code…」「立即检查更新」「有新版时自动弹窗并更新」「开机自动启动」「退出」。

## 界面

![界面](docs/screenshot.png)

- **当前版本 / 最新版本**：前者读本地 `resources\app\package.json`（新版安装包放在以 commit 命名的子目录里也能识别），后者问官方接口
- **更新通道**：`稳定版 (stable)` / `预览版 (insider)`；**系统架构**默认按本地 `Code.exe` 的 PE 头识别
- **保留旧版本备份**：勾选后旧文件不删除，留在同级 `xxx.backup-…` 目录，方便手动回退
- **更新后启动 VS Code**：更新成功后顺手打开
- **启动时检查一次**：打开界面时先查一次
- **关闭窗口后驻留托盘**：默认勾选；取消勾选则关窗口就真的退出
- **自动检查**：`关闭 / 30 分钟 / 1 小时 / 2 小时 / 4 小时 / 12 小时 / 24 小时`（默认 2 小时）
- **有新版时自动弹窗并更新**：关闭的话只弹托盘气泡提醒，不会自己动手
- **开机自动启动**：写当前用户的 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，不需要管理员权限
- 下方黑色区域是运行日志，可选中复制

## 新版本弹窗

![弹窗](docs/popup.png)

发现新版本时（界面没开着）会弹这个小窗：

- 15 秒倒计时结束就**自动开始更新**，全程显示进度条
- 「立即更新」马上开始；「稍后」收起来，30 分钟后再提醒；「跳过此版本」这一版不再打扰
- 更新前会先**优雅关闭**正在运行的 VS Code（不会强制杀进程，VS Code 会做热退出保存）；
  关不掉就停下来说明原因，不会硬来
- 更新完弹窗自动消失，托盘气泡提示结果；勾了「更新后启动 VS Code」就顺手打开

## 更新时对 `data` 的处理

`data`（`user-data` + `extensions`）**一个字节都不动**，其余全部换成新版本：

```
查询最新版本 → 下载官方 win32-x64-archive 压缩包 → SHA256 校验
→ 解压到 %TEMP% → 旧文件整体移到同级 xxx.backup-<旧版本>-<时间>
→ 复制新版本文件（跳过 data）→ 校验 Code.exe 与 package.json 版本
→ 成功则删备份（勾选可保留），失败自动把旧文件搬回来
```

所以目录里的旧版本残留会被清掉，自己塞在安装目录里的东西也会被替换（`data` 除外）——
这正是"保留 data、替换其他"的意思。

> 1.14x 起的官方压缩包把运行环境放在以 commit 命名的子目录里（例如 `661626d0e7\`），
> 工具会自动认出目录结构和版本号，不需要你手动处理。

## 命令行

```
VSCodeUpdater.exe --install --path "D:\VSCode" --shortcut   全新安装（目录不存在会自动建）
VSCodeUpdater.exe --auto --path "D:\VSCode" --gopeed http://127.0.0.1:9999   用 Gopeed 下载
VSCodeUpdater.exe --background                              直接后台运行，不显示界面（开机自启用它）
VSCodeUpdater.exe --check --path "D:\VSCode"                仅检查（有新版返回 2，已最新返回 0）
VSCodeUpdater.exe --auto  --path "D:\VSCode"                静默更新（适合计划任务）
```

| 参数 | 说明 |
| --- | --- |
| `-p, --path <目录>` | VS Code 安装目录（含 `Code.exe`）；安装模式下是要装到哪里 |
| `--install` | 全新安装 VS Code 到 `--path` 指定的目录 |
| `--shortcut` | 安装时在桌面创建快捷方式 |
| `--no-data` | 安装时不创建 `data` 目录（默认创建，便携模式） |
| `--background` | 启动后只留托盘图标，不显示主界面 |
| `--zip <文件>` | 用本地压缩包，跳过下载（离线更新 / 离线安装都可用） |
| `--gopeed <地址>` | 把下载交给 Gopeed，例如 `http://127.0.0.1:9999` |
| `--gopeed-token <令牌>` | Gopeed 的 API 令牌（Gopeed 里配了才需要） |
| `--no-gopeed` | 强制用内置下载（会写进设置） |
| `--channel <stable\|insider>` | 更新通道，默认 `stable` |
| `--arch <x64\|arm64>` | 目标架构，默认按本地 exe 判断 |
| `--keep-backup` | 保留旧版本备份目录 |
| `--no-launch` | 更新后不启动 VS Code |
| `--force` | 即使已是最新版本也重装一次 |
| `-h, --help` | 帮助 |

退出码：`0` 已是最新或安装成功 / `1` 出错（含"VS Code 正在运行，已跳过"）/ `2` 有新版本或已完成更新。
命令行模式会把每次结果追加写入 `%LOCALAPPDATA%\VSCodeUpdater\updater.log`。

想用计划任务而不是托盘常驻（二选一即可）：

```powershell
$action  = New-ScheduledTaskAction -Execute 'D:\Tools\VSCodeUpdater\VSCodeUpdater.exe' `
           -Argument '--auto --path "D:\Tools\VSCode" --no-launch'
$trigger = New-ScheduledTaskTrigger -Weekly -DaysOfWeek Monday -At 09:00
Register-ScheduledTask -TaskName 'VSCode 自动更新' -Action $action -Trigger $trigger
```

## 关于 data 目录

VS Code 的"便携模式"：只要 `Code.exe` 同级存在 `data` 目录，它就把用户数据写进 `data\user-data`、
扩展写进 `data\extensions`。

- 有 `data`：更新只替换程序文件，`data` 原样保留
- 没有 `data`（普通安装）：用户数据本来就在 `%APPDATA%\Code`、扩展在 `%USERPROFILE%\.vscode\extensions`，
  替换程序文件同样不会影响它们

工具不会替你创建或删除 `data` 目录；想转成便携模式，自己建一个空的 `data` 文件夹再启动 VS Code 即可。

> **注意**：这个工具面向**便携版**（`Code.exe` 旁边有 `data` 的版本）。如果你的是官方安装版（装在
> `%LOCALAPPDATA%\Programs\Microsoft VS Code`），替换文件同样能用，但绿色包里不含 `Uninstall-*.exe`
> 和自动更新组件 `Update.exe`，「应用和功能」里的卸载项和 VS Code 自带更新可能会失效。
> 安装版建议直接让 VS Code 自己更新，或者干脆改用便携版。

## 配置文件

`%LOCALAPPDATA%\VSCodeUpdater\settings.ini`（界面里改了会自动保存，也可以手动编辑）：

```ini
path=D:\Tools\VSCode      ; VS Code 目录
channel=stable
arch=x64
checkonstart=1            ; 启动时查一次
keepbackup=0              ; 保留旧版本备份
launchafter=1             ; 更新后启动 VS Code
autoupdate=1              ; 有新版自动弹窗并更新
interval=120              ; 自动检查间隔（分钟），0 = 关闭
autostart=0               ; 开机自启
hidetotray=1              ; 关窗口驻留托盘
skipversion=              ; 被"跳过"的版本号
installdata=1             ; 安装时创建 data 目录
installshortcut=1         ; 安装时建桌面快捷方式
gopeedenabled=0           ; 是否把下载交给 Gopeed
gopeedurl=http://127.0.0.1:9999
gopeedtoken=              ; Gopeed API 令牌
gopeedfallback=1          ; Gopeed 失败时回退到内置下载
```

同一个目录下的 `updater.log` 记录后台检查和更新结果，出问题可以看这里。

## 重新编译

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

- 需要安装 .NET SDK（用其中的 Roslyn 编译器），目标框架是 Windows 自带的 .NET Framework 4.8
- 产物：`bin\VSCodeUpdater.exe`（约 150 KB，无外部依赖）
- 图标由 `tools\make-icon.ps1` 生成 `app.ico`，编译时嵌入

## 目录结构

```
VSCodeUpdater\
├─ bin\VSCodeUpdater.exe     编译好的程序（直接用这个）
├─ src\Core.cs               版本检测 / 下载 / 解压 / 替换与回滚 / 设置 / 开机自启
├─ src\InstallRunner.cs      全新安装流水线（下载/离线包 → 解压 → 写入 → data/快捷方式）
├─ src\InstallForm.cs        安装对话框
├─ src\UpdateRunner.cs       与界面无关的更新流水线（手动和自动共用）
├─ src\AppController.cs      托盘驻留、定时检查、自动更新调度
├─ src\NotificationForm.cs   新版本弹窗（倒计时 + 进度）
├─ src\MainForm.cs           主界面
├─ src\UiScale.cs            高 DPI 缩放
├─ src\Program.cs            入口、命令行模式
├─ build.ps1                 编译脚本
├─ tools\make-icon.ps1       生成图标
└─ app.ico                   程序图标
```

## 常见问题

**任务栏上没看到托盘图标？**
Windows 11 默认把新程序的托盘图标收进「^」里。点任务栏右下角的 ^，把蓝色下载箭头图标拖到任务栏上固定住就好。
图标藏起来也不影响功能——发现新版本时弹窗照样会出来。

**窗口关了，程序是不是没了？**
没有。默认"关闭窗口后驻留托盘"，进程还在，托盘图标还在，定时检查照常。要真正退出：右键托盘图标 →「退出」。
想关窗口就退出，把界面上「关闭窗口后驻留托盘」取消勾选。

**安装和更新有什么区别？**
同一个按钮按目录状态自动切换：目录里没有 `Code.exe` 就是「安装 VS Code」，有就是「开始更新」。
两条路径都是下载同一份官方压缩包，区别只是安装会创建目录和 `data`、可选桌面快捷方式，
更新会先把旧程序文件挪到备份目录、失败时回滚，并且绝对不碰 `data`。

**装到 Program Files 会不会要管理员？**
会。工具检测到写不进去会问你要不要以管理员身份重启（GUI），或直接报"没有写入权限"（命令行）。
建议装到用户目录（如 `D:\Tools\VSCode`）省事。

**怎么彻底关掉开机自启？**
界面上取消「开机自动启动」，或托盘右键菜单里取消勾选即可（会删除注册表里的启动项）。

**提示没有写入权限？**
安装在 `Program Files` 下需要管理员权限。工具会询问是否以管理员身份重启，同意即可。
后台自动更新遇到没权限时不会硬来，会提示你打开界面手动更新。

**更新时提示「写入文件失败……对路径的访问被拒绝」？**
最常见的是 360 安全卫士的「DLL 劫持防护」：它会拦截非签名程序在普通目录里创建
`d3dcompiler_47.dll`（这个 DLL 常被木马用来做 DLL 劫持），火绒等也可能有类似规则。
工具会先自动重试几轮，仍失败就完整回滚并报出具体文件。

处理办法：把 VS Code 所在目录加进安全软件的信任区/白名单，或临时退出防护后重新更新一次。
`data` 目录不受影响，更新失败也不会留下半成品。

**更新后旧备份删不掉？**
多半被杀毒软件或索引服务占用，工具会提示路径，稍后手动删除即可。

**只想回退到旧版本？**
更新时勾选「保留旧版本备份」，之后把 `xxx.backup-<版本>-<时间>` 里的内容覆盖回去（`data` 不用动）。

**会不会把我自己放进安装目录的脚本/快捷方式删掉？**
会。除了 `data` 之外的所有顶层文件和目录都会被替换成新版本内容。要保留的东西请放进 `data` 或安装目录之外。

**网络连不上更新服务器？**
工具用的是官方地址，若公司网络需要代理，请给系统设置代理（或使用 `--zip` 指定离线包）。
