#!/bin/sh
# Builds the user guide: each .md page in this folder becomes an .html page in OUT (default _site).
# Needs pandoc. Run from anywhere: site/build.sh [OUT]
set -eu
here=$(cd "$(dirname "$0")" && pwd)
out=${1:-"$here/_site"}
rm -rf "$out"
mkdir -p "$out"
for page in "$here"/*.md; do
  name=$(basename "$page" .md)
  pandoc --from markdown+pipe_tables-smart --to html5 --no-highlight \
    --template "$here/template.html" --output "$out/$name.html" "$page"
done
cp "$here/site.css" "$out/"
echo "built $(ls "$out"/*.html | wc -l) pages in $out"
