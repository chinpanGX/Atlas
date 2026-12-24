# デイリーミッション

日付: 2026-12-25

1日ごとに切り替わるミッションを足す。プレイヤーは、ログイン、対戦、スカウトでミッションを進める。達成したミッションの報酬を、画面で受け取る。

目的は、難しい題材で Rust の APIサーバーの実装を学ぶことである。`Server/` の手書きのコードは利用者が書く。
Claude は、`.proto`、業務エラー、マスターデータ、Client、wiki を書く。

ログインボーナスは、ミッションの1件(「ログインする」)として作る。

進める順番は、技マシン、ミッション、管理画面である。この計画は2番目である。

| 文書 | 中身 |
|---|---|
| [確定事項.md](確定事項.md) | 決まったこと(実装の根拠) |
| [未確定事項.md](未確定事項.md) | 決まっていないこと(実装しない) |
| [実装設計.md](実装設計.md) | 作り方と、検証のテストケース |

関連:

- [ゲーム紹介](../../wiki/features/index.md)(「対象外にしたもの」にデイリーミッションがある)
- [所持データの差分](../../wiki/conventions/player-diff.md)
- [所持リソース(アイテム)](../../wiki/conventions/items.md)
- [内部API](../../wiki/server/internal-api.md)
- [ゲームログ](../../wiki/server/game-log.md)
- [DB](../../wiki/db/index.md)
- [マスターデータのテーブル](../../wiki/master-data/tables.md)
- [報酬額のバランス(#37)](https://github.com/chinpanGX/Atlas/issues/37)
- [対戦結果の見せ方(#40)](https://github.com/chinpanGX/Atlas/issues/40)
- [バトル拡張 段階1の計画](../2026-12-24-battle-effects-core/README.md)
- [プレゼントボックスの計画](../2026-12-25-present-box/README.md)(ミッションの報酬は、プレゼントボックスに届けない。所持アイテムに直接加える。確定事項の MS-27 で決めた)
