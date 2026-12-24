# 移植说明：从 WPF / Windows 到 Avalonia / Linux

这份文档记录「星落 LaunCher」是怎么从 Windows 专用变成跨平台的：改了哪些文件、Windows API 换成了什么、哪些坑是真踩到的。想接着往下改的人从这份开始。

## 一、先判断「能不能移植」

原仓库 C# 约 3.4 万行、XAML 约 5500 行。动手前先分了三层看：

| 层 | 内容 | 结论 |
| --- | --- | --- |
| 业务层 | 下载、校验、版本清单解析、加载器安装、账号、Mod 解析 | 大部分是纯 .NET，跟平台无关 |
| 耦合层 | `Models` + `Services` 共 64 个文件 | 只有 18 个引用了 `System.Windows`，且多是 `MessageBox`、`Dispatcher` 这类薄接口 |
| 平台层 | WPF 界面、WebView2、注册表、DPAPI、P/Invoke | 真正锁死 Windows 的就是这些 |

关键在于**启动内核本身已经是跨平台写法**：

- classpath 用 `Path.PathSeparator` 拼（Windows `;` / Linux `:`），不是硬编码；
- `RuleMatches` 已经用 `OperatingSystem.IsWindows() ? "windows" : IsMacOS() ? "osx" : "linux"` 匹配规则，并按架构筛 natives。

也就是说 LWJGL 的 `-natives-linux.jar` 本来就能被正确选中——换个 UI 框架，游戏链路是通的。这条判断决定了后面所有工作量的估算。

反过来说，确实锁死 Windows 的清单是：

1. WPF（`net8.0-windows` + `<UseWPF>`）；
2. WebView2（公告、登录、皮肤预览）；
3. 注册表找 JDK（`SOFTWARE\JavaSoft\...`）；
4. DPAPI（`ProtectedData` 存 token）；
5. `psapi` / `kernel32` / `ntdll` 的 P/Invoke（内存统计、清缓存、提权判断）；
6. `cmd.exe /c rmdir`（删实例的符号链接）；
7. Edge / Chrome 的硬编码安装路径（打开外部链接）；
8. `win-x64` RID 与 `app.manifest`。

## 二、整体做法

```
            ┌──────────────────────────────┐
            │  StarfallLauncher.Desktop    │  Avalonia 11.3.24 / net8.0
            │  Views / Themes / ThemeSvc   │  ← 全新写的界面
            └──────────────┬───────────────┘
                           │ 只调 Core 的公开 API
            ┌──────────────┴───────────────┐
            │  StarfallLauncher.Core       │  net8.0，零 UI 依赖
            │  Models / Services           │  ← 从原仓库搬过来
            │  Platform/（新增的抽象层）    │  ← 新写的
            └──────────────┬───────────────┘
                           │
            ┌──────────────┴───────────────┐
            │  StarfallLauncher.Cli        │  不开界面就能验证整条链路
            └──────────────────────────────┘
```

Core 的目标框架是 `net8.0`（不是 `net8.0-windows`），RID 不绑定平台。这样在 Linux 上 `dotnet build` 就能过，也才可能在 CI 里跑无头测试。

## 三、新增的平台抽象层

原代码到处直接调 `App.Paths`、`App.Settings`、`Application.Current.Dispatcher`、`ProtectedData`。这些散点如果逐个 `#if WINDOWS` 会很难维护，所以先立了一层抽象：

