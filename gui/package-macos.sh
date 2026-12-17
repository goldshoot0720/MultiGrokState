#!/bin/bash
# Build a Finder-ready, self-contained Apple Silicon app into a new directory.
set -euo pipefail
cd "$(dirname "$0")/.."
out="${1:?Supply an output directory for MultiGrokState.app}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"
app="$out/MultiGrokState.app"
if [[ -e "$app" ]]; then
  echo "Choose a new output directory. $app already exists." >&2
  exit 1
fi
temp="$(mktemp -d "$out/.package.XXXXXX")"
trap 'rm -rf "$temp"' EXIT
contents="$temp/MultiGrokState.app/Contents"
cli="$contents/Resources/cli"
mkdir -p "$contents/MacOS" "$cli/bin" "$cli/src"
cp gui/MultiGrokState.app/Contents/Info.plist "$contents/"
cp gui/MultiGrokState.app/Contents/Resources/AppIcon.icns "$contents/Resources/"
version=$(node -p "require('./package.json').version")
dotnet publish gui/MultiGrokStateGui -c Release -r osx-arm64 --self-contained true \
  -p:Version="$version" -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:DebugType=None -p:DebugSymbols=false -o "$temp/publish"
install -m 755 "$temp/publish/MultiGrokStateGui" "$contents/MacOS/MultiGrokState"

# Package only the runtime sources and locked dependencies. Never copy an account directory.
cp package.json package-lock.json "$cli/"
cp bin/multigrokstate.js "$cli/bin/"
cp src/*.js "$cli/src/"
npm ci --prefix "$cli" --ignore-scripts --omit=dev --no-audit --no-fund
node_bin=$(node -p process.execPath)
case "$(lipo -archs "$node_bin")" in
  arm64) cp "$node_bin" "$contents/MacOS/node" ;;
  *arm64*) lipo "$node_bin" -thin arm64 -output "$contents/MacOS/node" ;;
  *) echo 'Use an Apple Silicon build of Node.js.' >&2; exit 1 ;;
esac
if otool -L "$contents/MacOS/node" | tail -n +2 | grep -Ev '^[[:space:]]+(/usr/lib/|/System/Library/)'; then
  echo 'Use a standalone Node.js distribution without external libraries.' >&2
  exit 1
fi
if [[ -n "${NODE_LICENSE:-}" ]]; then
  cp "$NODE_LICENSE" "$contents/Resources/Node-LICENSE.txt"
else
  curl -fsSL --retry 2 "https://raw.githubusercontent.com/nodejs/node/$(node -v)/LICENSE" -o "$contents/Resources/Node-LICENSE.txt"
fi
codesign --force --sign - "$contents/MacOS/node"
codesign --force --sign - "$temp/MultiGrokState.app"
codesign --verify --deep --strict "$temp/MultiGrokState.app"
GROK_HOME="$temp/probe" GROK_STATE_HOME="$temp/probe" "$contents/MacOS/node" "$cli/bin/multigrokstate.js" list --json | grep -qx '\[\]'
mv "$temp/MultiGrokState.app" "$app"
echo "$app"
