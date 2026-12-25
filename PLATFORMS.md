# 支持的 Linux 发行版与版本号

本文档只写能核实的东西。**实测**指在本项目里真跑过；**预期可用**指按二进制的运行时依赖推断满足条件、但没有逐台验证。两者不混着说。

## 一句话结论

发布包是 `linux-x64` **自包含**构建（用户不需要装 .NET），实测运行在 **Ubuntu 22.04.5 LTS**。

**单文件版（`starfalllauncher-linux-1.1.12-x64`）不是「什么都不需要」**：.NET 运行时和 Avalonia 的两个原生库（`libSkiaSharp` / `libHarfBuzzSharp`）确实都嵌在那个 44 MB 文件里，运行时自解压到 `~/.net/<文件名>/<哈希>/`；但图形、字体、加密这些库仍然用系统自带的，不会随包分发。缺了它们，单文件一样打不开——区别只是不用解压目录树。

二进制要求的最低 glibc 是 **2.17**（对 `libSkiaSharp.so` / `libHarfBuzzSharp.so` / `libcoreclr.so` / `libSystem.Native.so` 逐个跑 `objdump -T` 取到的最高 `GLIBC_*` 符号版本）。glibc 2.17 是 2012 年的水平，所以**卡人的从来不是 glibc，而是下面这几样系统库**。

## 依赖分两组（按运行时实测加载）

拿运行中的单文件进程去读 `/proc/<pid>/maps`，得到它真正加载的 `.so`。结论是：

| 分组 | 库 | 影响 |
| --- | --- | --- |
| **启动器自己就要用** | `libX11` `libGL`/`libGLX` `libfontconfig` `libfreetype` `libicu*` `libssl.so.3` `libstdc++` `libgcc_s` | 缺了界面直接起不来 |
| **进游戏才用** | `libXrandr` `libXcursor` `libXi` `libopenal` | 启动器能开，Minecraft 客户端会崩在 GLFW / OpenAL 初始化 |
| **包内自带** | `libSkiaSharp.so` `libHarfBuzzSharp.so`（+ 整个 .NET 运行时） | 不需要系统提供 |

启动器里的自检就是照这张表做的，所以报告会区分「启动器缺」和「进游戏缺」，不会把游戏的锅算到启动器头上。

## 六条硬性条件

| 条件 | 要求 | 不满足会怎样 |
| --- | --- | --- |
| CPU 架构 | x86-64（amd64） | 未提供 arm64 / aarch64 包，需自行编译 |
| 磁盘（单文件版） | 约 120 MB 可用 | 首次运行要把内嵌的原生库解到 `~/.net/` |
| C 运行库 | glibc ≥ 2.17 | Alpine 等 musl 发行版直接跑不起来 |
| Unicode 数据 | ICU（`libicuuc` + `libicui18n`） | 运行时 `dlopen` 失败，启动即报错 |
| TLS | `libssl.so.3` 或 `libssl.so.1.1` | 登录、下载版本、装 Java 全部失败 |
| 显示服务 | X11；Wayland 需 XWayland | 窗口创建失败 |
| 图形 | OpenGL 2.0+，或 Mesa `llvmpipe` 软件渲染 | 界面白屏或崩溃 |

> ICU 与 OpenSSL 都是运行时 `dlopen` 的，`ldd` 上看不到硬链接。精简容器（`debian:slim`、最小化服务器安装）经常缺 ICU，这是最常见的「装上了但打不开」。

## 发行版矩阵

