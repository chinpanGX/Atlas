---
title: "マスターデータのテーブル"
status: current
area: master-data
related: [master-data/pipeline, features/pachimon, battle-server/battle-core]
code: [Shared/master-data/schema, Shared/master-data/csv, BattleServer/Battle/MoveEffectFactory.cs]
updated: 2026-12-25
---

# マスターデータのテーブル

本家ポケモンの対戦から、天候・フィールド・持ち物・特性・技の追加効果(状態異常・能力変化)を外した構成。レベルアップで技を覚える仕組みは無く、
パチモンに「技グループ」を紐付ける。

## pachimon(136件)

| 列 | 説明 |
|---|---|
| `pachimon_id` | PK。4桁(1001〜) |
| `name` | |
| `primary_type` / `secondary_type` | `pachimon_type`。2つ目が無い場合は `NONE` |
| `base_hp` / `base_atk` / `base_def` / `base_spatk` / `base_spdef` / `base_speed` | 種族値 |
| `rarity` | `rarity`(S/A/B/C)。スカウトの抽選に使う。1001〜1018 は S、1019〜1036 は A・B・C を6体ずつ。1037〜1136 は合計種族値で決める(580以上 S・520以上 A・460以上 B・それ未満 C) |
| `move_group_id` | FK → `move_groups` |

## move_groups

| 列 | 説明 |
|---|---|
| `move_group_id` | PK |
| `name` | 管理用の名前 |

複数のパチモンで共有できる設計だが、現状のデータは1パチモン1グループ(`pachimon_id` と同じ値)。

## move_group_moves(技グループが含む技。各グループ20〜48件)

| 列 | 説明 |
|---|---|
| `unique_id` | PK。パイプラインが複合主キーに対応しないための代理キー |
| `group_id` | FK → `move_groups` |
| `move_id` | FK → `moves` |
| `is_initial` | 初期技か。各グループちょうど4件(APIサーバーのテストで確かめている) |

## moves(261件)

| 列 | 説明 |
|---|---|
| `move_id` | PK |
| `name` | |
| `move_type` | `pachimon_type`(Rust の予約語 `type` を避けた列名) |
| `category` | `move_category`(physical/special/status) |
| `base_power` | 威力。変化技は0 |
| `accuracy` | 命中率 |
| `max_pp` | |
| `priority` | 優先度。-7〜5。値が大きい技ほど先に動く。通常の技は0。`targets: [client]` で、DB には入れない |

変化技は定義できるが、使える効果がまだ無いため、現状は効果なし。初期技は物理・特殊技だけにする。

## move_effects(技の効果。15件)

1行が、1つの技の1つの効果を表す。`targets: [client]` で、DB には入れない。

| 列 | 説明 |
|---|---|
| `move_effect_id` | PK |
| `move_id` | FK → `moves` |
| `effect` | `move_effect_kind`。効果の部品。今は `RaiseCriticalStage`(急所ランク上昇)だけ |
| `param` | 部品に渡す数。`RaiseCriticalStage` では上げる急所ランク(1〜3) |

- どの技がどの効果を持つかを CSV に書き、効果の処理は C# の部品にする([バトルの計算](../battle-server/battle-core.md))
- 未対応の効果、範囲外の `param`、範囲外の `priority` は、パイプラインの `validate` では確かめない。バトルサーバーが起動時に確かめる

## type_chart(324件 = 18タイプ × 18タイプ)

| 列 | 説明 |
|---|---|
| `type_chart_id` | PK。`UNIQUE(attack_type, defend_type)` の代わりの代理キー |
| `attack_type` / `defend_type` | `pachimon_type` |
| `effectiveness` | `type_effectiveness`(IMMUNE / NOT_VERY_EFFECTIVE / NORMAL / SUPER_EFFECTIVE) |

- 区分 → 倍率(0/0.5/1/2)の変換と、2タイプのかけ合わせは BattleCore に書く
- 「行が無ければ1倍」という暗黙の既定値は作らず、全タイプ × 全タイプの組み合わせを CSV に書く
- DB には入れない

## starter_party_slots

| 列 | 説明 |
|---|---|
| `slot_no` | PK(1〜6) |
| `pachimon_id` | FK → `pachimon` |

新規プレイヤーに複製する固定の6体(現状はレア度 C の6体)。

## items

| 列 | 説明 |
|---|---|
| `item_id` | PK。`1` がジェム、`2` が育成チケット |
| `name` | |

## shop_products

| 列 | 説明 |
|---|---|
| `shop_product_id` | PK |
| `item_id` | FK → `items`。購入で受け取るアイテム |
| `amount` | 1回の購入で受け取る数 |
| `cost_item_id` | FK → `items`。支払うアイテム(現状はジェム) |
| `cost_amount` | 1回の購入で支払う数 |

- 現状は3件(育成チケット10枚 = ジェム50、100枚 = 450、200枚 = 800)
- マスタにある商品はいつでも買える(販売期間を持たない)
- `targets: [server]`(購入の可否はサーバーが判定し、商品は `ShopService/ListProducts` で返すので、Client には配らない)
- `seed_master_data` が、数が1以上で払うアイテムがジェムであることを確かめてから、全件を入れ直す([ショップ(API)](../server/shop.md))

## scout_banners

スカウトのバナー。サーバーだけに出力する([スカウト(API)](../server/scout.md))。

| 列 | 説明 |
|---|---|
| `banner_id` | PK(文字列)。`scout_rolls` が外部キーで参照するので、一度使った値は変えない |
| `name` | |
| `cost_per_roll` | 紹介1回のジェム |
| `start_at` / `end_at` | 開催期間。UTC の `YYYY-MM-DD HH:MM:SS`(パイプラインに日時の型が無いので文字列)。`start_at < end_at` |

- 現状は常設の「レギュラースカウト」(`SCOUT000000000000000000001`、150ジェム、2126年まで)の1件

## scout_banner_rates

バナーごとの、レア度の排出率。サーバーだけに出力する(排出率をクライアントに配らない)。

| 列 | 説明 |
|---|---|
| `scout_banner_rate_id` | PK(代理キー。`(banner_id, rarity)` の複合主キーを持てないため) |
| `banner_id` | FK → `scout_banners` |
| `rarity` | `Rarity` |
| `weight` | 1万分率の整数(3% = 300)。バナーごとの合計は10000 |

- レギュラースカウトは S 300・A 1200・B 3500・C 5000
- 日時の形・前後関係・重みの合計・負の重み・同じレア度の重複は、パイプラインの `validate` では確かめられないので `seed_master_data` が確かめる
- `seed_master_data` は、マスタから消した行が残って合計が崩れないように、全件を消してから入れ直す

## Enum

`Shared/master-data/schema/enums/` の `pachimon_type`(18タイプ + `NONE`)、`rarity`、`move_category`、`type_effectiveness`、`move_effect_kind`。
