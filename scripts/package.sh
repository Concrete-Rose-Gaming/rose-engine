#!/usr/bin/env bash
# Everything a player or tester needs for one platform, in one folder and one archive:
# Rose Editor, and the engine's samples: the Sandbox client, the Model Viewer and the dedicated server.
# No .NET install is needed: the samples are Native AOT, the editor is self-contained (scripts/publish-editor.sh).
#   scripts/package.sh win-x64      on Windows (Git Bash), with Visual Studio's C++ tools
#   scripts/package.sh macos        on a Mac with Xcode's command line tools; universal (Apple silicon + Intel) apps
#   scripts/package.sh linux-x64    on Linux
# Native AOT can't cross-build between operating systems, so run it on the one it is for.
# Content must be compiled already (scripts/build-content.sh, build-modelviewer-content.sh and build-editor-content.sh); it is the same
# on every platform, so CI compiles it once on Linux.
# Output: artifacts/rose-<platform>/ and artifacts/rose-<platform>.zip (.tar.gz on Linux).
# Note for editors: macOS ships bash 3.2.
set -euo pipefail
cd "$(dirname "$0")/.."
platform="${1:?usage: scripts/package.sh win-x64|macos|linux-x64}"
name="rose-$platform"
version="$(sed -n 's|.*<Version>\(.*\)</Version>.*|\1|p' Directory.Build.props)"
out="artifacts/$name"
work="artifacts/package-$platform"

for game in Sandbox ModelViewer; do
  [[ -f "games/$game/Built/manifest.bin" ]] || { echo "games/$game/Built is missing: run scripts/build-content.sh and scripts/build-modelviewer-content.sh first" >&2; exit 1; }
done
[[ -f src/Rose.Editor/Built/manifest.bin ]] || { echo "src/Rose.Editor/Built is missing: run scripts/build-editor-content.sh first" >&2; exit 1; }
rm -rf "$out" "$work" "$out.zip" "$out.tar.gz"
mkdir -p "$out"

publish() { # rid
  for game in Sandbox ModelViewer; do
    dotnet publish "games/$game" -c Release -r "$1" -p:MixerRid="$1" -p:RoseStatic=true -p:RoseTools=false -o "$work/$1/$game" -nologo
  done
  dotnet publish games/Sandbox.Server -c Release -r "$1" -o "$work/$1/server" -nologo
}

