# サブモジュールを外して、ワークツリーを作れるようにする

日付: 2026-12-25

Atlasにはサブモジュールが2つある。そのため`worktree-pool`スキルでワークツリーを作れず、並行する作業のたびに別のcloneを作っている。
この計画では、サブモジュールを2つとも外す。

あわせて、`master-data-pipeline`の`config.yaml`を作り直し、Atlasでコミットする。このファイルはcloneしても手に入らず、無いとマスターデータを生成できない。

| サブモジュール | 変更後 |
|---|---|
| `UnityScreenNavigator` | Clientの`manifest.json`から、gitのURLとタグで参照する |
| `master-data-pipeline` | `make pipeline-setup`が、同じ場所に決まったコミットをcloneする |

| 文書 | 中身 |
|---|---|
| [確定事項.md](確定事項.md) | 決まったこと(実装の根拠) |
| [未確定事項.md](未確定事項.md) | 決まっていないこと(実装しない) |
| [実装設計.md](実装設計.md) | 作り方と、検証のテストケース |

関連:

- [開発環境ガイド](../../wiki/development.md)
- [マスターデータ](../../wiki/master-data/index.md)
- [ハーネスの計画](../2026-12-24-harness/README.md)(AH-25が、別のcloneを使う決定)
- [master-data-pipeline](https://github.com/chinpanGX/master-data-pipeline)
- [UnityScreenNavigatorのフォーク](https://github.com/chinpanGX/UnityScreenNavigator)
