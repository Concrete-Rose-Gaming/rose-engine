#!/usr/bin/env bash
# How long the engine's heavy work takes, next to what it took before (tests/Rose.Benchmarks/baseline.json).
#   scripts/benchmark.sh             all of it, in about 15 seconds
#   scripts/benchmark.sh walkers     only what has this in its name
#   scripts/benchmark.sh --check     fail when something takes twice as long, or makes a quarter more garbage
#   scripts/benchmark.sh --save      these numbers are the ones to compare with from now on
set -euo pipefail
cd "$(dirname "$0")/.."
dotnet build tests/Rose.Benchmarks -c Release -v q -nologo -clp:ErrorsOnly
exec dotnet tests/Rose.Benchmarks/bin/Release/net10.0/Rose.Benchmarks.dll "$@"