copy_games() { # rid: every executable at the top of the folder, where people look for it; content in Built/<game>
  local game from
  mkdir -p "$out/Built"
  for game in Sandbox ModelViewer; do
    from="$work/$1/$game"
    mv "$from/Built" "$out/Built/$game"
    rm -rf "$from"/*.pdb "$from"/*.dbg "$from"/libSDL3.so.*
    cp -R "$from/." "$out/"
  done
  from="$work/$1/editor"
  mv "$from/Built/Editor" "$out/Built/Editor"
  rm -r "$from/Built"
  cp -R "$from/." "$out/"
}

readme() { # file name, how to start things
  cat >"$out/$1" <<TXT
Rose Engine $version

Keep everything in this folder together: the programs need the files next to them.

$2

RoseEditor      Make games: start here. Choose New project, then press Play.

The engine's sample programs:
Sandbox         The engine's 2D test game. WASD moves, Space waves, Esc quits.
ModelViewer     Shows animated 3D models with lighting and shadows.
sandbox-server  The multiplayer server. It has no window: run it from a terminal.
TXT
}

plist() { # executable, display name, bundle id, bundle folder
  cat >"$4/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleExecutable</key><string>$1</string>
  <key>CFBundleIdentifier</key><string>$3</string>
  <key>CFBundleName</key><string>$2</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$version</string>
  <key>CFBundleVersion</key><string>1</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST
}

link_mixer() { # folder: SDL_mixer looks for SDL under a name of its own; point it at the file beside it (before signing)
  install_name_tool -change @rpath/libSDL3.0.dylib @loader_path/libSDL3.dylib "$1/libSDL3_mixer.dylib"
}

make_editor_app() { # Apple silicon only: a self-contained .NET file can't be merged with lipo
  local app="$out/RoseEditor.app/Contents" from="$work/osx-arm64/editor"
  mkdir -p "$app/MacOS" "$app/Resources"
  mv "$from/Built" "$app/Resources/Built"
  cp -R "$from/." "$app/MacOS/"
  plist RoseEditor "Rose Editor" com.concreterosegaming.rose.editor "$app"
  link_mixer "$app/MacOS"
  link_mixer "$app/Resources/Built/Editor/Player"
  local file
  for file in "$app"/MacOS/*.dylib "$app"/Resources/Built/Editor/Player/*.dylib "$app/Resources/Built/Editor/Player/RosePlayer"; do
    codesign --force --sign - "$file"
  done
  codesign --force --sign - "$out/RoseEditor.app"
  codesign --verify --deep --strict "$out/RoseEditor.app"
}

make_app() { # game, display name, bundle id
  local app="$out/$1.app/Contents"
  mkdir -p "$app/MacOS" "$app/Resources"
  local file
  for file in "$1" libSDL3.dylib libSDL3_mixer.dylib; do
    lipo -create "$work/osx-arm64/$1/$file" "$work/osx-x64/$1/$file" -output "$app/MacOS/$file"
  done
  chmod +x "$app/MacOS/$1"
  link_mixer "$app/MacOS"
  cp -R "$work/osx-arm64/$1/Built" "$app/Resources/Built"
  plist "$1" "$2" "$3" "$app"
  # Ad-hoc signature: Apple silicon refuses unsigned code. Not notarized, so Gatekeeper still asks on first launch.
  codesign --force --sign - "$app/MacOS/libSDL3.dylib" "$app/MacOS/libSDL3_mixer.dylib"
  codesign --force --sign - "$out/$1.app"
  codesign --verify --deep --strict "$out/$1.app"
}

case "$platform" in
  macos)
    publish osx-arm64
    publish osx-x64
    scripts/publish-editor.sh osx-arm64 "$work/osx-arm64/editor"
    make_editor_app
    make_app Sandbox "Rose Sandbox" com.concreterosegaming.rose.sandbox
    make_app ModelViewer "Rose Model Viewer" com.concreterosegaming.rose.modelviewer
    lipo -create "$work/osx-arm64/server/sandbox-server" "$work/osx-x64/server/sandbox-server" -output "$out/sandbox-server"
    chmod +x "$out/sandbox-server"
    codesign --force --sign - "$out/sandbox-server"
    readme "READ ME.txt" "Open RoseEditor (it needs a Mac with Apple silicon). The first time, macOS blocks it: go to System Settings,
Privacy & Security, and choose Open Anyway."
    ditto -c -k --keepParent "$out" "$out.zip"
    ;;
  win-*)
    publish "$platform"
    scripts/publish-editor.sh "$platform" "$work/$platform/editor"
    copy_games "$platform"
    cp "$work/$platform/server/sandbox-server.exe" "$out/"
    readme "READ ME.txt" "Double-click RoseEditor.exe. If Windows warns about an unknown app,
choose More info, then Run anyway."
    # Windows' own tar: PowerShell 5's Compress-Archive writes backslashes in the zip, which other systems misread.
    (cd artifacts && "$SYSTEMROOT/System32/tar.exe" -a -cf "$name.zip" "$name")
    ;;
  linux-*)
    publish "$platform"
    scripts/publish-editor.sh "$platform" "$work/$platform/editor"
    copy_games "$platform"
    cp "$work/$platform/server/sandbox-server" "$out/"
    readme "READ ME.txt" "Double-click RoseEditor. If nothing opens, open a terminal in this folder and run ./RoseEditor
It needs Linux Mint 22, Ubuntu 24.04, Debian 13, Fedora 39 or newer, and a graphics card with Vulkan."
    # tar, because not every unzip program keeps files executable.
    tar -C artifacts -czf "$out.tar.gz" "$name"
    ;;
  *) echo "unknown platform $platform" >&2; exit 2 ;;
esac
rm -rf "$work"
du -sh "$out"/* "$out".*
