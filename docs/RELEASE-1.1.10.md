# 星落 LaunCher · Linux 移植版 v1.1.10

把 [StarfallLauncher（星落 LaunCher）](https://github.com/a9008CE/StarfallLauncher) 的核心逻辑抽成独立类库，界面用 Avalonia 11 重写，原生 Win32 代码全部替换掉，在 Linux x64 上跑通安装与启动全链路。

**这是第三方二次创作，不是官方版本**，与原作者无隶属关系。沿用《星落 LaunCher 分发有限许可》：不得倒卖、不得付费下载、不得移除正版购买劝导，源码随分发公开。

## 下载哪个

| 文件 | 适用 | 说明 |
| --- | --- | --- |
| `starfall-launcher_1.1.10_amd64.deb` | Debian / Ubuntu / Deepin | 走包管理器安装，自动处理运行库依赖 |
| `starfall-launcher-1.1.10-linux-x64.tar.gz` | 任意发行版 | 解压即用，Arch / Fedora / openSUSE 选这个 |
| `starfall-launcher-1.1.10-linux-x64.zip` | 任意发行版 | 同 tar.gz 内容，习惯 zip 的用这个 |
| `starfall-launcher-1.1.10-source.tar.gz` | 想自己编译 | 完整源码，不含编译产物 |

两个包都是 `linux-x64` 自包含构建，**不需要预先安装 .NET 运行时**（.NET 8 已随包附带）。

## 安装

先补齐系统运行库 —— Minecraft 客户端自己要加载一批图形与音频库：

```bash
sudo apt install libgl1 libx11-6 libxrandr2 libxcursor1 libxi6 \
     libopenal1 libfreetype6 fonts-noto-cjk
```

然后二选一：

```bash
# .deb
sudo apt install ./starfall-launcher_1.1.10_amd64.deb
starfall-launcher

# .tar.gz
tar -xzf starfall-launcher-1.1.10-linux-x64.tar.gz
./starfall-launcher-1.1.10-linux-x64/starfall-launcher
```

数据目录在 `~/.local/share/starfalllauncher`，首次启动自动创建。已有 `~/.minecraft` 会直接复用。

## 校验

```bash
sha256sum -c SHA256SUMS.txt
```

## 这个版本能做什么

- **版本安装**：拉 Mojang 清单，补齐 jar、libraries、assets。1.21.4 实测完整安装 4113 个文件。
- **Java 托管**：自动探测系统 JDK，也能从 Adoptium 拉 Temurin；按版本要求匹配主版本。
- **实例管理**：多实例并存，每个实例可单独指定 Java 路径、内存上限、额外 JVM 参数。
- **正版登录**：Microsoft OAuth 走本机回环回调，端口由内核动态分配（普通用户可用，不占 80 端口）。
- **删除实例**：带引用计数，独占版本目录一并清理，共享版本保留。
- **命令行工具**：`doctor` / `install` / `launch` / `set` / `delete` / `account`，排查问题比点界面快。
- **深浅色主题**：配色令牌取自原版。

**尚未移植**：皮肤与披风、模组市场、公告（原实现依赖 WebView2）、自动更新、多人联机。

## 从源码构建

```bash
tar -xzf starfall-launcher-1.1.10-source.tar.gz
cd starfall-launcher-1.1.10-source
export PATH="$HOME/.dotnet:$PATH"
dotnet build StarfallLauncher.sln -c Release
./packaging/build.sh publish    # 或 deb / appimage / all
```

需要 .NET 8 SDK。移植过程中的坑（回环端口、Avalonia 控件样式等）记在 `docs/PORTING.md`。

## 署名

原作者 starfall · dev@starfallmc.top · 2840109628@qq.com
上游仓库：<https://github.com/a9008CE/StarfallLauncher>
