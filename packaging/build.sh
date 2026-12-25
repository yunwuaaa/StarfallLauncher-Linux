#!/usr/bin/env bash
#
# StarfallLauncher-Linux（SFL-Linux）— 打包脚本
#
#   ./build.sh publish            只发布，产物在 dist/publish（单目录）
#   ./build.sh singlefile         打成单个可执行文件（无目录、无附随文件）
#   ./build.sh appimage           发布 + 打成单文件 AppImage（需要 appimagetool）
#   ./build.sh deb                发布 + 打成 .deb（需要 dpkg-deb）
#   ./build.sh tarball            发布 + 打成 .tar.gz 与 .zip
#   ./build.sh all                上面全做（没有 appimagetool 时自动跳过 AppImage）
#
# 依赖 .NET 8 SDK。若 SDK 不在 PATH 里，用 DOTNET=~/.dotnet/dotnet 指定。
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DIST="$ROOT/dist"
APP_NAME="starfalllauncher-linux"   # 包名 / 安装目录 / desktop / 图标 / 下载文件名
BIN_NAME="sfl-linux"               # 可执行文件名，来自 Desktop 项目的 AssemblyName
DISPLAY_NAME="StarfallLauncher-Linux"
VERSION="1.1.12"
DOTNET="${DOTNET:-dotnet}"

DESKTOP="$ROOT/packaging/starfalllauncher-linux.desktop"
ICON_DIR="$ROOT/packaging/icons"
ICONS=(48 128 256 512)

log() { printf '\033[1;34m==>\033[0m %s\n' "$*"; }

# ---------------------------------------------------------------- 发布
publish() {
  log "发布自包含版本（linux-x64, self-contained, 单目录）"
  rm -rf "$DIST/publish"
  # 自包含：用户机器不需要装 .NET 运行时，这在 Linux 上比「请先装 dotnet」友好得多
  "$DOTNET" publish "$ROOT/src/StarfallLauncher.Desktop/StarfallLauncher.Desktop.csproj" \
    -c Release \
    -r linux-x64 \
    --self-contained true \
    -p:PublishSingleFile=false \
    -p:DebugType=none \
    -o "$DIST/publish"

  chmod +x "$DIST/publish/$BIN_NAME"
  log "已发布：$DIST/publish/$BIN_NAME"
}

# ---------------------------------------------------------------- 单文件
# 自解压式单文件：.NET 运行时和 Avalonia 的原生库（libSkiaSharp / libHarfBuzzSharp）
# 全部嵌进一个可执行文件，运行时解到 ~/.net/<应用名>/<哈希>/。
# 用户下载一个文件、chmod +x 就能跑，不需要解压目录树。
build_singlefile() {
  log "发布单文件版本（linux-x64, self-contained, single-file）"
  rm -rf "$DIST/singlefile"
  "$DOTNET" publish "$ROOT/src/StarfallLauncher.Desktop/StarfallLauncher.Desktop.csproj" \
    -c Release \
    -r linux-x64 \
    --self-contained true \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true \
    -p:DebugType=none \
    -p:DebugSymbols=false \
    -o "$DIST/singlefile"

  chmod +x "$DIST/singlefile/$BIN_NAME"
  cp "$DIST/singlefile/$BIN_NAME" "$DIST/${APP_NAME}-${VERSION}-x64"
  chmod +x "$DIST/${APP_NAME}-${VERSION}-x64"
  log "已生成：$DIST/${APP_NAME}-${VERSION}-x64（$(du -h "$DIST/${APP_NAME}-${VERSION}-x64" | cut -f1)）"
}

# ---------------------------------------------------------------- tar.gz / zip
build_tarball() {
  publish
  log "打包 tar.gz 与 zip"
  local stage="$DIST/.stage/${APP_NAME}-${VERSION}-x64"
  rm -rf "$DIST/.stage"
  mkdir -p "$stage"
  cp -r "$DIST/publish/." "$stage/"
  cp "$DESKTOP" "$stage/" 2>/dev/null || true
  echo "$VERSION" > "$stage/VERSION"

  ( cd "$DIST/.stage" && tar -czf "$DIST/${APP_NAME}-${VERSION}-x64.tar.gz" "${APP_NAME}-${VERSION}-x64" )
  ( cd "$DIST/.stage" && zip -qr "$DIST/${APP_NAME}-${VERSION}-x64.zip" "${APP_NAME}-${VERSION}-x64" )
  rm -rf "$DIST/.stage"
  log "已生成：$DIST/${APP_NAME}-${VERSION}-x64.tar.gz"
  log "已生成：$DIST/${APP_NAME}-${VERSION}-x64.zip"
}

