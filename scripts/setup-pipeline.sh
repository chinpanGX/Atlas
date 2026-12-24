#!/usr/bin/env bash
# マスタデータの生成ツールを取得してビルドする。使い方: make pipeline-setup
set -euo pipefail
cd "$(dirname "$0")/.."

repo=https://github.com/chinpanGX/master-data-pipeline.git
commit=73a4f3a6711c69542a18c2efb1edf83a6695db8a
dir=master-data-pipeline
dotnet="${DOTNET:-C:/Program Files/dotnet/dotnet.exe}"

# .gitの有無で見る。空のフォルダで git -C を使うと、このリポジトリを操作してしまう
if [ ! -e "$dir/.git" ]; then
  git clone --quiet "$repo" "$dir"
fi

# 作業中の変更を消さないように、何か変える前に止まる
status=$(git -C "$dir" status --porcelain)
if [ -n "$status" ]; then
  echo "$dir にコミットしていない変更がある" >&2
  exit 1
fi
# 場所を絞らないと、stashも数えてしまう
refs=$(git -C "$dir" for-each-ref --contains HEAD refs/heads refs/remotes refs/tags)
if [ -z "$refs" ]; then
  echo "$dir のHEADを含むブランチもタグも無い" >&2
  exit 1
fi

git -C "$dir" cat-file -e "$commit^{commit}" 2>/dev/null || git -C "$dir" fetch --quiet origin
if [ "$(git -C "$dir" rev-parse HEAD)" != "$commit" ]; then
  git -C "$dir" checkout --quiet --detach "$commit"
fi

cp Shared/master-data/pipeline-config.yaml "$dir/config.yaml"

# Unity付属の.NET 8が先に見つかるとビルドできないので、指定の.NETを優先する。
# PATHは:区切りなので、C:/ の形はcygpathで直す
dotnet_dir=$(dirname "$dotnet")
if command -v cygpath >/dev/null; then
  dotnet_dir=$(cygpath -u "$dotnet_dir")
fi
export PATH="$dotnet_dir:$PATH"
cd "$dir"
./build.sh tools
