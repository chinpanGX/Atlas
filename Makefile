.PHONY: dev db server battle images seed stop proto-gen errors-gen check check-proto check-battle check-server pipeline-setup

# BattleServerはnet10.0。Git BashのPATHではUnity付属の.NET 8 SDKが先に見つかるため、.NET 10 SDKを明示する
# (別の場所にある場合は `make dev DOTNET=<dotnetのパス>` で上書き)
DOTNET ?= C:/Program Files/dotnet/dotnet.exe

# gRPC基盤(VolTech gRPC)のタグ。Client/AtlasUnityProject/Packages/manifest.json・Server/Cargo.toml のタグと同じにする
VOLTECH_TAG := v0.6.0
VOLTECH_REPO := https://github.com/chinpanGX/VolTech-gRPC
VOLTECH_ROOT := .tools/voltech-grpc-src/$(VOLTECH_TAG)
ATLAS_ERRORS_CS := Client/AtlasUnityProject/Assets/Scripts/Infrastructure/Grpc/Generated/Errors/AtlasErrors.cs

# 生成のツールの準備(buf・protoc・protocプラグイン)は基盤のmk/codegen.mkにある。
# 読み込むと基盤を取ってくるので、生成するときだけ読み込む(make dev などでは取ってこない)
ifneq ($(filter proto-gen errors-gen,$(MAKECMDGOALS)),)
include $(VOLTECH_ROOT)/mk/codegen.mk
endif

# 基盤が無ければ、生成に使うフォルダだけを取ってくる(sandboxのUnityプロジェクトはパスが長くWindowsで展開できないことがあるため取らない)
$(VOLTECH_ROOT)/mk/codegen.mk:
	git clone --quiet --depth 1 --filter=blob:none --sparse --branch $(VOLTECH_TAG) $(VOLTECH_REPO) $(VOLTECH_ROOT)
	git -C $(VOLTECH_ROOT) sparse-checkout set mk scripts tools/protoc-gen-voltech-grpc

# Shared/proto の .proto から、Unity向けのC#(メッセージ型・gRPCクライアント・ラッパー)を生成する。
# バトルサーバー向けの内部API(atlas/internal)はクライアントから呼ばないので、atlas/v1 だけを生成する
proto-gen: voltech-tools
	$(PROTO_ENV) buf lint
	$(call voltech_proto_gen,--path Shared/proto/atlas/v1)

# Shared/errors.toml の業務エラーから、Unity向けのC#のエラーコードを生成する
errors-gen: voltech-tools
	$(call voltech_errors_gen,Shared/errors.toml,$(ATLAS_ERRORS_CS),Atlas.Api.V1,AtlasErrors)

# MySQL起動+マイグレーション → マスタデータの投入 → APIサーバーとBattleServerを並列起動(Ctrl+Cで両方停止)
# 投入はUPSERTなので毎回流してよい。生成し直したマスタを投入し忘れたまま起動しないようにする
# クラウドに置くコンテナのイメージも、サーバーの起動を待たせないよう並行してビルドする
dev: db
	@$(MAKE) --no-print-directory seed
	@$(MAKE) --no-print-directory -j3 server battle images

# MySQLコンテナ起動 + DB起動待ち + マイグレーション(適用済みなら何もしない)
db:
	@$(MAKE) --no-print-directory -C Server setup

# APIサーバー(gRPC http://127.0.0.1:50052 / 内部API http://127.0.0.1:3000)
server:
	cd Server && cargo run

# Server/.envから値を1つ取り出す(CRLFの.envでも値に\rが混ざらないようにする)
env_value = $$(grep '^$(1)=' Server/.env | cut -d= -f2- | tr -d '\r')

# BattleServer(http://127.0.0.1:5000)
# 共有シークレットはServer/.envの値を環境変数で渡す(user-secretsより優先され、Serverと必ず一致する)
battle:
	BATTLE_TOKEN_SECRET="$(call env_value,BATTLE_TOKEN_SECRET)" \
	INTERNAL_API_SECRET="$(call env_value,INTERNAL_API_SECRET)" \
	"$(DOTNET)" run --project BattleServer/BattleServer.csproj

# クラウドに置くコンテナのイメージ(deploy/compose.yml が使う atlas-api・atlas-battle)をビルドする。
# 2回目からはキャッシュが効き、変えたところだけをビルドし直す
images:
	docker build -f Server/Dockerfile -t atlas-api .
	docker build -f BattleServer/Dockerfile -t atlas-battle .

# 変更した場所に関係する確認(テスト・Lint)だけを実行する。比べる元は `make check CHECK_BASE=<ブランチ>` で変えられる
CHECK_BASE ?= origin/develop
check:
	@MAKE="$(MAKE)" bash scripts/check.sh "$(CHECK_BASE)"

# check-* のコマンドは .github/workflows/ と同じにする
check-proto:
	buf lint

check-battle:
	cd BattleServer && "$(DOTNET)" test BattleServer.slnx

# テストはDBをテストごとに作るため、MySQLの起動だけを待つ(マイグレーションは要らない)
check-server:
	@test -f Server/.env || { echo "Server/.env が無い。Server/.env.example をコピーし、シークレットを入れる" >&2; exit 1; }
	$(MAKE) --no-print-directory -C Server up wait-db
	$(MAKE) --no-print-directory -C Server fmt-check
	cd Server && cargo clippy --all-targets
	cd Server && cargo test

# マスタデータの生成ツールを取得してビルドする(生成の前に実行する)
pipeline-setup:
	@DOTNET="$(DOTNET)" bash scripts/setup-pipeline.sh

# マスタデータをDBへ投入(投入後はServerを再起動する)
seed:
	cd Server && cargo run --bin seed_master_data

# Ctrl+Cで止まりきらなかった場合に、APIサーバー・BattleServerのプロセスを強制終了する
stop:
	@powershell -NoProfile -Command "Stop-Process -Name Server,BattleServer -Force -ErrorAction SilentlyContinue"