# ---------------------------------------------------------------- AppDir
make_appdir() {
  local appdir="$DIST/AppDir"
  rm -rf "$appdir"
  mkdir -p "$appdir/usr/bin" "$appdir/usr/share/applications" "$appdir/usr/share/icons/hicolor"

  cp -r "$DIST/publish/." "$appdir/usr/bin/"
  cp "$DESKTOP" "$appdir/usr/share/applications/$APP_NAME.desktop"
  cp "$DESKTOP" "$appdir/$APP_NAME.desktop"

  for size in "${ICONS[@]}"; do
    local target="$appdir/usr/share/icons/hicolor/${size}x${size}/apps"
    mkdir -p "$target"
    cp "$ICON_DIR/$APP_NAME-$size.png" "$target/$APP_NAME.png"
  done

  cp "$ICON_DIR/$APP_NAME-256.png" "$appdir/$APP_NAME.png"
  echo "$appdir"
}

# ---------------------------------------------------------------- AppImage
build_appimage() {
  publish
  local appdir; appdir="$(make_appdir)"

  if ! command -v appimagetool >/dev/null 2>&1; then
    log "没找到 appimagetool，跳过 AppImage。安装方式："
    echo "  wget -O ~/.local/bin/appimagetool https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage"
    echo "  chmod +x ~/.local/bin/appimagetool"
    log "AppDir 已准备好：$appdir"
    return 0
  fi

  log "生成 AppImage"
  ARCH=x86_64 appimagetool "$appdir" "$DIST/${APP_NAME}-${VERSION}-x86_64.AppImage"
  log "已生成：$DIST/${APP_NAME}-${VERSION}-x86_64.AppImage"
}

# ---------------------------------------------------------------- deb
build_deb() {
  publish
  local pkg="$DIST/deb"
  rm -rf "$pkg"
  mkdir -p "$pkg/DEBIAN" "$pkg/opt/$APP_NAME" "$pkg/usr/bin" \
           "$pkg/usr/share/applications" "$pkg/usr/share/icons/hicolor"

  cp -r "$DIST/publish/." "$pkg/opt/$APP_NAME/"
  ln -s "/opt/$APP_NAME/$BIN_NAME" "$pkg/usr/bin/$BIN_NAME"
  # 兼容旧命令名：从 1.1.11 之前装过的用户照旧能用
  ln -s "/opt/$APP_NAME/$BIN_NAME" "$pkg/usr/bin/starfall-launcher"
  cp "$DESKTOP" "$pkg/usr/share/applications/$APP_NAME.desktop"

  for size in "${ICONS[@]}"; do
    local target="$pkg/usr/share/icons/hicolor/${size}x${size}/apps"
    mkdir -p "$target"
    cp "$ICON_DIR/$APP_NAME-$size.png" "$target/$APP_NAME.png"
  done

  # 依赖写清楚：Minecraft 客户端自己会 dlopen 这些，缺了就是在 GLFW 初始化那里崩
  cat > "$pkg/DEBIAN/control" <<EOF
Package: $APP_NAME
Version: $VERSION
Section: games
Priority: optional
Architecture: amd64
Maintainer: starfall <dev@starfallmc.top>
Installed-Size: $(du -sk "$pkg/opt/$APP_NAME" | cut -f1)
Depends: libgl1, libx11-6, libxrandr2, libxcursor1, libxi6, libopenal1, libfreetype6, libicu72 | libicu71 | libicu70 | libicu-dev, libssl3 | libssl1.1, fonts-noto-cjk | fonts-wqy-zenhei
Description: $DISPLAY_NAME
 第三方修改版，基于「星落 LaunCher」移植的 Linux Minecraft 启动器。
 支持原版与加载器版本的下载安装、实例管理、Java 自动探测。
EOF

  log "生成 deb"
  dpkg-deb --build --root-owner-group "$pkg" "$DIST/${APP_NAME}_${VERSION}_amd64.deb"
  log "已生成：$DIST/${APP_NAME}_${VERSION}_amd64.deb"
}

case "${1:-publish}" in
  publish)    publish ;;
  singlefile) build_singlefile ;;
  appimage)   build_appimage ;;
  deb)        build_deb ;;
  tarball)    build_tarball ;;
  all)        publish; build_singlefile; build_tarball; build_appimage; build_deb ;;
  *)          echo "用法：$0 [publish|singlefile|appimage|deb|tarball|all]"; exit 1 ;;
esac
