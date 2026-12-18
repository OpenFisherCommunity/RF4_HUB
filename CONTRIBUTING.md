# 参与维护

先定位一个玩家场景，描述使用的版本、操作、原结果和预期变化。代码入口见[架构说明](docs/architecture.md)，发版前参考[检查清单](docs/acceptance.md)。

## 开发与检查

Windows x64、[global.json](global.json) 指定的 .NET 10 SDK、PowerShell 7.2+。桌面检查需要可交互的 Windows 桌面和 Edge WebView2。

请安装 global.json 指定的精确版本。SDK 补丁版本会影响打包工具的依赖；升级 SDK 时请一并更新锁文件，并在 Windows 上验证还原和打包。

~~~powershell
./scripts/prepare-samples.ps1      # 开发版需要三个随附示例时运行，发布脚本自动执行
./scripts/check.ps1                 # 锁定还原、编译、合成数据回归
./scripts/check.ps1 -Desktop        # 加上独立空库桌面检查
dotnet run --project app -- --workspace "D:\Hub Dev\My Library"
./scripts/build.ps1 -SelfTest       # 生成程序、ZIP、SHA-256 并复验发布版
node --test tests/Preview.cjs        # 模拟发布、替换和失败保护（Node.js 24）
./scripts/package-theme-kit.ps1     # 从新暂存目录生成主题开发包和 SHA-256
~~~

首次运行时选择空目录。测试目录和分发包写在 artifacts/ 与 dist/。发布脚本从新建的暂存目录取文件，本机 workspace.txt 仅用于定位本地测试资料库。PR 只做检查和打包。合并到 main 后，Windows 检查通过的包会自动发布为[滚动预览版](docs/acceptance.md#滚动预览版)。正式版仍由维护者核对后手动发布。

## 可选集成检查

使用专用测试库，运行前退出这份库的桌面窗口。下列命令按需使用。示例中的路径应替换为本机位置。

~~~powershell
$library = 'D:\Hub QA\library'
dotnet run --project tests -- download
dotnet run --project tests -- verify $library
dotnet run --project tests -- space $library
dotnet run --project tests -- first-play-check 'D:\Hub QA\hub-check-solo' 'D:\RF4\Game' 'D:\Hub QA\server.zip'
dotnet run --project tests -- replica $library
dotnet run --project tests -- ui $library artifacts/dotnet/bin/RF4Hub/debug_win-x64/RF4Hub.exe
dotnet run --project tests -- bench $library dist/RF4-Hub/RF4Hub.exe
~~~

- download 在临时目录真实下载社区发布包，取消一次后重试。verify 读取全部受管文件并更新检查记录，space 按物理文件标识统计。
- first-play-check 使用全新的同盘 NTFS 测试库、可链接的游戏目录和受信清单中的原始服务 ZIP。只验证离线准备、建档和重试，不调用登录器或启动服务。保留测试库供检查。
- replica、ui、bench 对应单独的本机联调。它们在同卷建临时资料库，按已锁定的组件重新创建环境，结束后清理。需要支持受保护硬链接的 NTFS 和足够磁盘空间。replica 使用真实社区程序、临时端口和新建的测试存档。ui 使用调试版，通过界面执行变更和撤销。bench 使用发布版，补齐十套环境并连续启动五次。
- 按上游锁准备增强模拟器工作目录、双端 Remote Shop 测试环境后，可执行 `./scripts/check-overlay.ps1 -Simulator <增强工作目录> -World <双端环境目录> -Go <go.exe>`。测试通过 Go overlay 加载，数据库和身份在测试内创建。

### 复验客户端增强构建

在独立测试目录内，分别用完整运行库 ZIP 和同一游戏版本的互操作目录验证。测试库目录名须以 `hub-check-` 开头；第二条命令会查询上游版本。每条命令都验证重复构建能否复用本地结果。

~~~powershell
dotnet run --project tests -- build-client-check 'D:\Hub QA\hub-check-zip' 'D:\Hub QA\client.zip' 82389e5b5248c7a5b8c7a4e35cae099238defd4f
dotnet run --project tests -- build-client-check 'D:\Hub QA\hub-check-interop' 'D:\Hub QA\BepInEx\interop' latest
~~~

## 界面与翻译

界面文字通过 `tr` 读取，[词表](frontend/translations.js) 以中文原文为键。同步更新英文、法文和俄文，保留变量和用户输入；检查[宽窄窗口及插画](docs/design/README.md)。

内置主题共用页面和操作。请在功能模块中改一次，再切换浅色与深色检查。新增配色从 [appearance.json](catalog/appearance.json) 进入，不必复制页面。自由主题参考 [API 4](docs/free-themes.md)。修改主题接口时用 Node.js 22+ 运行：

```powershell
node tests/FreeThemes.cjs
node scripts/build-theme-kit.cjs
```

打开 `artifacts/theme-kit/RF4-Free-Preview.html`，用最小示例和一套完整作品检查。桌面端再运行 `./scripts/check.ps1 -Desktop`，验证实际隔离、导入与恢复。

## 评审材料

| 改动 | 提供的证据 |
| --- | --- |
| 客户端构建或校验策略 | [关键清单与复核记录](catalog/clients/README.md)、渠道和构建、本地工具输出、独立来源范围 |
| 体验、交互和插图 | [设计规范](docs/design/README.md)、真实的宽窄窗口预览、失败和返回路径；附示例数据截图 |
| 社区组件 | 固定上游来源、支持版本、原版和增强版的独立验收、回退方法 |
| 资料库或存档 | 旧索引兼容性、空间不足、文件占用、中断恢复、进度保留 |

保持 [README](README.md) 和[玩家指南](docs/guide.md)的链接可用。素材提交实际使用的本地 SVG 或压缩 WebP；需要重新渲染封面时，用装有 playwright-core 与 Chrome 的 Node 环境运行 `node scripts/render-covers.cjs`。截图只留关键场景。仓库中使用示例路径，避免附带真实游戏、存档、账号、证书和原始日志。

随附示例在 scripts/prepare-samples.ps1 固定社区源码提交与 SHA-256。首次构建需获取源码与 NuGet 依赖；可用 -Archive 指定同一摘要的本地源包。升级时同步检查 core/Hub.Core.csproj、scripts/build.ps1、integrations/ModCatalog.cs 的版本与资源名称，更新 notices 来源说明和名录。用 samples-check 配合专用 Provision 测试环境验证双端部署与还原，再执行带 -SelfTest 的发布构建。