| 文件 | 替代了什么 | 具体实现 |
| --- | --- | --- |
| `Platform/PlatformInfo.cs` | 散落各处的 `Environment.OSVersion` 判断、`java.exe` 字面量、`;` 硬编码 | OS 判定、`JavaExecutableName`、classpath 分隔符、Minecraft `os.name`（`windows`/`osx`/`linux`）、XDG 目录解析 |
| `Platform/UiDispatcher.cs` | `Application.Current.Dispatcher.Invoke/Post` | 抽象成 `Post` / `Send`，由 UI 层在启动时 `Bind` 进来；Core 不再 import Avalonia 或 WPF |
| `Platform/JavaLocator.cs` | 注册表扫 JDK | `/usr/lib/jvm`、`JAVA_HOME`、`PATH`、SDKMAN、asdf、JetBrains JBR；Windows 仍走注册表。`Probe` 负责读版本 |
| `Platform/SecretStore.cs` | DPAPI `ProtectedData` | Windows 走 DPAPI；Linux 先探测 libsecret，没有则用 `0600` 权限的本机密钥文件 + AES-GCM |
| `Platform/MemoryInfo.cs` | `GlobalMemoryStatusEx` | Linux 读 `/proc/meminfo`；释放缓存走 `drop_caches` |
| `Platform/SystemIntegration.cs` | `explorer.exe` 打开链接、`cmd.exe rmdir`、`chmod`、杀进程树 | `xdg-open`、unlink 语义删链接、`chmod +x`、按进程组 kill |
| `LauncherHost.cs` | `App.Paths` / `App.Settings` 两个静态入口 | 实例化的 `LauncherHost.Paths` / `.Settings`，顺带放 `RequestSkinSync` 钩子（原来靠 WPF 事件） |

`PlatformInfo` 里三个路径属性加了 `[SupportedOSPlatformGuard]`，让 CA1416 分析器认分支——这一下消掉了 32 个跨平台警告，而且不用 `#pragma warning disable` 糊过去。

## 四、Windows API 替换表

