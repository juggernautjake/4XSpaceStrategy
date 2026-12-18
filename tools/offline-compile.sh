#!/bin/sh
# Compile Assembly-CSharp outside the Editor with Unity's own Roslyn, against this project's Library refs.
# Usage: sh tools/offline-compile.sh [ROOT]   (ROOT = a worktree or the project; default: the project)
# Prints only errors (and the count). Needs the main project's Library (open Unity once).
P="C:/Users/jacob/Jacob Maddux/04-games/4x-space-strategy"
ROOT="${1:-$P}"
R="$P/Library/Bee/artifacts/1900b0aE.dag/Assembly-CSharp.rsp"
OUT="$(cygpath -m "$(mktemp -d)")"
RSP="$OUT/a.rsp"
grep -v '^"Assets/' "$R" | grep -v '^-out:\|^-refout:\|^-analyzer:\|^-pdb\|^-doc\|^-generatedfilesout' \
  | sed "s#\"Library/#\"$P/Library/#g" > "$RSP"
echo "-out:\"$OUT/A.dll\"" >> "$RSP"
echo "-nowarn:CS0162,CS0168,CS0219,CS0414,CS0649,CS0169,CS0067,CS0618,CS0612,CS0105,CS8321" >> "$RSP"
(cd "$ROOT" && find Assets -name "*.cs" -not -path "*/Editor/*" | grep -v "Assets/TextMesh Pro" | sed 's/.*/"&"/') >> "$RSP"
cd "$ROOT" && dotnet "C:/Program Files/Unity/Hub/Editor/6000.2.7f2/Editor/Data/DotNetSdkRoslyn/csc.dll" -noconfig "@$RSP" > "$OUT/log.txt" 2>&1
grep ': error' "$OUT/log.txt" | head -60
echo "errors: $(grep -c ': error' "$OUT/log.txt")"
rm -rf "$OUT"
