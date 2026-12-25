using Atlas.BattleCore;
using Atlas.BattleServer.Battle;
using Atlas.MasterData;
using Atlas.MasterData.Enums;
using Atlas.MasterData.Models;
using Microsoft.Extensions.Configuration;
using MoveCategory = Atlas.BattleCore.MoveCategory;
using MasterMoveCategory = Atlas.MasterData.Enums.MoveCategory;

namespace Atlas.BattleServer.Tests
{
    // 配置済みのマスタ(masterdata.bytes)を使い、所持データからBattleCore用の型が組み立てられることの確認。
    public class LoadoutBuilderTests
    {
        private static readonly MemoryDatabase Database = MasterDatabaseFactory.Load(new ConfigurationBuilder().Build());

        private static readonly EffortValues NoEffort = new(0, 0, 0, 0, 0, 0);

        [Fact]
        public void Build_UsesMasterBaseStatsTypesAndMoves()
        {
            // 1031 トリプルドラガ(あく/ドラゴン、種族値 92/105/90/125/90/98)、技 33 ダークバースト・19 ぶつかり。
            var loadout = LoadoutBuilder.Build(Database, new OwnedPachimon(1031, NoEffort, [33, 19]));

            Assert.Equal(1031, loadout.PachimonId);
            Assert.Equal(
                new ParticipantStats(
                    Level: 50, Hp: 152, Atk: 110, Def: 95, SpAtk: 130, SpDef: 95, Speed: 103,
                    PrimaryType: ElementType.Dark, SecondaryType: ElementType.Dragon),
                loadout.Stats);
            Assert.Equal(["33", "19"], loadout.Moves.Select(m => m.MoveId));
            Assert.Equal(new MoveData(ElementType.Dark, MoveCategory.Special, 90, 100, 15), loadout.Moves[0].Data);
            Assert.Equal(new MoveData(ElementType.Normal, MoveCategory.Physical, 40, 100, 35), loadout.Moves[1].Data);
        }

        [Fact]
        public void Build_AddsStatPointsToStats()
        {
            // ステータスポイントは能力の値にそのまま足す
            // すばやさ: floor(2*98 * 50 / 100) + 5 + 32 = 98 + 5 + 32 = 135
            // HP: floor(2*92 * 50 / 100) + 50 + 10 + 1 = 92 + 60 + 1 = 153
            var loadout = LoadoutBuilder.Build(Database, new OwnedPachimon(1031, NoEffort with { Speed = 32, Hp = 1 }, [33]));

            Assert.Equal(135, loadout.Stats.Speed);
            Assert.Equal(153, loadout.Stats.Hp);
            Assert.Equal(110, loadout.Stats.Atk);
        }

        [Fact]
        public void Build_SingleTypePachimon_HasNoSecondaryType()
        {
            // 1033 シフォンテール(フェアリー単タイプ)
            var loadout = LoadoutBuilder.Build(Database, new OwnedPachimon(1033, NoEffort, [35]));

            Assert.Equal(ElementType.Fairy, loadout.Stats.PrimaryType);
            Assert.Null(loadout.Stats.SecondaryType);
        }

        [Fact]
        public void Build_UnknownMasterIds_Throw()
        {
            Assert.Throws<InvalidOperationException>(() => LoadoutBuilder.Build(Database, new OwnedPachimon(99999, NoEffort, [19])));
            Assert.Throws<InvalidOperationException>(() => LoadoutBuilder.Build(Database, new OwnedPachimon(1031, NoEffort, [99999])));
        }

        [Fact]
        public void Build_UsesMasterPriorityAndEffects()
        {
            var moves = LoadoutBuilder.Build(Database, new OwnedPachimon(1031, NoEffort, [93, 81, 19])).Moves;

            Assert.Equal(1, moves[0].Data.Priority);
            Assert.Empty(moves[0].Data.Effects);
            Assert.Equal(0, moves[1].Data.Priority);
            Assert.Equal([new RaiseCriticalStageEffect(1)], moves[1].Data.Effects);
            Assert.Equal(0, moves[2].Data.Priority);
            Assert.Same(Array.Empty<IBattleEffect>(), moves[2].Data.Effects);
        }

        [Fact]
        public void BuildMoveData_AllMoves_MatchPriorityAndCriticalLists()
        {
            var moves = Database.MovesDataTable.All
                .Select(move => (move.MoveId, Data: LoadoutBuilder.BuildMoveData(Database, move)))
                .ToList();

            int CriticalStage(MoveData data) =>
                data.Effects.OfType<ICriticalStageModifier>().Aggregate(0, (stage, effect) => effect.ModifyCriticalStage(stage));
            IEnumerable<int> Ids(Func<MoveData, bool> predicate) =>
                moves.Where(m => predicate(m.Data)).Select(m => m.MoveId).Order();

            Assert.Equal([72, 93, 103, 105, 106, 111, 141, 147, 253], Ids(d => d.Priority != 0));
            Assert.All(Ids(d => d.Priority != 0), id => Assert.Equal(
                id switch { 103 => 2, 106 => -4, _ => 1 }, moves.Single(m => m.MoveId == id).Data.Priority));
            Assert.Equal([68, 76, 81, 90, 95, 115, 126, 131, 150, 162, 165, 182, 250], Ids(d => CriticalStage(d) == 1));
            Assert.Equal([87, 229], Ids(d => CriticalStage(d) == 3));
            Assert.Equal(145, moves.Count(m => m.Data.Effects.Count > 0));
        }

        [Theory]
        [InlineData(6)]
        [InlineData(-8)]
        public void BuildMoveData_OutOfRangePriority_Throws(int priority)
        {
            Assert.Throws<InvalidOperationException>(() => LoadoutBuilder.BuildMoveData(Database, Move(priority)));
        }

        private static MovesData Move(int priority) => new()
        {
            MoveId = 1,
            Name = "テスト",
            MoveType = PachimonType.Normal,
            Category = MasterMoveCategory.Physical,
            BasePower = 40,
            Accuracy = 100,
            MaxPp = 10,
            Priority = priority,
        };

        [Fact]
        public void BuildTypeChart_UsesMasterEffectiveness()
        {
            var chart = LoadoutBuilder.BuildTypeChart(Database);

            Assert.Equal(EffectivenessResult.SuperEffective, chart.GetEffectiveness(ElementType.Fire, ElementType.Grass));
            Assert.Equal(EffectivenessResult.NotVeryEffective, chart.GetEffectiveness(ElementType.Fire, ElementType.Water));
            Assert.Equal(EffectivenessResult.Immune, chart.GetEffectiveness(ElementType.Normal, ElementType.Ghost));
            Assert.Equal(EffectivenessResult.Normal, chart.GetEffectiveness(ElementType.Normal, ElementType.Normal));
        }
    }
}