| 发行版 | 版本 | 状态 |
| --- | --- | --- |
| Ubuntu | **22.04 LTS** | ✅ 实测（X11 + Xvfb 软件渲染，完整跑通安装与启动） |
| Ubuntu | 24.04 LTS、25.04 | 预期可用（glibc 2.39+） |
| Ubuntu | 20.04 LTS | 预期可用（glibc 2.31） |
| Ubuntu | 18.04 LTS | 预期可用（glibc 2.27），已 EOL，不建议 |
| Debian | 12 bookworm、13 trixie | 预期可用 |
| Debian | 11 bullseye | 预期可用（glibc 2.31） |
| Debian | 10 buster | 预期可用（glibc 2.28），需手动补 `libicu` |
| Fedora | 39 – 42 | 预期可用 |
| RHEL / Rocky / AlmaLinux | 9、10 | 预期可用 |
| RHEL / Rocky / AlmaLinux | 8 | 预期可用（glibc 2.28） |
| RHEL / CentOS | 7 | ⚠️ glibc 2.17 够，但只有 OpenSSL 1.0.2，需装 `openssl11`，不推荐 |
| Arch / Manjaro / EndeavourOS | 滚动最新 | 预期可用 |
| openSUSE | Leap 15.5 / 15.6、Tumbleweed | 预期可用 |
| 深度 Deepin | 23 | 预期可用（Debian 12 基座） |
| 统信 UOS | 20 | 预期可用（glibc 2.28），需补 `libicu` |
| 银河麒麟 | V10 SP1 | 预期可用（glibc 2.28） |

## 明确不支持

- **Alpine / postmarketOS 等 musl 发行版** —— 构建目标是 glibc，符号都不对。要支持得另出一个 `linux-musl-x64` 构建。
- **ARM64**（树莓派、Apple Silicon 上的 Linux 虚拟机、鲲鹏）—— 没有出包。源码在，`dotnet publish -r linux-arm64` 可以自己编。
- **纯 Wayland 且禁用 XWayland** —— Avalonia 走 X11 后端，没有 X 连接就起不来。
- **WSL1** —— 没有图形栈。**WSL2** 需配合 WSLg（Win10 21H2+ / Win11 自带）。
- **无 OpenGL 且未装 Mesa 的环境**（部分最小化容器、无 GPU 直通的服务器）—— 补 `mesa-utils` / `libgl1-mesa-dri` 走软件渲染。

## 各发行版的依赖安装命令

**Debian / Ubuntu / Deepin / UOS / 麒麟**

```bash
sudo apt install libgl1 libx11-6 libxrandr2 libxcursor1 libxi6 \
     libopenal1 libfreetype6 libicu-dev fonts-noto-cjk
```

**Fedora / RHEL / Rocky / AlmaLinux**

```bash
sudo dnf install mesa-libGL libX11 libXrandr libXcursor libXi \
     openal-soft freetype libicu google-noto-sans-cjk-fonts
```

**Arch / Manjaro**

```bash
sudo pacman -S mesa libx11 libxrandr libxcursor libxi openal freetype2 icu noto-fonts-cjk
```

**openSUSE**

```bash
sudo zypper install Mesa-libGL1 libX11-6 libXrandr2 libXcursor1 libXi6 openal-soft freetype2 libicu noto-sans-sc-fonts
```

## 关于游戏本身

启动器能装能起，但 Minecraft 客户端还有自己的要求：Java 版本必须对（1.20.5+ 要 Java 21，1.21.4 用 21），声卡要能被 OpenAL 认到。启动器里的 `doctor` 会逐项检查并指出缺什么：

```bash
sfl doctor
```

## 实测记录

| 项目 | 环境 | 结果 |
| --- | --- | --- |
| 界面启动 | Ubuntu 22.04.5 + Xvfb（X11，llvmpipe） | ✅ 标题栏、四页界面正常渲染 |
| 版本安装 | Ubuntu 22.04.5 | ✅ 1.21.4 完整安装 4113 个文件 |
| 启动链路 | Ubuntu 22.04.5 | ✅ LWJGL 3.3.3+5 进到渲染线程 |
| 正版登录回调 | Ubuntu 22.04.5 | ✅ 动态端口回环监听，`redirect_uri` 正确 |
| 实例级 Java/内存/JVM | Ubuntu 22.04.5 | ✅ dry-run 出现 `-Xmx3072M` 与 `-XX:+UseG1GC` |
| 删除实例（共享/独占版本） | Ubuntu 22.04.5 | ✅ 两分支均符合预期 |

除 Ubuntu 22.04 之外，其余发行版**没有逐台实测**。如果你在别的发行版上跑出了问题，把 `doctor` 的输出贴出来，多数是缺库。
