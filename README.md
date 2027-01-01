EA has not endorsed and does not support this product.

# RA3Manager · 3.0 预览版

面向 Windows 版《红色警戒 3》1.12。管理器读取插件清单、编辑档位并在“应用配置”时提交部署。启用启动任务的档位使用配套的 RA3Bar Executor。纯静态插件不更换启动器。需要写入游戏目录之外的插件使用 Connector v2 的外部位置，由用户在管理器中选择并绑定目录；Manager 管理声明文件的备份、冲突和还原。

- [使用与旧版迁移](Getting-started.md)
- [插件清单、运行清单和 Connector v1 接口](contracts/v1/README.md)
- [Connector v2 · 外部部署位置](contracts/v2/README.md)
- [内置适配器](packages)与[可运行的 B1、B2 示例](samples)

## 构建

Manager、Runner、ExecutorHost 和内置适配器使用 .NET Framework 4.8。源码不包含游戏文件、补丁二进制或第三方插件。只构建管理器和通用运行程序时，在仓库根目录执行 `./Build.ps1`，输出位于 `bin/RA3Manager`。旧入口 `code/build.cmd` 也可使用，输出位于 `code`。

完整本地构建需要匹配的旧版 Plugins 目录、同级的 RA3Bar-RA3Launcher 配套开发分支和 32 位 MinGW-w64（包含 C++17 和 windres）。将下例目录替换为自己的路径。已配置编译器 PATH 时可省略 MinGW。输出目录应独立于游戏及旧版管理器。

```powershell
$build = @{
    LegacyPlugins = 'D:\RA3Manager-2.2\Plugins'
    LauncherSource = '..\RA3Bar-RA3Launcher'
    MinGW = 'D:\Toolchain\mingw32\bin'
}
./Build.ps1 @build
```

`-LegacyPlugins` 将下文列出的本地资源组装为四个插件包，只复制声明的文件。内置高刷适配器要求已知版本的 1.6.1 文件和差异资源。单机辅助与副官由一个插件负责三份共享文件。 `-LauncherSource` 编译支持会话调度的 `Runtime/RA3.exe`。普通 RA3Bar 二进制不包含此入口，未构建 Executor 时仍可使用纯 A 插件。

## 验证

用 PowerShell 7.4 或以上运行 `./Test.ps1`，覆盖 v1/v2 协议、脚本调用、档位、部署事务，以及模拟游戏和计数 Connector 的直接启动、第三方启动、并发发现、监听器重启、连续两局与退出清理。并编译 Connector Generator、运行其非界面冒烟测试。带上上述参数运行 `./Test.ps1 @build`，额外测试动态控件、旧版整合、资源对照、外部目录及 C++ 启动握手。可增加 `-LauncherSmoke`，让实际编译的图形启动器打开模拟游戏，可能短暂显示启动画面。测试副本在临时目录创建并保留用于排查；Connector Generator 的构建输出位于 `connector_generator`。真实游戏内的载入效果、实际联机同步和真实第三方启动器兼容性仍未实机验证。

Connector Generator 的源码和独立测试在 [connector_generator](connector_generator/)；`Test.ps1` 会编译它并运行 [tests/Run.ps1](connector_generator/tests/Run.ps1) 的 `-NoUi` 非界面冒烟测试。界面测试需手动不带 `-NoUi` 运行。它生成的报告包内附 v1 和 v2 两份契约及对应校验工具。

## 代码入口