| 原来 | 现在 | 备注 |
| --- | --- | --- |
| `Application.Current.Dispatcher.BeginInvoke` | `UiDispatcher.Post` | 下载进度、任务状态刷新都走这里 |
| `Application.Current.Dispatcher.Invoke` | `UiDispatcher.Send` | |
| `App.Paths` / `App.Settings` | `LauncherHost.Paths` / `LauncherHost.Settings` | 显式传参，去掉静态耦合 |
| `Registry.LocalMachine.OpenSubKey(@"SOFTWARE\JavaSoft\...")` | `JavaLocator`（Windows 分支保留注册表，Linux 走 XDG/JAVA_HOME/SDKMAN/asdf/JBR） | |
| `ProtectedData.Protect` | `SecretStore`（DPAPI / libsecret / 本机密钥 + AES-GCM） | |
| `GlobalMemoryStatusEx`（psapi） | `/proc/meminfo` | |
| `EmptyWorkingSet` 清缓存 | `drop_caches`（需要权限时降级为提示） | |
| `cmd.exe /c rmdir` 删实例链接 | `SystemIntegration.RemoveLink`（unlink 语义） | 原来用 `rmdir` 是因为 Windows 目录联接 |
| `Process.Start("explorer.exe", url)` | `SystemIntegration.OpenUrl`（`xdg-open`） | |
| `C:\QuartzLauncher\Java` | `~/.local/share/starfalllauncher/java` | |
| 硬编码 `"java.exe"`（多处） | `PlatformInfo.JavaExecutableName` | 曾经漏了三处，见第九节 |
| Adoptium URL `os=windows&architecture=x64` | 按平台与架构拼（linux / mac / windows × x64 / aarch64） | |
| 只解 zip | 按后缀分派 zip / `tar.gz`（`System.Formats.Tar`），解压后 `chmod +x` | Linux 的 JDK 发行包是 tar.gz |
| 「必须含 `64-bit` 字样」判断位数 | `Is64BitJava()`：认 `sun.arch.data.model` / `os.arch` | Linux 的 `java -version` 输出格式不同，原判断会误杀 |
| 环境变量用 `;` 拼 | `Path.PathSeparator` | |
| `C:\` 盘符枚举所有驱动器找 JDK | Linux 直接跳过盘符扫描（否则要遍历整个 `/`） | |

`MinecraftService` 里的 `${classpath_separator}`、`RuleMatches` 本来就是跨平台的，**没有改**——这点很关键，说明原作者写启动内核时就考虑过平台差异。

## 五、逐个文件改了什么

原样搬过来、只做了命名空间调整（`QuartzLauncher.*` 保持不变，`RootNamespace` 也是 `QuartzLauncher`）：

`AuthService`、`AuthModes`、`ContentModels`、`ContentService`、`CurseForgeService`、`DownloadService`、`FeedbackService`、`HelpAiService`、`HttpClients`、`InstancePathService`、`KeybindService`、`LauncherMcpTools`、`LoaderService`、`LogAnalyzerService`、`LogTranslator`、`LoginService`、`MapCraftService`、`McDoctorService`、`McmodService`、`MinecraftServerDirectoryService`、`ModpackService`、`ModpackInstaller`、`ModrinthService`、`MultiplayerModule`、`PresetLibraryService`、`PresetSyncResult`、`ProcessOutputService`、`TranslationService`、`UpdateService`、`Instance`、`JavaInfo`、`MicrosoftAccount`、`ModItem`、`Settings`、`Theme`。

需要动手的：

| 文件 | 改动 |
| --- | --- |
| `Models/AppPaths.cs` | 新增 `FromUnixLayout()`：Linux 走 XDG；游戏目录优先复用已存在的 `~/.minecraft` |
| `Models/DownloadTask.cs`、`ItemProgress.cs`、`Services/DownloadManager.cs` | `Dispatcher` → `UiDispatcher` |
| `Services/JavaService.cs` | 改动最多的文件（见第四节）。另加 `ExtractArchiveAsync`（zip / tar.gz）与 `EnsureExecutable` |
| `Services/ImageCacheService.cs` | 从「返回 WPF `BitmapImage`」改成「返回 `byte[]`」；缓存目录改到 `PlatformInfo.UserCacheRoot`（Linux 程序目录可能只读） |
| `Services/ExternalOpenService.cs` | 改为 `SystemIntegration.OpenUrl` |
| `Services/SystemMemoryOptimizer.cs`、`Services/MemoryAdvisor.cs` | 按平台重写，Linux 读 `/proc/meminfo`；推荐值按物理内存算 |
| `Services/MicrosoftAuthService.cs` | DPAPI → `SecretStore` |
| `Services/InstanceDeletionService.cs` | `cmd.exe rmdir` → `SystemIntegration.RemoveLink` |
| `Services/SettingsService.cs` | 找默认 Java 用 `PlatformInfo.JavaExecutableName` |

## 六、被排除的 14 个 UI 文件

这些文件不是「没空写」，而是它们的职责在 Avalonia 侧由别的东西承担了，或者是纯 Windows 能力：

| 文件 | 为什么不要 |
| --- | --- |
| `AnimatedMessageBox` | WPF 自绘弹窗；Avalonia 用 `Window`/`ContentDialog` 即可 |
| `ThemeManager` | 换成 `Desktop/Services/ThemeService.cs`，令牌字典 + `DynamicResource` |
| `ThemeBackgroundService` | 壁纸轮播，附加功能，不在移植范围 |
| `SignatureBackdrop` | 纯 WPF 绘制的装饰背景 |
| 5 个 `Behaviors/*` | WPF attached behavior 机制，Avalonia 没有对应物，等价逻辑直接写在 View 里 |
| `SmoothProgressDialog` | WPF 自绘进度窗；进度改在「下载中心」页展示 |
| `ImageCacheService`（UI 版） | 只剩 Core 里的字节缓存版本 |
| `InstanceIconService` | 依赖 WPF 图像管线，图标功能未移植 |
| `AccountModule` | 账号模块 UI，微软登录流程保留在 Core |
| `AnnouncementService` | 依赖 WebView2 |

## 七、仍在运行期分叉的地方

`PlatformInfo` 之外，代码里还保留少量 `if (OperatingSystem.IsXxx())`，都是**必须**分叉的：

- JDK 探测顺序（注册表 / XDG 目录 / SDKMAN）；
- 密钥存储后端（DPAPI / libsecret / 文件）；
- 内存统计来源（`/proc/meminfo` / `GlobalMemoryStatusEx`）；
- 清缓存方式（`drop_caches` / `EmptyWorkingSet`）；
- Adoptium 下载 URL 的 OS 与架构参数；
- 盘符扫描是否跳过。

判断原则：能用 `Path.PathSeparator`、`Path.Combine`、`Path.DirectorySeparatorChar` 解决的，一律不分叉。

## 八、界面移植

配色令牌是从原 `Models/Theme.cs` 逐个抄的，不是重新设计的：

| 令牌 | 浅色 | 深色 |
| --- | --- | --- |
| Primary | `#2878E8` | 同 |
| 背景 | `#F4F7FB` | `#0B1220` |
| 卡片 | `#FFFFFF` | `#131C2B` |
| 侧栏 | — | `#0E1624` |
| 边框 | `#DCE5EE` | `#22304A` |
| 正文 | `#1B2D43` | `#E6EDF5` |
| 次要文字 | `#7B8DA3` | `#8494A7` |

圆角沿用原值：卡片 18、按钮 12、输入框 10；侧栏宽 236。

几个实现上的选择：

- **控件主题不要乱设 `Theme`**：Avalonia 的 `ControlTheme` 一旦设置就必须自带 `Template`，否则控件会渲染成空白。踩过这个坑（见第九节第 6 条），最终选择只改属性、保留 Fluent 模板。
- **默认原生标题栏**：Linux 各 WM 差异大，自绘标题栏会丢平铺、阴影、HiDPI 缩放、贴边行为。`ChromePanel` 与四个窗口控制处理器都留着，想自绘随时能开。
- **`avares://` 前缀必须等于 `AssemblyName`**：桌面项目的 `AssemblyName` 是 `starfall-launcher`，所以资源 URI 只能是 `avares://starfall-launcher/...`。

## 九、真踩到的坑

1. **`JavaService.DetectAll` 在非 Windows 分支提前 `return`** —— 结果「启动器自己装的 JDK 找不到」。修复：不提前返回，把 `JavaLocator.DiscoverAll()` 的结果并入 `result` 后继续走 `GetCandidateFolders()`。
2. **修完还是找不到** —— `SearchJavaFolders`、`ScanAllDrivesAsync`、`DetectAll` 里还有 3 处硬编码 `"java.exe"`。全部换成 `PlatformInfo.JavaExecutableName`。
3. **CLI 的 `java` 命令看不到自装 JDK** —— 因为它调的是平台原语 `JavaLocator.DiscoverAll()`，而不是应用层聚合的 `JavaService.DetectAll()`。层次搞混了。
4. **启动崩溃 `An item with the same key has already been added. Key: /Themes/Controls.axaml`** —— csproj 里 `<AvaloniaResource Include="Themes\**"/>` 与 SDK 默认通配重复。删掉该行，保留 `Assets\**`。
5. **`avares://StarfallLauncher.Desktop/...` 报程序集不存在** —— `AssemblyName` 是 `starfall-launcher`，URI 前缀必须跟着改。
6. **输入框、下拉框整片消失** —— `Themes/Controls.axaml` 给 `TextBox` / `ComboBox` 设了只有 Setter、没有 `Template` 的 `ControlTheme`，把 Fluent 的模板顶掉了。修复：去掉 `Theme` 覆盖，改成普通 `Style` 设 `CornerRadius` / `Background` / `BorderBrush` / `Padding`。
7. **正版登录在 Linux 上必然失败** —— OAuth 回环回调把端口写死成 80（`RedirectUri = "http://localhost"` + `RedirectPort = 80`）。Windows 上普通用户能绑低端口，Linux 上非 root 绑不了。改成 `TcpListener(IPv6Loopback, 0)` 让内核分配，绑成功后再用实际端口拼 `redirect_uri`，同时开着 `DualMode` 兼容 `::1` 和 `127.0.0.1`。顺手把授权链接回调给界面——桌面环境没装浏览器时，用户能自己复制地址去打开。
8. **`NumericUpDown` 的上下箭头改不动** —— Fluent 模板里的 `RepeatButton` 自带方底色，`ButtonSpinner /template/ RepeatButton` 这个选择器不生效。干脆换成 `TextBox` + 自己解析整数，样式统一，取值也更好控。
9. **用 `sed -i` 批量替换时误伤 `obj/`** —— 把 `obj/**/Avalonia/resources` 缓存和 dll 一起改了，之后出现一堆莫名其妙的 `Unexpected XML declaration` / `Data at the root level is invalid`。处理办法：删掉所有 `obj` / `bin` 重新构建，一次就好。**教训：批量替换必须排除 `obj/`、`bin/`；替换后要回头看文件，别只看编译是否通过。**

## 十、验证记录

全部在 Linux x86_64 容器里实测（无显示器，靠 Xvfb 与无头渲染）：

| 项 | 结果 |
| --- | --- |
| `doctor` | 识别 Linux / x86_64；数据目录 `~/.local/share/starfalllauncher`；内存 4032MB，建议 2048MB；`ldconfig -p` 查到 libGL / libX11 / libXrandr / libXcursor / libopenal 全部存在 |
| `install-java 21` | Adoptium 返回 `OpenJDK21U-jdk_x64_linux_hotspot_21.0.13.1_2.tar.gz`（198MB），tar.gz 解压 + 校验 + chmod 通过，落在 `.../java/temurin-21/jdk-21.0.13.1+2/bin/java` |
| `java` | 识别出 Java 21（自装）与系统 Java 11；并提示 `1.21.4 需要 Java 21` |
| `manifest` | Mojang 清单可达，105 个可选版本 |
| `install 1.21.4` | 4113 个文件 100%；assets 416MB、libraries 66MB、versions 28MB |
| `launch --dry-run` | 39 个参数；classpath 用 `:` 拼接；`-natives-linux.jar` 全部命中；`-Xmx4096M`；log4j 配置指向 assets 里的 `client-1.21.2.xml` |
| `launch`（真跑） | 进到渲染线程：`Backend library: LWJGL version 3.3.3+5`、`Reloading ResourceManager: vanilla`、字体加载、十几张纹理图集分配成功。容器无音频设备，`Error starting SoundSystem` 属预期；离线账号 `accessToken=0`，`Failed to request yggdrasil public key` 也属预期 |
| 桌面界面 | Xvfb + 真窗口运行 12 秒无崩溃，原生标题栏正常；另用 Avalonia Headless + Skia 渲出 7 张截图（`docs/screenshots/`） |
| 正版登录回调 | `login` 生成 `redirect_uri=http://localhost:34937`，`ss -ltnp` 确认在 `[::1]:34937` 真实监听（双栈）；端口每次随机 |
| 实例级设置 | `set 验证实例 --memory 3072 --jvm "-XX:+UseG1GC"` 写盘后，`launch --dry-run` 的输出里出现 `-Xmx3072M` 与 `-XX:+UseG1GC` |
| 删除实例（共享版本） | 删掉引用 1.21.4 的临时实例后，`versions/1.21.4` 仍在（还有 3 个实例在用） |
| 删除实例（独占版本） | 造一个只被单实例引用的 `9.9.9`，删除实例后该版本目录一并消失 |
| 打包 | `publish` 自包含 93MB；`deb` 33.7MB，`Depends` 带 `libgl1 libx11-6 libxrandr2 libxcursor1 libxi6 libopenal1 libfreetype6 fonts-noto-cjk` |

