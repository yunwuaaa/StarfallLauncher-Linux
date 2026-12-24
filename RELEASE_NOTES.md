# 星落 LaunCher · Linux 移植版 v1.1.10

把 [星落 LaunCher](https://github.com/a9008CE/StarfallLauncher)（C# / .NET 8 / WPF 的 Windows 专用 Minecraft 启动器）移植到 Linux。做法是**拆 Core + Avalonia 重写界面**：`Models` / `Services` 抽成不依赖 WPF 的 `net8.0` 类库，Windows 专属实现改成带平台分支的实现，界面用 Avalonia 11 重写，原生 Win32 代码一行不留。

> ⚠️ 这是第三方二次创作，与原作者无隶属关系。原作者：starfall（dev@starfallmc.top / 2840109628@qq.com）。

## 下载

| 文件 | 适用 | 大小 |
| --- | --- | --- |
| `starfall-launcher_1.1.10_amd64.deb` | Debian / Ubuntu / Deepin / UOS / 麒麟 | 33.7 MB |
| `starfall-launcher-1.1.10-linux-x64.tar.gz` | 任意发行版，解压即用 | 41.6 MB |

自包含构建，**不需要预装 .NET**。

## 安装

```bash
# 补齐系统运行库（Minecraft 客户端自己要 dlopen 这些）
sudo apt install libgl1 libx11-6 libxrandr2 libxcursor1 libxi6 \
     libopenal1 libfreetype6 fonts-noto-cjk

# .deb
sudo apt install ./starfall-launcher_1.1.10_amd64.deb

# 或 tar.gz
tar -xzf starfall-launcher-1.1.10-linux-x64.tar.gz
./starfall-launcher
```

首次启动会在 `~/.local/share/starfalllauncher` 建数据目录；已有 `~/.minecraft` 会直接复用。

## 支持的发行版

x86-64 + glibc ≥ 2.17 + X11 + ICU + OpenSSL 1.1.1/3 + OpenGL 2.0（或 llvmpipe）。

- **实测**：Ubuntu 22.04 LTS
- **预期可用**：Ubuntu 20.04 / 24.04、Debian 11 / 12 / 13、Fedora 39–42、RHEL·Rocky·Alma 8 / 9 / 10、Arch / Manjaro、openSUSE Leap 15.x / Tumbleweed、Deepin 23、UOS 20、麒麟 V10
- **不支持**：Alpine 等 musl 发行版、ARM64、纯 Wayland（无 XWayland）、WSL1

完整条件、各发行版安装命令与实测记录见仓库里的 [`PLATFORMS.md`](PLATFORMS.md)。

## 这一版能做什么

- **版本安装**：拉 Mojang 清单，补齐 jar、libraries、assets；1.21.4 实测 4113 个文件
- **Java 托管**：自动探测系统 JDK，也能从 Adoptium 一键装 Temurin，按版本要求挑主版本
- **实例管理**：多实例、实例级 Java 路径 / 内存上限 / 额外 JVM 参数，互不干扰
- **一键启动**：拼 classpath、JVM 与游戏参数，直接拉起客户端
- **正版登录**：Microsoft OAuth 走本机回环回调，端口由内核动态分配（普通用户即可用，不需要 root 绑 80）
- **删除实例**：共享版本时保留库文件，独占版本时连版本目录一并清理
- **命令行工具**：`doctor` / `java` / `install-java` / `install` / `launch` / `set` / `delete` / `account`
- **深浅主题**：两套配色完整适配

## 尚未移植

皮肤与披风、模组市场、公告（原实现依赖 WebView2）、自动更新、多人联机。

## 校验

```
01e6ecf7321b3bc675d1d32235a069258660518aa93d55de64cf32454a8dd84b  starfall-launcher_1.1.10_amd64.deb
fb91ab45f00a3d2deb5b1176fb0c83395b561f247ca23b02dfcc398b35245ace  starfall-launcher-1.1.10-linux-x64.tar.gz
```

## 许可

沿用上游《星落 LaunCher 分发有限许可》：不得倒卖、不得付费下载、不得移除正版购买劝导；衍生版本名称须以「星落 LaunCher」开头并标注第三方修改；源码随分发一并公开。全文见 [`LICENSE`](LICENSE)。
