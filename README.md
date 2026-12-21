![RF4 Hub · Windows 便携版，支持多环境管理、双端 MOD 和存档迁移](docs/design/banner.png)

# RF4 Hub

用一份 RF4 游戏资源，在 Windows 上分别保留纯净存档、社区地图和自己的 MOD 组合。每个环境有独立的进度与配置，切换玩法时不用反复覆盖游戏目录。RF4 Hub 现在也是唯一的玩家入口，服务、登录、MOD 和存档都从同一个窗口完成。

**[下载 Windows 正式版](https://github.com/OpenFisherCommunity/RF4_HUB/releases/latest)** · [预览版](https://github.com/OpenFisherCommunity/RF4_HUB/releases) · [0.4.4 更新与升级步骤](docs/releases/0.4.4.md) · [使用指南](docs/guide.md) · [从旧入口迁移](docs/migration-from-ofcl.md) · [Discord 与 QQ 群](https://github.com/OpenFisherCommunity/.github/blob/main/profile/README.md#交流与贡献) · [反馈问题](https://github.com/OpenFisherCommunity/RF4_HUB/issues)

## 第一次启动

准备 Windows 10/11 x64、WebView2 和自备的 **RF4 4.0.25034** 游戏文件。便携包自带 .NET 运行库。已有匹配的服务或原始 ZIP 时，首次准备也可以使用本地材料。

1. 发布页提供 `RF4-Hub-Desktop-…-win-x64.zip` 时，新玩家优先选完整包。已有服务或只需更新时优先选名称含 `Desktop` 的便携包。预览版选以 `-win-x64.zip` 结尾的包。完整解压到可写目录，双击 `RF4Hub.exe`。`Theme-Kit` 供主题作者使用。
2. 点击「选择 RF4 目录」，选包含 `rf4_x64.exe` 和 `package.conf` 的游戏目录，也可以选独立版 `Game` 的上级目录。Hub 会自动检查版本、[存放方式](docs/guide.md#选择存放方式)和本地资源。
3. 本地材料齐全时点「开始单机」。Hub 会创建「我的单机」、启动本地服务并在 Hub 内完成登录，随后直接启动游戏。缺服务时可选「使用本地 ZIP」，或核对来源和大小后点「联网获取并启动」。下次直接在首页继续。有旧档时请先点「找回以前的进度」，选择原资料库或旧服目录。

检测到附加组件时，可以另选纯净的 `Game`，也可以停服后[将附加项移入备份](docs/guide.md#备份游戏目录中的附加项)并重新检查。

RF4SS 发布页中的 `RF4SS-Hub-…-win-x64.zip` 是纯净整合包，适合不使用 MOD 的玩家。需要 OFCM MOD 时选择 `RF4SS-Hub-Mod-…-win-x64.zip`，其中已经包含客户端运行库、固定的 RF4 `4.0.25034` interop 和服务端资源。解压整合包后直接运行包内 `RF4-Hub/RF4Hub.exe`，无需手工导入服务端。

Hub 会准备 [rf4_server_simulator](https://github.com/OpenFisherCommunity/rf4_server_simulator) 和兼容登录组件。底层兼容组件仍保留原有的登录、证书、Hosts、诊断和服务监督能力，但由 Hub 统一调度。首页可以直接开启局域网或加入朋友。可选的 `RF4-Hub-Resources-….zip` 可以整包导入，也可放在 `RF4Hub.exe` 旁的 `components` 目录。[查看联机与邀请步骤](docs/unified-entry.md)。

![RF4 Hub 首页，展示继续游戏、环境配置和常用操作](docs/design/desktop.png)

## 在另一个环境试一张社区地图

「MOD 中心」用来下载和收藏。[社区名录](https://github.com/OpenFisherCommunity/OFCM/tree/main/community-mods)里的作品可以有不同的前置要求，真正启用哪些包由「我的环境 → 环境配置」决定。

1. **选地图和组件。** 只想跳过开场，可以仅启用客户端增强。独立水域需要客户端和服务端都支持 [OFCM](https://github.com/OpenFisherCommunity/OFCM) **0.9.0**。使用最新 Hub 预览版时，选择「最新兼容版本」，点「检查并继续」，再确认下载。Hub 会准备 BepInEx、匹配的运行组件和所需的预编译服务端，玩家无需安装开发工具或手动复制 DLL。[首次准备增强组件](docs/guide.md#首次准备增强组件)
2. **检查搭配。** 点「检查并预览」，核对缺少的前置、重复的水域或场景、加载顺序和下载量。手动锁定的版本会保留。社区大包下载中断后，重新选择同一发布文件即可续传，Hub 会校验 SHA-256。
3. **决定鱼和装备出现在哪里。** 地图可以搭配其他作者的鱼种或渔具。需要跨包投放时，启动增强服务，进入「服务状态 → MOD 后台 → 投放管理中心」，为鱼种指定水域或钓区，为物品指定商店。[后台操作说明](docs/guide.md#服务端-mod-后台)

只安装来源可信的 MOD。若存档仍在使用 MOD 装备，请保留原搭配并备份。要试纯净版，可以另建空白环境。

## 开房和加入

在可信局域网内，房主点「开房或只开服」，选纯净档。服务就绪后在「我的房间」验证管理账号，为每位朋友单独生成邀请。来宾点「加入朋友」，粘贴并确认。旧服务包仍可使用兼容邀请。房主自己退出游戏不会停服。

常去的房间可以在「加入朋友」里收藏，之后从「联机收藏夹」点「加入」。单机在首页选好存档后点「单机账号」保存登录信息。[如何设置固定账号和快速登录](docs/unified-entry.md#收藏房间和单机快速登录)

在「版本与修复」核对当前存档的 RF4、RF4SS、OFCM 和 MOD。服务运行时可在「服务状态」区分已安装版本、实际运行版本和监督助手。预览包的程序版本带有通道和提交号。[正式包构建与旧版升级](docs/stable-upgrade.md)供维护者使用。

## 备份、迁移与更新

| 想做什么 | 操作与影响 |
| --- | --- |
| 留下可恢复的进度 | 停服后在「存档与备份」创建[全量备份](docs/guide.md#备份与恢复)。搭配快照只保存配置，无法恢复游戏进度。 |
| 换一套 MOD 继续练角色 | [按角色迁入](docs/guide.md#存档迁移)会替换目标角色的指定进度，保留目标背包、装备和鱼护。要连物品一起搬，选整服替换或新建副本。先检查兼容性。 |
| 换环境或搬动资料库 | 保存游戏并点「关闭环境」。只退出 Hub 会保留正在运行的游戏和服务。保留 `Library`、`Config` 及链接的原游戏目录。 |
| 更新 Hub | 「设置与帮助 → 帮助与关于 → Hub 更新」支持手动检查、退出时自动更新和本地 ZIP 更新。在线更新只接收正式版，预览包请单独解压。[更新与排查](docs/guide.md#退出更新与排查) |

遇到启动、下载或迁移问题，在「我的环境 → 历史与诊断」复制反馈摘要。提交前请隐去个人路径、账号和凭据。

## 界面与主题

界面支持中文、English、Français、Русский 和 Português (Brasil)。用「主题工坊」调整内置配色和插画，或从[最小首页](theme-kit/starter/)开始，用 HTML、CSS 和 JavaScript 重排页面。未覆盖的页面自动使用内置界面。按 `Ctrl+Shift+F12` 可恢复默认外观。

[制作自由主题](docs/free-themes.md) · [十套主题实机对比](docs/theme-review.md) · [主题架构](docs/theme-architecture.md)

## 从源码构建

安装 [指定的 .NET SDK](global.json) 和 PowerShell 7.2+，在项目根目录执行以下命令。

```powershell
./scripts/build.ps1 -SelfTest
```

完整包和离线资源包需要额外提供已审核的原始服务 ZIP。详见[离线打包与验收](docs/offline-packaging.md)。

脚本还原依赖、编译三个社区示例和[自定义角色头像 MOD](mods/LocalPortrait)、运行测试，并在 `dist/` 生成便携包和 SHA-256 校验文件。[参与维护](CONTRIBUTING.md) · [项目结构](docs/architecture.md) · [发布检查](docs/acceptance.md)

## 许可与来源

Hub 原创代码采用 [MIT](LICENSE)。支持本机单人游玩和纯净环境的可信局域网联机。OFCM 增强环境限本机使用，遵循 [OFCM 使用边界](https://github.com/OpenFisherCommunity/OFCM/blob/main/docs/SECURITY.md)。游戏本体由玩家自备，社区服务端及 MOD 由各自项目维护。见[第三方声明](docs/third-party.md)和[渔猎社区主页](https://github.com/OpenFisherCommunity)。

## 旧版兼容与安全提示

新版移除了旧登录器的进程注入功能。`client-mods.json` 中标为 `inject: true` 的旧模组会跳过并记入日志。导入服务包时，Hub 跳过旧的登录程序和 CMD，保留环境配置。遇到安全告警请保持防护开启，核对程序版本和来源，保留检测记录。

## 登录与服务组件开发

原 OFCL 的 Windows 代码、测试和许可证已迁入 [compatibility](compatibility/README.md)。桌面构建还需要 compatibility/go.mod 指定的 Go 工具链。运行 pwsh ./scripts/build-compatibility.ps1 -Zip 可单独为 rf4ss 本地联调生成组件 ZIP。桌面包仅需运行根目录的 RF4Hub.exe。首次从旧版升级时，请完整解压新包到独立目录，旧版更新器可能不识别新增的组件目录。


