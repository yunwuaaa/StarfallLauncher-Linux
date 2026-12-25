# StarfallLauncher-Linux（SFL-Linux）v1.1.12

> 基于 [StarfallLauncher（星落 LaunCher）](https://github.com/a9008CE/StarfallLauncher) 移植的 Linux Minecraft 启动器。
> **第三方修改版，与原作者无隶属关系。** 原作者：starfall（dev@starfallmc.top / 2840109628@qq.com）。

原项目是 C# / .NET 8 / WPF 的 Windows 专用启动器。移植做法是**拆 Core + Avalonia 重写界面**：把模型与服务层抽成不依赖 WPF 的 `net8.0` 类库，Windows 专属实现改成带平台分支的实现，界面用 Avalonia 11 重写。原生 Win32 代码一行不留。

| | |
| --- | --- |
| 名称 | **StarfallLauncher-Linux**，缩写 **SFL-Linux** |
| 版本 | 1.1.12 |
| 构建 | 2026-12-25 · Ubuntu 22.04.5 LTS |
| 目标平台 | `linux-x64`（amd64），自包含，**不需要预装 .NET** |
| 可执行文件 | `sfl-linux`（命令行 `sfl`） |
| 登录方式 | **仅离线模式**（正版登录待 Microsoft 应用注册获批） |
| 许可 | 《星落 LaunCher 分发有限许可》（见 `LICENSE`） |

---

## 这一版改了什么

**1. 整个项目改名 StarfallLauncher-Linux，缩写 SFL-Linux。** 不只是换个标题：可执行文件从 `starfall-launcher` 改成 `sfl-linux`，命令行从 `starfall-cli` 改成 `sfl`，deb 包名从 `starfall-launcher` 改成 `starfalllauncher-linux`，安装目录、桌面项、图标名、下载文件名全部跟着改。

升级不会让你原来的命令失效——deb 会额外装一个 `starfall-launcher` 软链，指向同一个 `sfl-linux`，旧脚本照常跑。配置文件和数据目录**没有动**，还是 `~/.local/share/starfalllauncher`，你的实例、设置、Java 配对原样保留。

关于命名：上游许可要求衍生版本名称以「星落 LaunCher」开头并标注第三方修改。这里沿用的是它的英文名 `StarfallLauncher` 加 `-Linux` 后缀，许可声明里明确写着「第三方修改版，与原作者无隶属关系」，符合条款原意。

**2. 移除正版登录。** Microsoft 应用注册还没批下来，没有 client_id 走不通 OAuth，界面上那个按钮点下去注定失败——现在连入口一起删了：设置页账号卡片改成离线说明，CLI 的 `login` / `logout` 一并移除。配置里残留的在线状态（旧版本或上游带过来的 accessToken、账号列表）会在启动时自动迁回离线，不会拿着过期 token 去请求一串看不懂的 401。授权回调的实现（动态端口回环，不占特权端口）留在 Core 里，等注册批下来接回界面即可。

**3. 首次启动自检系统依赖，缺什么当场装。** 自包含包看着「什么都不缺」，实际上一批系统库是运行时才 `dlopen` 的，`ldd` 也看不出来；缺了的表现是界面能开、进游戏黑屏，报错指不到根因。现在启动时检查一遍，缺东西就弹框：列出缺哪几项、要装哪些包、会执行什么命令，点「自动安装」走 `pkexec` 请求授权装上，不想授权就把命令复制到终端自己跑。设置页有常驻的「运行环境」卡片，随时可重新检查。

**4. 单文件版 + 依赖按实际加载分组。** 45 MB 一个可执行文件，`chmod +x` 就能跑。依赖分组是拿运行中的进程读 `/proc/<pid>/maps` 统计出来的：Xrandr / Xcursor / Xi / OpenAL 只有游戏客户端会加载，启动器本身用不到，所以自检会区分「启动器缺」和「进游戏缺」。

---

## 下载

| 文件 | 适用场景 | 大小 |
| --- | --- | --- |
| `starfalllauncher-linux-1.1.12-x64` | **单文件**，下载即用，`chmod +x` 后直接运行 | 45.4 MB |
| `starfalllauncher-linux_1.1.12_amd64.deb` | Debian / Ubuntu / Deepin / UOS / 麒麟，走包管理器 | 33.7 MB |
| `starfalllauncher-linux-1.1.12-x64.tar.gz` | 任意发行版，解压出完整目录 | 41.6 MB |
| `starfalllauncher-linux-1.1.12-x64.zip` | 同上，习惯 zip 的用这个 | 42.0 MB |
| `starfalllauncher-linux-1.1.12-src.tar.gz` | 想自己编译，含全部源码 | 见附件 |

---

## 单文件怎么用

```bash
chmod +x starfalllauncher-linux-1.1.12-x64
./starfalllauncher-linux-1.1.12-x64
```

第一次运行会把内嵌的原生库解到 `~/.net/<文件名>/<哈希>/`（按你实际执行的文件名建目录，约 100 MB 磁盘），之后直接复用。想固定命令名就 `mv` 成 `sfl-linux` 放进 `~/.local/bin`——注意改名后解压目录也会跟着换一份。

**它不是「什么都不需要」**：图形、字体、加密这些库仍然用系统的，不会随包分发。具体见下面的依赖表——缺了照样打不开，区别只是不用解压目录树。

---

## 安装（deb / tar.gz）

**第一步，补齐系统运行库。** Minecraft 客户端要 `dlopen` 这批库：

```bash
sudo apt install libgl1 libx11-6 libxrandr2 libxcursor1 libxi6 \
     libopenal1 libfreetype6 libicu-dev libssl3 fonts-noto-cjk
```

**第二步，装启动器。**

```bash
# .deb
sudo apt install ./starfalllauncher-linux_1.1.12_amd64.deb

# 或者 .tar.gz
tar -xzf starfalllauncher-linux-1.1.12-x64.tar.gz
cd starfalllauncher-linux-1.1.12-x64 && ./sfl-linux
```

deb 装完的命令是 `sfl-linux`（程序在 `/opt/starfalllauncher-linux/`），桌面菜单里叫「StarfallLauncher-Linux」。旧名字 `starfall-launcher` 作为兼容软链一并装好。

**第三步，跑起来。** 首次启动会在 `~/.local/share/starfalllauncher` 建数据目录；已有 `~/.minecraft` 会直接复用。如果前面漏装了库，启动时会弹框告诉你缺什么，可以直接在那里装。

---

## 支持的发行版

二进制要求：**x86-64 + glibc ≥ 2.17 + X11 + ICU + OpenSSL 1.1.1/3 + OpenGL 2.0（或 Mesa llvmpipe 软件渲染）**。

glibc 下限 2.17 是从二进制里查出来的（对 `libSkiaSharp.so` / `libHarfBuzzSharp.so` / `libcoreclr.so` / `libSystem.Native.so` 跑 `objdump -T` 取最高 `GLIBC_*` 符号版本）。实际卡人的不是 glibc，而是图形栈和 ICU。

**依赖分两组**（依据是运行时真实加载的 `.so`）：

- **启动器自己就要用**：`libX11`、`libGL`/`libGLX`、`libfontconfig`、`libfreetype`、`libicu*`、`libssl.so.3`、`libstdc++`、`libgcc_s` —— 缺了界面直接起不来
- **进游戏才用**：`libXrandr`、`libXcursor`、`libXi`、`libopenal` —— 启动器能开，客户端会崩在 GLFW / OpenAL 初始化

| 发行版 | 版本 | 状态 |
| --- | --- | --- |
| Ubuntu | **22.04 LTS** | ✅ 实测 |
| Ubuntu | 24.04 / 25.04、20.04 | 预期可用 |
| Ubuntu | 18.04（已 EOL） | 预期可用，不建议 |
| Debian | 12 bookworm、13 trixie、11 bullseye | 预期可用 |
| Debian | 10 buster | 预期可用，需手动补 `libicu` |
| Fedora | 39 – 42 | 预期可用 |
| RHEL / Rocky / AlmaLinux | 9、10、8 | 预期可用 |
| RHEL / CentOS | 7 | ⚠️ 需装 `openssl11`，不推荐 |
| Arch / Manjaro / EndeavourOS | 滚动最新 | 预期可用 |
| openSUSE | Leap 15.5 / 15.6、Tumbleweed | 预期可用 |
| 深度 Deepin | 23 | 预期可用 |
| 统信 UOS | 20 | 预期可用，需补 `libicu` |
| 银河麒麟 | V10 SP1 | 预期可用 |

**明确不支持：**

- **Alpine 等 musl 发行版** —— 构建目标是 glibc，符号对不上。
- **ARM64**（树莓派、Apple Silicon 上的 Linux 虚拟机、鲲鹏）—— 没有出包，源码可以自己 `dotnet publish -r linux-arm64`。
- **纯 Wayland 且禁用 XWayland** —— Avalonia 走 X11 后端。
- **WSL1** —— 没有图形栈。WSL2 需配合 WSLg。
- **无 OpenGL 且未装 Mesa 的环境** —— 补 `libgl1-mesa-dri` 走软件渲染。

除 Ubuntu 22.04 外其余版本**未逐台实测**，是按运行时依赖推断。各发行版的依赖安装命令见仓库内 `PLATFORMS.md`。

---

## 这一版能做什么

- **版本安装** —— 拉 Mojang 清单，按版本补齐 jar、libraries、assets。1.21.4 实测完整安装 4113 个文件。
- **Java 托管** —— 自动探测系统 JDK，也能从 Adoptium 一键装 Temurin，按版本要求挑主版本（1.21.4 找 21）。
- **实例管理** —— 多实例并行；每个实例能单独指定 Java 路径、内存上限、额外 JVM 参数，互不干扰。
- **一键启动** —— 拼 classpath、JVM 与游戏参数，直接拉起客户端。实测走到 LWJGL 3.3.3+5 渲染线程。
- **删除实例** —— 就地二次确认；共享版本时保留库文件，独占版本时连版本目录一并清理。
- **系统依赖自检** —— 启动即检查，缺库弹框说明并支持一键安装；设置页常驻入口。
- **命令行工具** —— `sfl` 提供 `doctor` / `deps` / `java` / `install-java` / `manifest` / `install` / `create` / `set` / `launch` / `delete` / `account`。
- **深浅主题** —— 两套配色完整适配。

---

## 尚未提供

- **正版登录** —— 待 Microsoft 应用注册获批。当前仅离线模式，进不了开启正版验证的服务器。
- **皮肤与披风** —— 原实现依赖 WebView2。
- **模组市场、公告** —— 同上。
- **自动更新** —— `UpdateService` 只认 Windows 安装包，Linux 侧仅显示版本号。
- **多人联机** —— 保留了代码骨架，未接入界面与验证。

两个已知边界：

- **窗口装饰**：默认用系统原生标题栏。自绘标题栏的入口和事件都保留，但没启用——Linux 各 WM 差异大，自绘容易丢平铺、阴影和贴边行为。
- **单文件版的临时目录**：原生库解到 `~/.net/`，如果 `/home` 只读（少数 Live 环境）会解压失败，那种情况用 tar.gz 版。

---

## 校验

```
884d28774f4a8748a28679bd401ba09dff941c5a8cb2b72f1b5c7617fc18bbed  starfalllauncher-linux_1.1.12_amd64.deb
fe2643ec9752f16121aa8d85800a9c1aae195bb588fec4e6725c74024d3a3563  starfalllauncher-linux-1.1.12-x64
ad15581182626f7e556fa688c04f917c7ff6253374cce7d0ae1c25ca1fcfcfee  starfalllauncher-linux-1.1.12-x64.tar.gz
a05094a29da826ce335c6fe9128dead2abf57b4ae442c16d0dfe1d6083dbb8a5  starfalllauncher-linux-1.1.12-x64.zip
```

源码包的校验值写在附件 `SHA256SUMS.txt` 里（源码包里再写一遍自己的哈希会绕成死循环）。

```bash
sha256sum -c SHA256SUMS.txt
```

---

## 从源码构建

需要 .NET 8 SDK：

```bash
tar -xzf starfalllauncher-linux-1.1.12-src.tar.gz
cd starfalllauncher-linux-1.1.12-src
dotnet build StarfallLauncher.sln          # 0 error

cd packaging
./build.sh singlefile  # 单文件 → dist/starfalllauncher-linux-1.1.12-x64
./build.sh publish     # 自包含目录 → dist/publish/sfl-linux
./build.sh deb         # → dist/*.deb
./build.sh tarball     # → dist/*.tar.gz 和 *.zip
```

包内 `PLATFORMS.md` 是发行版矩阵，`docs/PORTING.md` 记录每个文件怎么改的、Windows API 换成了什么。

---

## 许可与致谢

沿用上游《星落 LaunCher 分发有限许可》：

- **不得倒卖、不得付费下载、不得移除正版购买劝导**
- 衍生版本名称须以上游名称开头并标注第三方修改 —— 本版沿用英文名 `StarfallLauncher` 加 `-Linux`，界面与文档均标注「第三方修改版，与原作者无隶属关系」
- 源码随分发一并公开（源码包即全量源码）

原项目：[github.com/a9008CE/StarfallLauncher](https://github.com/a9008CE/StarfallLauncher)
原作者：starfall —— dev@starfallmc.top / 2840109628@qq.com

Minecraft 是 Mojang Studios 的商标，本项目与其无关联。
