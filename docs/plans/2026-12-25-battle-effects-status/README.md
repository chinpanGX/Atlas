# バトル拡張 段階2: 能力変化、状態異常、技の追加効果

日付: 2026-12-25 / issue: [#49](https://github.com/chinpanGX/Atlas/issues/49)

段階1で作った土台(起きたことの一覧、効果の部品、`move_effects`)に、能力変化、状態異常、技の追加効果を載せる。
今ある技に効果を割り当て、変化技などの新しい技を35個足す。

ルールは[仕様](../2026-12-25-battle-rules-spec/仕様.md)で確定している。この計画は、作り方と、仕様に書いていない細部を決める。

| 段階 | 追加するもの |
|---|---|
| 1(済み) | 計算と通信の作り直し、先制技、急所率 |
| **2(この計画)** | 能力変化、状態異常、ひるみ、こんらん、追加効果、回復、HP吸収、反動、連続技、まもる、わるあがき、ボットの技の選び方 |
| 3 | 天候、フィールド、場の効果、交代する技、縛る技、みがわり、ためる技、特性 |
| 4 | 持ち物、性格、能力の式、ステータスポイントの上限 |

| 文書 | 中身 |
|---|---|
| [確定事項.md](確定事項.md) | 決まったこと(実装の根拠) |
| [未確定事項.md](未確定事項.md) | 決まっていないこと(実装しない) |
| [実装設計.md](実装設計.md) | 作り方、作業の表、検証のテストケース |

関連:

- [対戦ルールの仕様](../2026-12-25-battle-rules-spec/仕様.md)
- [段階1の計画](../2026-12-24-battle-effects-core/README.md)
- [バトルの計算](../../wiki/battle-server/battle-core.md)、[通信契約](../../wiki/battle-server/contracts.md)、[対戦画面](../../wiki/client/battle-screen.md)
- 技の効果の資料(2026-12-25に読んだ。どれもGameWithの「ポケモンチャンピオンズ」): [物理技](https://gamewith.jp/pokemon-champions/546502)、[特殊技](https://gamewith.jp/pokemon-champions/546503)、[変化技](https://gamewith.jp/pokemon-champions/546504)、[状態異常](https://gamewith.jp/pokemon-champions/546478)
