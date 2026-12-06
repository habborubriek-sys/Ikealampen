#!/bin/sh
# Zet de gebouwde exe + latest.json in de repository. Gebruik: ./release.sh 1.3.1 "notities"
set -e
VER="$1"; NOTES="$2"; REPO=/home/claude/ikealampen
mkdir -p $REPO/release
cp IkeaLampen.exe $REPO/release/IkeaLampen.exe
SHA=$(sha256sum IkeaLampen.exe | cut -d' ' -f1)
python3 -c "import json,sys; json.dump({'version':sys.argv[1],'notes':sys.argv[2],'url':'https://raw.githubusercontent.com/habborubriek-sys/Ikealampen/main/release/IkeaLampen.exe','sha256':sys.argv[3]}, open(sys.argv[4],'w'), ensure_ascii=False, indent=2)" "$VER" "$NOTES" "$SHA" $REPO/release/latest.json
cp src/*.cs $REPO/src/; cp build.sh release.sh $REPO/
