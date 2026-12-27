# SFL-Linux — StarfallLauncher-Linux

面向 Linux 桌面的 Minecraft 启动器（仅原版），架构参考 [StarfallLauncher](https://github.com/a9008CE/StarfallLauncher)（WPF/Windows）从零实现，不搬运原代码。

## 功能

- **原版下载与安装**：客户端 jar、依赖库、原生库解压、assets 资源文件，全流程并发下载 + SHA1 校验
- **下载源自动择优**：官方源与 BMCLAPI 镜像启动时测速，哪个快用哪个
- **Java 探测与安装**：扫描系统已安装的 JDK，也可一键从 Adoptium 下载 Linux JDK（8/17/21/25）
- **启动命令构建**：完整支持新版 version JSON（含 `default-user-jvm`、带 rules 的参数、features 判定）和老版 `minecraftArguments`
- **离线账号**：与 Minecraft 官方的 `OfflinePlayer:` UUID 完全一致（MD5 + version 3）
- **Avalonia 界面**：首页、新建实例、设置、运行日志面板

## 不包含

- 正版登录（微软账号）—— 待后续版本
- 加载器安装（Fabric / Forge / NeoForge）—— 待后续版本
- Mod 浏览器、皮肤、主题、联机大厅等扩展

## 目录结构

```
StarfallLauncher-Linux/
├─ SflLinux.sln
├─ src/
│  ├─ SflLauncher.Core/         # 业务层：下载、安装、启动、Java 探测（无 UI 依赖）
│  └─ SflLauncher.App/          # Avalonia 11 界面层
├─ tests/
│  ├─ SflLauncher.Core.Tests/   # 单元测试（19 项）
│  └─ SflLauncher.Integration/  # 端到端集成测试：下载 1.21.4 并构建启动命令
├─ scripts/
├─ README.md
└─ LICENSE
```

## 数据目录

遵循 XDG 约定：

- 启动器配置：`$XDG_DATA_HOME/sfl-linux/`（默认 `~/.local/share/sfl-linux/`）
- 游戏目录：`~/.minecraft`（可在设置里改）
- 下载的 JDK：`~/.local/share/sfl-linux/java/`
- 日志：`<游戏目录>/logs/sfl-<时间戳>.log`

## 构建

需要 .NET 8 SDK。

```bash
dotnet build SflLinux.sln -c Release
```

单文件发布：

```bash
dotnet publish src/SflLauncher.App -c Release -r linux-x64 --self-contained -o dist
./dist/SflLauncher
```

## 运行测试

```bash
dotnet test tests/SflLauncher.Core.Tests
```

端到端集成（会实际下载约 400MB 数据到临时目录，需要网络）：

```bash
dotnet run --project tests/SflLauncher.Integration
```

## 致谢

本项目的架构思路、版本 JSON 解析、natives 处理、启动参数占位符替换等参考了 [星落 LaunCher (StarfallLauncher)](https://github.com/a9008CE/StarfallLauncher) 的设计。根据该项目的《分发有限许可》，本项目未搬运其代码，所有实现为独立编写，并在此署名致谢。

## 许可

本项目代码采用 MIT 许可证发布，详见 `LICENSE`。
