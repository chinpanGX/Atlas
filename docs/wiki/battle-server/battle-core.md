---
title: "バトルの計算(Atlas.BattleCore)"
status: current
area: battle-server
related: [features/battle, battle-server/battle-flow, battle-server/testing-and-bot, master-data/tables]
code: [Shared/BattleCore/Runtime, BattleServer/Battle/LoadoutBuilder.cs, BattleServer/Battle/MoveEffectFactory.cs, BattleServer/Battle/MasterDatabaseFactory.cs, Client/AtlasUnityProject/Assets/Scripts/MasterData/PachimonStatCalculator.cs]
updated: 2026-12-25
---

# バトルの計算(Atlas.BattleCore)

バトルサーバーのダメージ計算・ターン処理。Client も、通信契約(`Atlas.BattleContracts`)が使う型(`EffectivenessResult`・`BattleEndReason`)のために同じソースをコンパイルする。

## 依存と入口

- `UnityEngine`・MagicOnion・通信の型・マスターデータの生成型のどれにも依存しない。自前の最小の型(`ElementType`、`MoveCategory`、
  `ParticipantStats`、`MoveData` 等)だけを持つ
- マスタ + 所持データ(ステータスポイント)から BattleCore の型への変換は、呼び出し側が持つ(バトルサーバーの `LoadoutBuilder`)
- 乱数は `IRandomSource`、タイプ相性は `ITypeChart` で外から渡す(テストで固定値に差し替えるため。[テストとボット](testing-and-bot.md))
- 入口は `BattleEngine.ProcessTurn(state, player1 の行動, player2 の行動, typeChart, random)` だけ。行動が無い(時間切れ・強制交代を待つ側)側は `null` を渡す

## 内部の構造

CEDEC 2026 のポケモン・バトルシステムの講演にある考え方を採る。処理は、再利用できる単位(Section)の階層に分ける。
技ごとの個別の効果は、効果の部品として足す([効果の部品](#効果の部品))。

```
ターン処理
├─ 強制交代の確認         前のターンに瀕死になった側に交代を求める
├─ 行動順の決定           交代 > 技。技どうしは優先度、すばやさの順。同じならランダム(TurnResolver)
└─ 行動の実行(行動順に)
    ├─ 交代
    └─ 技
        ├─ 命中判定
        ├─ ダメージ(相性 → 急所 → 攻撃力・防御力の決定 → 算出。DamageCalculator)
        └─ 瀕死の確認       選出が全員瀕死なら決着
```

## 起きたこと

`ProcessTurn` が返す `TurnResult.Actions` は、行動ごとの `ActionLog` の一覧。`ActionLog` は、その行動で起きたことを
`BattleEvent` の一覧として起きた順に持つ。1つの行動で複数のことが起きても、順番どおりに伝えられる。
対象を持つイベントは、選出の枠番号を持つ。受け取る側は、場にいるパチモンを推測しなくてよい。

| 行動 | イベント(起きた順) |
|---|---|
| 技が当たった | `MoveUsedEvent`、`MoveDamagedEvent`、倒れたら `FaintedEvent` |
| 技が外れた | `MoveUsedEvent`、`MoveMissedEvent` |
| 技の相性が0倍 | `MoveUsedEvent`、`NoEffectEvent` |
| 変化技が当たった | `MoveUsedEvent` |
| 交代 | `SwitchedInEvent` |
| 時間切れ | `CouldNotActEvent` |
| 強制交代ターンで行動しなかった | なし(`Kind` が `Skip` の `ActionLog` だけ) |
| 行動の前に倒れた(時間切れの側が倒れたときも含む) | なし(同上) |

決着したら、まだ処理していない行動は `Actions` に入れない。行動が無い側の `Skip` は、決着した後でも入れる。

## 効果の部品

```
IBattleEffect                    効果の部品の印
└─ ICriticalStageModifier        急所ランクを決める場面
     └─ RaiseCriticalStageEffect 急所ランクを上げる
```

- `MoveData` は、優先度 `Priority` と効果の部品の一覧 `Effects` を持つ
- 部品がどの場面で効くかは、場面ごとの interface で表す。計算の各場面は、その interface を持つ部品だけを順に呼ぶ
- 場面の interface は、今は急所ランクの決定だけ。ほかの場面は、使う効果と一緒に足す
- どの技がどの部品を使うかは、マスタの `move_effects` に書く([マスターデータのテーブル](../master-data/tables.md))。部品への変換は
  バトルサーバーの `MoveEffectFactory` が行う。BattleCore をマスタの型に依存させないため
- バトルサーバーは、起動時に全部の技を変換する。未対応の効果と範囲外の値は、起動の失敗にする
- `MoveData` は record なので、`Effects` は参照で比べる。効果が無い技は、既定の空配列(`Array.Empty`)のままにする
- 天候・特性・持ち物は、まだ無い

## 計算

```
命中:     1〜100 の乱数 <= 技の命中率
急所:     1〜分母 の乱数 == 1(分母は急所ランクで決まる)
ダメージ: 基本の値 = floor(floor(floor(2 * 50 / 5 + 2) * 威力 * A / D) / 50 + 2)
          基本の値 → 急所 → 乱数 → タイプ一致 → タイプ相性 の順に掛け、掛けるたびに切り捨てる
能力:     HP     = floor(2 * 種族値 * 50 / 100) + 50 + 10 + ステータスポイント
          HP 以外 = floor(2 * 種族値 * 50 / 100) + 5 + ステータスポイント
```

### ダメージ

- A/D は、物理技ならこうげき/ぼうぎょ、特殊技ならとくこう/とくぼう
- 急所は1.5倍。乱数は85〜100の整数を引き、100で割る。タイプ一致は1.5倍。タイプ相性は0/0.5/1/2倍(2タイプなら2回かけ合わせる)
- 相性が0倍なら、急所と乱数を引かずにダメージ0にする。それ以外で結果が1未満なら、1にする

| 急所ランク | 急所になる確率 |
|---|---|
| 0 | 1/24 |
| 1 | 1/8 |
| 2 | 1/2 |
| 3以上 | 必ず急所(乱数を引かない) |

### 能力

- レベルは50で固定
- ステータスポイント(合計64)は、種族値から計算した値にそのまま足す([パーティ編成・育成](../features/party-training.md))。本家の努力値の
  `floor(努力値 / 4)` の項は、最大252を前提にした式なので外した。内部 API の型名(`EffortValues`)は努力値のころのまま
- 性格の補正は無い(マスタに性格が無いため)
- レベル50の固定値と能力の式は、バトルサーバーの `LoadoutBuilder` と、Client の `PachimonStatCalculator`(画面表示用。ポイントは省略でき、
  今の呼び出し元は渡していない)の2か所にある([#42](https://github.com/chinpanGX/Atlas/issues/42))

### 技

- PP: 技を選んだ時点で1減る(外れても減る)。PP が0の技を渡されると `ArgumentException` にする(呼び出し側が送らせない前提。Client は押せなくし、
  バトルサーバーは受け付けない)
- 変化技は、今は当たっても何も起きない