| 文件 | 职责 |
|---|---|
| [Manager.cs](code/Manager.cs)、[Controls.cs](code/Controls.cs)、[Theme.cs](code/Theme.cs) | WinForms 界面、可缩放布局与窗口记忆、按清单生成控件、手动按钮、主题与外观偏好 |
| [PluginUpdate.cs](code/platform/PluginUpdate.cs) | 每插件更新地址、记忆脚本检测与来源摘要 |
| [Profiles.cs](code/platform/Profiles.cs)、[Catalog.cs](code/platform/Catalog.cs) | 导入旧 INI、档位读写、扫描、依赖排序和冲突检测 |
| [Deployment.cs](code/platform/Deployment.cs)、[Transaction.cs](code/platform/Transaction.cs) | 独立暂存、快照、初始备份、校验与恢复 |
| [Locations.cs](code/platform/Locations.cs) | 位置声明合并、本机绑定、标记与路径校验 |
| [Runner.cs](code/platform/Runner.cs)、[Calls.cs](code/platform/Calls.cs) | 单次调用的进程、超时、结果和日志 |
| [ExecutorHost.cs](code/platform/ExecutorHost.cs) | 正常 RA3.exe 入口的每局 B1、B2、运行依赖和逆序清理 |
| [Runtime.cs](code/platform/Runtime.cs) | 进程身份、原子会话记录、共享 B1/B2 执行与退出清理 |
| [RuntimeWatch.cs](code/platform/RuntimeWatch.cs) | 管理器启停监听器和当前用户登录启动项 |
| [B2Watcher.cs](code/platform/B2Watcher.cs) | 第三方启动器下的独立 B2 监听器 |
| [Plugin.cs](code/platform/Plugin.cs)、[Json.cs](code/platform/Json.cs) | 清单语义、路径校验和嵌入的 v1/v2 共八份 Schema |
| [PackAdapter.cs](code/platform/PackAdapter.cs)、[Engine.cs](code/Engine.cs) | 复用原有资源校验、生成算法和九文件备份读取 |
| [connector_generator](connector_generator/) | 插件行为观察、报告生成、v1/v2 交接材料和 connector 包的更新记忆 |
| [local13](local13/) | 单机辅助与加载器源码 |

## 运行与恢复

Manager 将首次备份和已应用记录保存在 `Backup/<安装目录标识>/Platform`。备份按内容摘要保存。首次接管旧目录时读取原九文件清单，保留原清单及文件。应用前先检查目标冲突并生成暂存文件。原始快照、运行包和新状态均参加事务。提交中断时保留 Pending.json。恢复时如发现既不同于提交前又不同于提交后的内容，将停止并保留现场。

管理器窗口可以缩放和最大化，位置、大小与列表分栏比例自动记住。顶部“外观”可切换深色、浅色或透明主题，修改强调色、字号、控件密度、窗口不透明度和列表宽度；透明主题通过窗口不透明度实现。外观偏好保存在本机 `Config/Ui.v1.json`，不随档位导出；损坏或越界的值按默认值或边界值处理。窗口最小尺寸随字号和密度缩放。

## 插件更新

Connector Generator 生成的 connector 包在解压目录和安装 ZIP 中都带有 `ra3-update/` 更新记忆：`update-plan.json`（导出时的规则）、`update.cmd`（管理器运行的脚本）和 `UpdateAdapter.exe`（独立更新器）。这些文件不写入 `plugin.json` 的 `resources`，不会随部署进入游戏目录。

插件详情页的“更新”区可以为每个插件填写更新地址，也可以留空。地址与上次来源摘要保存在插件文件夹的 `ra3-update.json`，把插件文件夹复制给别人时会一并带走。

- “检查更新”从 http/https 地址下载到本机 `Updates/<插件 ID>/`。插件带更新记忆时，由记忆脚本按旧规则核对下载内容；没有记忆脚本时只报告下载结果。
- “快捷更新”选择已下载的 zip、安装器、单个文件或解压后的文件夹，填写新版本号后运行插件自带的更新脚本。它只读取规则声明的相对路径、重新计算摘要并生成新 connector，再替换 `Plugins/<插件 ID>`；旧版本保存在 `Backup/PluginUpdates/`，更新地址保留。
- 新版原包需要保持规则中的相对路径（安装器可以更换文件名）。未勾选的文件在新版中消失会被丢弃；勾选文件缺失、`manifest.json` 结构变化或安装资源无法匹配时会拒绝，需要回到 Generator 重新适配。支持 zip、安装器和目录，7z/rar 需先解压。
- 更新只修改插件包，不修改游戏目录；更新后请在管理器中重新应用配置。更新脚本与 connector 一样以当前用户权限运行，管理器不验证来源签名，只应填写可信的更新地址并选择可信的更新包。

插件声明的外部位置由用户在管理器中选择，绑定按游戏安装环境保存在 `Config/Locations.v1.json`，不随档位导出。外部目标只管理 `claims` 中声明的文件；路径变化、缺失标记或不可用目录会阻止应用。B 类运行任务的路径在应用时写入 `runtime.json`，Executor 在管理器关闭后仍使用该绑定；运行期对外部目录的动态写入不在事务内。v1 插件继续有效，外部目录需要协议 v2。

