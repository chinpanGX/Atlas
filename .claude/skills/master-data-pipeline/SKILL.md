---
name: master-data-pipeline
description: master-data-pipeline(Atlas/master-data-pipeline、別gitリポジトリ)のrun.sh/build.shを使って、Shared/master-data配下のスキーマ・CSVからClient/Server向け成果物を生成・配置するときに使う。スキーマやCSVを変更した後、または生成物が古い可能性があるときに実行する。
---

# master-data-pipeline の実行

`master-data-pipeline/` はAtlasとは別の`.git`を持つ独立リポジトリ(汎用ツール)。
Atlasのgitには入っていない。プロジェクト固有のスキーマ・データは `Shared/master-data/` 側にある。

## 最初に準備する

リポジトリ直下で実行する。`master-data-pipeline/` の取得(決まったコミット)、`config.yaml` の配置、ツールのビルドを行う。

```bash
make pipeline-setup
pip install -r master-data-pipeline/requirements.txt
```

- 設定の正本は `Shared/master-data/pipeline-config.yaml`。`master-data-pipeline/config.yaml` は
  `make pipeline-setup` のたびに上書きされるので、直すのは正本のほう。
- ツール本体のコードは `master-data-pipeline/` の中で直さない(ワークツリーを消すと警告なしで消える)。
  Atlasの外の別のcloneで直し、pushしてから `scripts/setup-pipeline.sh` の `commit` を変える。

以降の作業ディレクトリは常に `master-data-pipeline/`。

## 実行前の判断

- ツールのビルドは `make pipeline-setup` が行う。スキーマ(`schema/`)やCSVの中身を変えただけなら、
  ビルドし直さなくてよい。
- 通常のスキーマ/CSV変更後のフローは `./run.sh <command>`(ビルド済みツールを呼ぶだけ)。

## 通常フロー

```bash
cd master-data-pipeline

# 前処理(スキーマ/CSVを変更したら毎回)
./run.sh normalize-csv
./run.sh resolve-enums
./run.sh validate       # unique / check_relation を検証。ここで失敗したら生成に進まない

# サーバー(Rust API)向け一式 — このまま実行してよい
./run.sh server         # build-server + copy-server-rust + copy-server-json
```

`./run.sh server` の配置先(`config.yaml`の`copy_destinations`)は既に実パスになっている:
`server_rust_dest_dir: ../Server/src/master/generated`, `server_json_dest_dir: ../Server/master_data`。

## クライアント(Unity)・BattleServer向け

```bash
./run.sh client     # generate-csharp + build-client + copy-models + copy-client-loader + copy-client-bytes
./run.sh realtime   # copy-realtime-models + copy-realtime-loader + copy-realtime-bytes(BattleServer向け)
```

- `client` はClientのみ、`realtime` はBattleServerのみに配置する(互いに書き込まない)。
- `realtime` は生成を行わずコピーだけなので、**必ず `client`(または `generate-csharp` +
  `build-client`)の後に実行する**。スキーマ/CSVを変えたら両方を続けて実行し、ClientとBattleServerの
  生成物(特に `MasterDataLoader.cs` の `ContentHash` と `masterdata.bytes`)を揃える。
- BattleServerの配置先(`config.yaml` の `realtime_*_dest_dir`):
  `BattleServer/MasterData/{Models,Enums,Bytes}` と `BattleServer/MasterData/`直下(Loader/AesCrypto)。
  `MasterData/Atlas.MasterData.csproj` がこれらを独立したDLLとしてビルドする。
  配置後は `dotnet test BattleServer/Tests/BattleServer.Tests.csproj` で復号・読み込みを確認できる
  (`MasterDatabaseFactoryTests`)。

### コピー先ディレクトリは丸ごと作り直される(注意)

Models/Enums/bytesのコピー(`copy_dir_contents`)は、配置先ディレクトリを一度クリーンアップしてから
書き込む。そのため配置先に手書きのファイルを置かないこと(BattleServerの `MasterData/Models` 等も同様)。

Unity向け(`copy-models`/`copy-client-bytes`)は`preserve_meta=True`で呼んでおり、実体ファイルが
今回も引き続きコピーされる`.meta`サイドカーファイルは消さない(GUIDが維持されるので
Addressables等の参照は壊れない)。実体が無くなった(テーブル削除・リネーム等の)孤児`.meta`は
従来どおり削除される。BattleServer向け(`copy-realtime-*`)はUnityプロジェクトではないため
このオプションは使っていない。

## 全体一括(`./run.sh all`)は避ける

`all` は `download`(Google Sheets取得)から始まり、`realtime` も含まない。
`download` はスプレッドシートの設定が無いので使えない。CSV(`Shared/master-data/csv/`)を直接直す。

## その他の既知の制約(スキーマ設計時に効く)

- 型は `int`(32bit) / `long`(64bit) / `string` / `bool` / `enum` の5種類のみ、nullable型が無い(NULLはセンチネル値で表現)
- 複合主キー・複合UNIQUE非対応(必要なら代理キー列を1本追加する)
- 列名にRustの予約語(`type`, `move`, `match`, `loop`, `ref`, `use`, `self`, `static`, `struct`,
  `enum`, `for`, `in`, `let`, `true`, `false`, `if`, `else`, `fn`, `impl`, `trait`, `mut`, `pub`,
  `as`, `return`, `const` 等)を使うと `server_codegen` の生成物がコンパイルエラーになる
  (例: `move_type` のように接頭辞/接尾辞で回避する)

新しいテーブル/Enumをゼロから追加する手順は `master-data-schema-add` スキルを参照。