`docs/screenshots/00-running-on-x11.png` 是在 Xvfb 里真实运行截下来的，不是渲染器合成图。

## 十一、还没做的

- **界面只做了 4 个页面**（首页 / 版本 / 下载 / 设置），原版 30+ 页面里的皮肤系统、模组市场、公告、AI 助手未移植；Core 侧的服务都在，接界面即可。
- **微软登录未在真机完成过一次完整授权**：容器里没有微软账号也没有浏览器。已验证的是监听端口、授权 URL 结构、取消与超时路径；`exchange`（Xbox Live → XSTS → Minecraft 服务）这段沿用原实现，未改。
- **自动更新**只认 Windows 安装包，Linux 侧仅显示版本号。
- **实例图标、壁纸轮播、自绘标题栏**未启用。
- **打包只验证了 deb 与 publish**；AppImage 脚本写好但容器里没有 `appimagetool`，未实跑。

## 十二、许可约束

上游是《星落 LaunCher 分发有限许可》，不是标准开源许可。重度修改（本移植属于此类）要求：

1. 明确说明是第三方二次创作；
2. 名称必须以「星落 LaunCher」开头并带第三方后缀（本移植用「星落 LaunCher Linux 移植版」）；
3. 在关于页面首位给出原作者署名与联系方式，公开源代码，并继续附带本许可文件；
4. 不得倒卖、不得付费下载、不得移除正版购买劝导。

界面里的「署名与许可」卡片、根目录的 `LICENSE`、README 顶部都在履行这几条。