正常入口的一次启动对应一个 ExecutorHost。启动器确认最终参数后才建立会话，在收到 READY 之前不会创建游戏。创建后将 PID 发送给 Host，同时继续原窗口调整。游戏退出时通知 Host 完成清理。Manager 可以在另一目录或已关闭。

含 B2 任务的部署还会写入 `RA3Runtime/B2Watcher.exe`。Manager 应用后启动它，并在当前用户登录启动项中登记该游戏目录；Manager 关闭后监听器继续运行，下次登录也会恢复。监听器只调度 late，绝不补跑 B1，使用当前会话的进程启动事件和周期快照发现 `Data/ra3_*.game`，再核对完整路径、PID 与进程创建时间。正常 `RA3.exe` 入口在启动游戏前登记启动意图，收到 PID 后与监听器在同一份原子会话记录上竞争；正常入口优先，监听器在并发发现或重启后不会重复调用。外部入口只复用已部署的 `runtime.json`、依赖顺序和 Connector 协议；可从命令行取得的 launch 字段会传入，缺失字段写入本局日志。游戏退出后，已登记的 onExit 任务按逆序执行一次。还原、停用最后一个 B2 任务或移除部署时，Manager 会停止监听并删除启动项。启动来源、游戏 PID、调度归属、跳过原因、调用与结果记录在本局 `RA3Runtime/Logs/<会话 ID>/session.log`，监听器自身诊断在 `RA3Runtime/Logs/B2Watcher.log`。执行脚本前应确认来源可信。当前版本不提供脚本沙箱、签名验证或联网商店。

## 本地资源清单

下表是旧版 `Plugins` 目录（`-LegacyPlugins` 的输入）中需要的资源。完整功能依赖与源码匹配的文件；3.0 发布包会按插件清单把它们装入对应插件包。

| 路径 | 所需文件 |
|---|---|
| Plugins/GameOriginal | ra3_1.12.game原版 |
| Plugins/Game60FPS/Standard | ra3_1.12.game学习版60帧 |
| Plugins/Game60FPS/Steam | ra3_1.12.gameSteam版60帧 |
| Plugins/CoronaMT | CoronaMT.dll、winmm.dll、CoronaMT.ini |
| Plugins/Disengage | RA3 Disengage 1.6.1 的 EXE、1.6.1.delta、RA3Frame112.dll、RA3Frame112.patcher-owner |
| Plugins/SinglePlayerTools | CnCFpsUnlocker.dll、d3d9.dll、RA3Local.ini |
| Plugins/Adjutant/Single 和 Plugins/Adjutant/Online | 两个目录均需 CnCFpsUnlocker.dll 和 adjutant_launcher.exe |

游戏文件和部分补丁资源有哈希校验。仅改名无法适配不同版本。1.6.1.delta 是本版配套资源，仅有原作者的 EXE 无法完成本版的内置高刷流程。

单独构建单机辅助时，先用 32 位 MinGW GCC 执行 `local13\loader\build.bat`，将生成的 d3d9.dll 复制到 local13 目录，再运行 `local13\build.cmd`。详见 [单机辅助说明](local13/README.txt)。

## 来源与贡献

- 管理器及随附单机辅助源码采用 [GNU GPL v3](LICENSE)。2026-12-28 的修改包括三套配置、资源备份与切换，以及将单机辅助和帧率功能分离。
- 界面控件、图标和单机辅助基于 TheeHorse 与 Corona contributors 的 [SAGE Unlocked / Corona](https://github.com/brainiackaler/SAGE-Unlocked-Corona/tree/b860f1a98c569a777592360c5d1189f6166445bb/corona)。保留上游署名及许可。
- 适配的外部项目包括 rinnmiho 的 [CoronaMT](https://github.com/rinnmiho/ra3-mt-mod) 和 Win! / Hardbass 的 RA3 Disengage 1.6.1。外部资源由各自权利人提供，未随仓库分发。

欢迎提交 Issue 或 Pull Request。请先阅读[贡献说明](CONTRIBUTING.md)。
