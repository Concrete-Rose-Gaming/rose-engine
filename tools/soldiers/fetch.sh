#!/usr/bin/env bash
# Fetch what build.py needs into tools/soldiers/.cache (or the folder given), about 130 MB:
#   MakeHuman's base mesh, targets, skeleton and weights (CC0): github.com/makehumancommunity/makehuman
#   four CMU motion-capture takes (free for any use): github.com/una-dinosauria/cmu-mocap
# Mixamo's rifle animations can't be fetched or handed out, only used: download the "Pro Rifle Pack" and the
# "Basic Shooter Pack" from mixamo.com (FBX), unzip them into .cache/mixamo (or set MIXAMO_DATA). Without them
# build.py makes the clips from the CMU takes instead.
set -euo pipefail
out=${1:-$(cd "$(dirname "$0")" && pwd)/.cache}
mkdir -p "$out"
if [ ! -f "$out/makehuman/makehuman/data/3dobjs/base.obj" ]; then
  git clone --filter=blob:none --no-checkout --depth 1 https://github.com/makehumancommunity/makehuman "$out/makehuman"
  git -C "$out/makehuman" sparse-checkout set --no-cone \
    /makehuman/data/3dobjs /makehuman/data/eyes /makehuman/data/rigs /makehuman/data/targets /makehuman/data/modifiers
  git -C "$out/makehuman" checkout
fi
if [ ! -f "$out/cmu-mocap/data/136/136_09.bvh" ]; then
  git clone --filter=blob:none --no-checkout --depth 1 https://github.com/una-dinosauria/cmu-mocap "$out/cmu-mocap"
  git -C "$out/cmu-mocap" sparse-checkout set --no-cone \
    /data/007/07_01.bvh /data/009/09_01.bvh /data/077/77_02.bvh /data/136/136_09.bvh
  git -C "$out/cmu-mocap" checkout
fi
mkdir -p "$out/mixamo"
echo "MH_DATA=$out/makehuman/makehuman/data CMU_DATA=$out/cmu-mocap/data MIXAMO_DATA=$out/mixamo python3 $(dirname "$0")/build.py OUT_DIR"
