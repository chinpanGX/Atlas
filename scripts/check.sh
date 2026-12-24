#!/usr/bin/env bash
# 変更した場所に関係する確認だけを実行する。使い方: make check [CHECK_BASE=<比べるブランチ>]
set -uo pipefail
cd "$(dirname "$0")/.."

base_ref="${1:-origin/develop}"
if ! base=$(git merge-base "$base_ref" HEAD); then
  echo "比べる元が見つからない: $base_ref" >&2
  exit 2
fi

# コミットしていない変更と、まだ追加していないファイルも対象にする(コミットの前に確かめられるように)。
# 名前を変えたファイルは、元の場所の確認も要るため、削除と追加に分けて数える
if ! changed=$(git -c core.quotepath=false diff --name-only --no-renames "$base" &&
  git -c core.quotepath=false ls-files --others --exclude-standard); then
  exit 2
fi

touched() { grep -qE "$1" <<<"$changed"; }

# 対応は .github/workflows/*.yml の paths と同じにする。
# 早く終わるものから順に並べる。並列にしないのは、時間制限のある対戦のテストが負荷で落ちるのを防ぐため
targets=()
touched '^(Shared/proto/|buf\.yaml$|\.github/workflows/proto\.yml$)' && targets+=(check-proto)
touched '^(BattleServer/|Shared/(BattleCore|BattleContracts|proto)/|\.editorconfig$|\.github/workflows/battle-server\.yml$)' && targets+=(check-battle)
touched '^(Server/|Shared/proto/|Shared/errors\.toml$|\.github/workflows/server\.yml$)' && targets+=(check-server)

failed=()
for target in "${targets[@]}"; do
  echo "== $target"
  "${MAKE:-make}" --no-print-directory "$target" || failed+=("$target")
done

echo "== 結果"
if [ ${#targets[@]} -eq 0 ]; then
  echo "対象なし"
else
  echo "実行: ${targets[*]}"
fi
if touched '^(Client/|Shared/(BattleCore|BattleContracts)/)'; then
  echo "未確認: Unity(Unityのコンパイルとテストは、このコマンドでは確かめない)"
fi
if [ ${#failed[@]} -gt 0 ]; then
  echo "失敗: ${failed[*]}"
  exit 1
fi
