# AppSpot — 智能应用快速启动器

> Native Windows 11 Fluent application launcher with Chinese Pinyin, initials & typo-tolerant fuzzy search. Zero external NuGet dependencies.

**AppSpot** 是一款专为 Windows 11 打造的轻量原生应用搜索与启动小组件。它解决了系统自带搜索容易搜到下载目录安装包/卸载程序、以及桌面堆满快捷方式的痛点，支持拼音、首字母、音近字、漏字与拼写容错搜索。

## 核心特性

- **过滤安装包与垃圾条目**：多源聚合扫描开始菜单、`shell:AppsFolder`（含商店 / UWP / MSIX 应用）、注册表 `App Paths` / `Uninstall`、桌面快捷方式及自定义绿色软件目录，自动屏蔽 `Downloads`、`Temp`、`Windows\Installer`、`setup`、`uninstall`、`卸载`、`help` 等无关条目。
- **高容错中文 & 英文搜索**：
  - 大小写不敏感、忽略空格与标点
  - 内置零依赖 GB2312 + 常用字拼音引擎（全拼 / 首字母）
  - 支持子序列匹配（如 `chrme`、`wecht`）
  - 支持 Damerau-Levenshtein 编辑距离容错及中文同音/音近容错（如 `chorme` → `Google Chrome`、`wecaht` / `微兴` → `微信`、`vscdoe` → `Visual Studio Code`、`剪印` → `剪映专业版`、`bdwp` → `百度网盘`）
  - 支持常用中英文别名及使用频率排序加权
- **原生 Windows 11 Fluent 外观**：
  - DWM 原生圆角窗口与 Acrylic / Mica 毛玻璃背景（不支持时自动降级为纯色卡片）
  - 自动跟随系统深/浅色模式与强调色
  - 可切换弹出位置：**屏幕中上方（居中）** 或 **贴近任务栏开始菜单**
- **清爽桌面与开始菜单集成**：
  - 单实例常驻系统托盘，启动时自动创建开始菜单快捷方式
  - 一键将桌面快捷方式同步到开始菜单（`AppSpot 同步应用` 文件夹，**不会删除原桌面文件**）
- **零第三方依赖**：纯 `.NET 8` + WPF + Win32 P/Invoke 构建，体积轻巧、启动迅速。

## 快捷键与操作

| 快捷键 / 操作 | 功能 |
| :--- | :--- |
| `Alt+Space` | 全局唤醒 / 隐藏（被占用时自动回退至 `Alt+Q`，可在设置中改为 `Ctrl+Space` / `Ctrl+Shift+Space`） |
| `↑` / `↓` | 上下选择应用 |
| `Enter` / 单击 | 启动选中应用 |
| `Ctrl+Enter` | 以管理员身份运行 |
| `Esc` | 清空输入或隐藏窗口 |
| `F5` | 立即刷新应用索引 |
| 右键条目 | 打开 / 管理员运行 / 打开所在文件夹 / 固定到顶部 / 同步到系统开始菜单 / 隐藏条目 |

## 下载与使用

前往 [GitHub Releases](https://github.com/CyberMuskX/AppSpot/releases) 下载对应压缩包解压运行 `AppSpot.exe`：

- **`AppSpot-v1.0.0-win-x64-standalone.zip`**（推荐）：独立运行版，已包含 .NET 8 运行时，开箱即用。
- **`AppSpot-v1.0.0-win-x64-portable.zip`**：轻量便携版，体积更小，需本机已安装 .NET 8 Desktop Runtime。

## 环境要求

- Windows 10 / Windows 11（推荐 Windows 11 以获得原生圆角与 Acrylic/Mica 效果）
- 若从源码构建或使用 portable 版：需安装 [.NET 8 SDK / Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)

## 从源码构建与自检

```powershell
# 编译 Release 版本
dotnet build AppSpot.csproj -c Release

# 运行内置自检（验证拼音、模糊容错、过滤器及本机应用发现）
.\bin\Release\net8.0-windows\AppSpot.exe --self-test
```

自检结果会输出至控制台并生成 `selftest_report.txt`。

## 发布独立包

```powershell
# 轻量版（依赖 .NET 8 Desktop Runtime）
dotnet publish AppSpot.csproj -c Release -r win-x64 --no-self-contained -o dist/portable

# 独立单文件版（内置运行时）
dotnet publish AppSpot.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist/standalone
```

## 开源协议

本项目基于 [MIT License](LICENSE) 开源。
