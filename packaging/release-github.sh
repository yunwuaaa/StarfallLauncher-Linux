#!/usr/bin/env bash
# 把 dist/ 下的发布产物推到 GitHub Releases。
#
#   ./packaging/release-github.sh <owner/repo>        # 例如 someone/StarfallLauncher-Linux
#   ./packaging/release-github.sh <owner/repo> --draft
#
# 依赖：gh（GitHub CLI）已登录，gh auth status 能看到账号。
set -euo pipefail

VERSION="1.1.12"
TAG="v${VERSION}"
TITLE="StarfallLauncher-Linux v${VERSION}（SFL-Linux）"

REPO="${1:-}"
if [[ -z "$REPO" ]]; then
  cat >&2 <<'EOF'
用法: ./packaging/release-github.sh <owner/repo> [--draft]

  owner/repo   目标仓库，例如 someone/StarfallLauncher-Linux
  --draft      先建成草稿，确认无误再到网页上发布
EOF
  exit 1
fi

EXTRA=()
if [[ "${2:-}" == "--draft" ]]; then EXTRA+=(--draft); fi

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

ASSETS=(
  "dist/starfalllauncher-linux-${VERSION}-x64"
  "dist/starfalllauncher-linux_${VERSION}_amd64.deb"
  "dist/starfalllauncher-linux-${VERSION}-x64.tar.gz"
  "dist/starfalllauncher-linux-${VERSION}-x64.zip"
  "dist/starfalllauncher-linux-${VERSION}-src.tar.gz"
  "dist/SHA256SUMS.txt"
)

for f in "${ASSETS[@]}"; do
  if [[ ! -f "$f" ]]; then
    echo "缺少产物: $f" >&2
    echo "先跑 ./packaging/build.sh all 并打源码包。" >&2
    exit 1
  fi
done

echo "目标仓库: $REPO"
echo "标签:     $TAG"
for f in "${ASSETS[@]}"; do printf '  %-56s %s\n' "$f" "$(du -h "$f" | cut -f1)"; done

gh release create "$TAG" "${ASSETS[@]}" \
  --repo "$REPO" \
  --title "$TITLE" \
  --notes-file "fx.md" \
  --latest \
  "${EXTRA[@]}"

echo
echo "完成。GitHub 会给每个附件生成永久下载地址，形如："
echo "  https://github.com/${REPO}/releases/download/${TAG}/<文件名>"
