#!/bin/sh
# Measures the probe's occupied bandwidth with the probe renderer and table of another branch, over this tree.
# usage: probe-lab.sh [ref] [outdir]    (ref defaults to origin/feat/158-probe-groundwork, outdir to ./probe-out)
# PREPARE_ONLY=<dir> makes the combined tree in <dir> and stops, for building on another machine.
set -eu
ref=${1:-origin/feat/158-probe-groundwork}
out=$(mkdir -p "${2:-probe-out}" && cd "${2:-probe-out}" && pwd)
root=$(git -C "$(dirname "$0")" rev-parse --show-toplevel)
dir=${PREPARE_ONLY:-$(mktemp -d)}
mkdir -p "$dir"
(cd "$root" && git ls-files -z | xargs -0 tar cf -) | (cd "$dir" && tar xf -)
for f in ProbeSymbols.cs ProbeRenderer.cs Tables/link-probe.txt; do
    git -C "$root" show "$ref:src/M0LTE.OfdmFm/$f" > "$dir/src/M0LTE.OfdmFm/$f"
done
project="$dir/src/M0LTE.OfdmFm/M0LTE.OfdmFm.csproj"
grep -q link-probe "$project" ||
    sed -i 's|^\( *\)<EmbeddedResource Include="Tables/link-training.txt".*|&\n\1<EmbeddedResource Include="Tables/link-probe.txt" LogicalName="link-probe.txt" />|' "$project"
echo "probe from $(git -C "$root" rev-parse "$ref")"
[ -n "${PREPARE_ONLY:-}" ] && exit 0
cd "$dir"
dotnet build tests/M0LTE.OfdmFm.Tests -c Release --disable-build-servers -p:UseSharedCompilation=false
SM_CAP_LAB=1 SM_CAP_LAB_DIR="$out" tests/M0LTE.OfdmFm.Tests/bin/Release/net10.0/M0LTE.OfdmFm.Tests -class M0LTE.OfdmFm.Tests.CapProbeLabTests
