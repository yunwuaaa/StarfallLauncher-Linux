# StarfallLauncher-Linux（SFL-Linux）

> 原名「星落 LaunCher · Linux 移植版」，从 1.1.12 起统一为 StarfallLauncher-Linux，缩写 SFL-Linux。

把 [StarfallLauncher（星落 LaunCher）](https://github.com/a9008CE/StarfallLauncher) 这个 C# / .NET 8 / WPF 的 Windows 专用 Minecraft 启动器，移植成能在 Linux 上跑的版本。

做法是**拆 Core + Avalonia 重写界面**：把 `Models` / `Services` 抽成一个不依赖 WPF 的 `net8.0` 类库，把 Windows 专属实现改成带平台分支的实现，界面用 Avalonia 11 重写。原生 Win32 代码一行不留，`,net8.0-windows` / `win-x64` 的绑定也全部解除。

> 这是第三方基于星落 LaunCher 独立进行的二次创作，与原作者无隶属关系。原作者：starfall（2840109628@qq.com）。许可见 [LICENSE](LICENSE)。
> 侵权联系：云雾——yunwua@hotmail.com

**当前版本 1.1.12，只跑离线模式。** Microsoft 正版登录的入口与命令已移除——移植版的 Microsoft 应用注册还没获批，没有 client_id 就走不通 OAuth，留一个点了必然失败的按钮没有意义。配置里残留的在线状态会在启动时自动迁回离线，不会拿着过期 token 去请求。

## 目录

```
src/
  StarfallLauncher.Core/       跨平台内核：模型、服务、启动链路（net8.0，无 UI 依赖）
    Platform/                  平台抽象层（新写的）
  StarfallLauncher.Cli/        命令行工具：不开界面就能诊断、装 Java、装游戏、启动
  StarfallLauncher.Desktop/    Avalonia 桌面界面（net8.0）
tools/
  StarfallLauncher.Screenshots/ 无头渲染截图工具（文档用，不参与发布）
packaging/                     .desktop、图标、deb / AppImage 打包脚本
docs/PORTING.md                逐文件移植说明、API 替换表、平台分叉点
docs/screenshots/              界面截图
PLATFORMS.md                   发行版支持矩阵、依赖安装命令、实测记录
fx.md                          发行页文案（可直接作 Release 正文）
```

## 构建

需要 .NET 8 SDK。SDK 不在 PATH 里时可以用 `DOTNET=$HOME/.dotnet/dotnet` 指定。

```bash
dotnet build StarfallLauncher.sln
```

### 跑起来

```bash
# 桌面界面
dotnet run --project src/StarfallLauncher.Desktop

# 命令行
dotnet run --project src/StarfallLauncher.Cli -- doctor
```

首次启动会自动建数据目录（XDG 规范）：

| 内容 | 路径 |
| --- | --- |
| 配置、日志、Java | `~/.local/share/starfalllauncher` |
| 游戏目录 | `~/.local/share/starfalllauncher/.minecraft`（若 `~/.minecraft` 已存在则直接复用） |
| 缓存 | `~/.cache/starfalllauncher` |

## 命令行工具

不开图形界面就能验证整条链路，也是排查「启动器说缺文件」这类问题的第一入口。

```bash
dotnet run --project src/StarfallLauncher.Cli -- doctor            # 环境自检：系统库、内存、数据目录
dotnet run --project src/StarfallLauncher.Cli -- java              # 列出探测到的 Java，并提示各版本需求
dotnet run --project src/StarfallLauncher.Cli -- install-java 21   # 从 Adoptium 装 Temurin 到数据目录
dotnet run --project src/StarfallLauncher.Cli -- manifest          # 拉 Mojang 版本清单
dotnet run --project src/StarfallLauncher.Cli -- install 1.21.4    # 完整安装（jar + libraries + assets）
dotnet run --project src/StarfallLauncher.Cli -- create 生存 1.21.4 # 建实例
dotnet run --project src/StarfallLauncher.Cli -- set 生存 --memory 4096 --jvm "-XX:+UseG1GC"  # 实例级设置
dotnet run --project src/StarfallLauncher.Cli -- launch 生存 --dry-run  # 只打印启动命令，不真的启动
dotnet run --project src/StarfallLauncher.Cli -- launch 生存       # 真的启动
dotnet run --project src/StarfallLauncher.Cli -- delete 生存       # 删实例（版本文件无引用时一并清理）
dotnet run --project src/StarfallLauncher.Cli -- account           # 当前用的是离线还是正版
dotnet run --project src/StarfallLauncher.Cli -- login             # 正版登录，打印授权链接，无界面也能用
```

## 界面

四个页面：首页（实例卡片 + 一键启动 + 实例级设置）、版本管理（装/删版本、完整性检查）、下载中心（下载队列与进度）、设置（Java、内存、并发、账号、主题、署名）。

选中实例后可以直接改它的 Java 路径、内存上限、额外 JVM 参数和游戏目录——这些覆盖只对这一个实例生效，不会污染全局设置；也可以在这里删除实例（会提示版本文件是否还有别的实例在用）。

![首页](docs/screenshots/01-home-light.png)

![设置](docs/screenshots/04-settings-light.png)

深色主题：

![深色首页](docs/screenshots/05-home-dark.png)

之所以只用四个页面：原版 30 多个页面里，皮肤系统、模组市场、公告（WebView2）、AI 助手这几块要么强依赖 Windows，要么依赖在线服务，不属于「让启动器在 Linux 上跑起来」的必要范围。Core 里的 Modrinth / CurseForge / Modpack 等服务都留着了，界面接上就能用。

## 系统依赖自检

启动时会自动检查一遍系统库（X11 / OpenGL / OpenAL / OpenSSL / ICU / 中文字体等）。
缺东西不会静默失败，而是弹一个框列出缺什么、要装哪些包，点「自动安装」会调 `pkexec` 请求管理员授权后装上；
不想让它装，可以把框里的命令复制到终端自己跑。设置页有常驻的「运行环境」卡片，随时能重新检查。

命令行同样能查，退出码 0 = 全就绪、2 = 有缺失，方便脚本判断：

```bash
sfl deps          # 只看
sfl deps --fix    # 顺手装上
```

依赖分两组，判断依据是运行时实际加载的 `.so`：

- **启动器自己要用**：X11、OpenGL、FreeType、OpenSSL、ICU、中文字体 —— 缺了界面直接起不来
- **进游戏才用**：Xrandr、Xcursor、XInput2、OpenAL —— 启动器能开，但客户端会崩在图形或音频初始化

## 运行环境依赖

Minecraft 客户端自己要 `dlopen` 这些库，缺了会在 GLFW / OpenAL 初始化处崩：

```bash
sudo apt install libgl1 libx11-6 libxrandr2 libxcursor1 libxi6 libopenal1 libfreetype6 fonts-noto-cjk
```

`doctor` 命令会用 `ldconfig -p` 逐项检查，缺哪个会直接说出来。

支持的发行版清单（含 Ubuntu / Debian / Fedora / RHEL / Arch / openSUSE / 国产系统的具体版本号）、各包管理器的安装命令，以及哪些系统明确不支持，见 [PLATFORMS.md](PLATFORMS.md)。

## 打包

```bash
cd packaging
./build.sh publish     # 自包含版本 → dist/publish（约 93MB，用户机器不需要装 .NET）
./build.sh singlefile  # 单个可执行文件 → dist/starfalllauncher-linux-1.1.12-x64（约 44MB）
./build.sh deb         # → dist/starfalllauncher-linux_1.1.12_amd64.deb（约 34MB）
./build.sh appimage    # → dist/*.AppImage（需要 appimagetool）
```

`deb` 的 `Depends` 里已经带上了上面那批系统库。

## 已知边界

- **登录**：**当前不提供正版登录**。Microsoft 应用注册尚未获批，没有 client_id 无法完成 OAuth；界面里的登录入口和 CLI 的 `login` / `logout` 已经删掉，避免给出一个必然失败的按钮。授权回调的实现（动态端口回环，见 `MicrosoftAuthService`）保留在 Core 里，拿到注册信息后接回界面即可——不需要再动端口逻辑，Linux 普通用户也能用。
- **自动更新**：`UpdateService` 目前只认 Windows 安装包，Linux 侧只显示版本号，不做自更新。
- **皮肤/披风**：原实现依赖 WebView2 做登录与皮肤预览，未移植。
- **窗口装饰**：默认用系统原生标题栏。自绘标题栏的入口和事件都留着（`MainWindow` 里 `ChromePanel`），但没启用，因为 Linux 各 WM 差异大，自绘容易丢平铺/阴影/贴边行为。

移植细节、每个文件怎么改的、Windows API 换成了什么，见 [docs/PORTING.md](docs/PORTING.md)。
