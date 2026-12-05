#!/usr/bin/env bash
# Iterates over every tool folder in tools/dos/*, builds its artifacts in WSL,
# and stages them into artifacts/dos-tree/ matching the DOS disk layout (8.3).
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
DOS_DIR="$ROOT/tools/dos"
TREE_DIR="$ROOT/artifacts/dos-tree"
FLOPPY_DIR="$ROOT/artifacts/dos-floppies"

export WATCOM="${WATCOM:-$HOME/watcom}"
export PATH="$WATCOM/binl64:$PATH"
export INCLUDE="$WATCOM/h"

rm -rf "$TREE_DIR" "$FLOPPY_DIR"
mkdir -p "$TREE_DIR" "$FLOPPY_DIR"

validate_8_3() {
  local rel="$1"
  IFS='/' read -ra parts <<<"$rel"
  for part in "${parts[@]}"; do
    local base="${part%%.*}"
    local ext=""
    [[ "$part" == *.* ]] && ext="${part#*.}"
    if [[ "$part" == *.*.* ]] || [[ ${#base} -lt 1 ]] || [[ ${#base} -gt 8 ]] || [[ ${#ext} -gt 3 ]]; then
      echo "ERROR: '$rel' violates DOS 8.3 naming (segment '$part')" >&2
      exit 1
    fi
    if [[ ! "$part" =~ ^[A-Z0-9_.\-]+$ ]]; then
      echo "ERROR: '$rel' must be uppercase ASCII 8.3 (segment '$part')" >&2
      exit 1
    fi
  done
}

built_count=0
staged_count=0

for dir in "$DOS_DIR"/*/; do
  name="$(basename "$dir")"
  [[ "$name" == "lib" ]] && continue
  [[ -f "$dir/build.sh" ]] || continue

  echo "=== Building tools/dos/$name ==="
  if [[ "$name" == "mcgatest" ]]; then
    bash "$dir/build.sh" "$FLOPPY_DIR"
  else
    bash "$dir/build.sh"
  fi
  built_count=$((built_count + 1))

  if [[ -f "$dir/install.txt" ]]; then
    while IFS= read -r raw_line || [[ -n "$raw_line" ]]; do
      line="${raw_line%%#*}"
      line="$(echo "$line" | xargs)"
      [[ -z "$line" ]] && continue
      src="${line%%->*}"
      dst="${line#*->}"
      src="$(echo "$src" | xargs)"
      dst="$(echo "$dst" | xargs)"
      validate_8_3 "$dst"
      src_file="$dir/$src"
      if [[ ! -f "$src_file" ]]; then
        echo "ERROR: missing built artifact '$src_file' declared in $name/install.txt" >&2
        exit 1
      fi
      mkdir -p "$TREE_DIR/$(dirname "$dst")"
      cp -f "$src_file" "$TREE_DIR/$dst"
      staged_count=$((staged_count + 1))
    done < "$dir/install.txt"
  fi
done

echo "DONE: built $built_count tools, staged $staged_count artifacts into artifacts/dos-tree/"
