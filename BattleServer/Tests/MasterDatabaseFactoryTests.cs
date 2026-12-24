using Atlas.BattleServer.Battle;
using Atlas.MasterData;
using Atlas.MasterData.Enums;
using Atlas.MasterData.Models;
using Microsoft.Extensions.Configuration;

namespace Atlas.BattleServer.Tests
{
    // 配置済みのmasterdata.bytesが、同じく配置済みのMasterDataLoader(ContentHash)で復号できることの確認。
    // master-data-pipelineの`run.sh realtime`でLoaderとbytesの片方だけが更新された場合に失敗する。
    public class MasterDatabaseFactoryTests
    {
        [Fact]
        public void Load_DefaultPath_DecryptsDeployedBytes()
        {
            var configuration = new ConfigurationBuilder().Build();

            var database = MasterDatabaseFactory.Load(configuration);

            Assert.NotEmpty(database.PachimonDataTable.All);
            Assert.NotEmpty(database.MovesDataTable.All);
            Assert.NotEmpty(database.TypeChartDataTable.All);
        }

        [Fact]
        public void Load_MissingFile_Throws()
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [MasterDatabaseFactory.PathConfigKey] = "MasterData/not-exists.bytes",
                })
                .Build();

            Assert.Throws<InvalidOperationException>(() => MasterDatabaseFactory.Load(configuration));
        }

        [Theory]
        [InlineData(6, 1)]
        [InlineData(0, 4)]
        public void Load_InvalidMoveRow_Throws(int priority, int criticalParam)
        {
            var path = WriteMasterData(priority, criticalParam);
            try
            {
                Assert.Throws<InvalidOperationException>(() => MasterDatabaseFactory.Load(Configuration(path)));
            }
            finally
            {
                File.Delete(path);
            }
        }

        // 上の失敗が、テスト用のデータの作り方の誤りではないことを確かめる。
        [Fact]
        public void Load_ValidTestData_Succeeds()
        {
            var path = WriteMasterData(priority: 5, criticalParam: 3);
            try
            {
                Assert.Single(MasterDatabaseFactory.Load(Configuration(path)).MovesDataTable.All);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static IConfiguration Configuration(string path) => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [MasterDatabaseFactory.PathConfigKey] = path })
            .Build();

        // 配置済みのbytesと同じ形式で、技1つと効果1つだけを持つマスタを書き出す。
        private static string WriteMasterData(int priority, int criticalParam)
        {
            var builder = new DatabaseBuilder();
            builder.Append(new[]
            {
                new MovesData
                {
                    MoveId = 1,
                    Name = "テスト",
                    MoveType = PachimonType.Normal,
                    Category = MoveCategory.Physical,
                    BasePower = 40,
                    Accuracy = 100,
                    MaxPp = 10,
                    Priority = priority,
                },
            });
            builder.Append(new[]
            {
                new MoveEffectsData { MoveEffectId = 1, MoveId = 1, Effect = MoveEffectKind.RaiseCriticalStage, Param = criticalParam, Chance = 100 },
            });

            var path = Path.GetTempFileName();
            File.WriteAllBytes(path, AesCrypto.Encrypt(builder.Build(), MasterDataLoader.ContentHash));
            return path;
        }
    }
}
