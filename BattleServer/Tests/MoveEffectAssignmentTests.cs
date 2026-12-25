using Atlas.BattleCore;
using Atlas.BattleServer.Battle;
using Atlas.MasterData;
using Microsoft.Extensions.Configuration;

namespace Atlas.BattleServer.Tests
{
    // 配置済みのマスタで、どの技にどの効果が付くかの確認。
    public class MoveEffectAssignmentTests
    {
        private static readonly MemoryDatabase Database = MasterDatabaseFactory.Load(new ConfigurationBuilder().Build());

        // 同じ技が複数の行に出るときは、上の行の効果から順に処理される。
        private static readonly (IBattleEffect Effect, int[] MoveIds)[] Expected =
        [
            (new RaiseCriticalStageEffect(1), [68, 76, 81, 90, 95, 115, 126, 131, 150, 162, 165, 182, 250]),
            (new RaiseCriticalStageEffect(3), [87, 229]),
            (Inflict(InflictedCondition.Burn, 10), [124, 125, 126, 128, 174, 175, 176]),
            (Inflict(InflictedCondition.Burn, 20), [211]),
            (Inflict(InflictedCondition.Burn, 30), [173, 181, 234, 245]),
            (Inflict(InflictedCondition.Paralysis, 10), [135, 136, 140, 192]),
            (Inflict(InflictedCondition.Paralysis, 30), [69, 191, 193]),
            (Inflict(InflictedCondition.Poison, 10), [162, 220]),
            (Inflict(InflictedCondition.Poison, 30), [163, 164, 219]),
            (Inflict(InflictedCondition.Poison, 50), [161]),
            (Inflict(InflictedCondition.Poison, 100), [159]),
            (Inflict(InflictedCondition.BadPoison, 50), [160]),
            (Inflict(InflictedCondition.Freeze, 10), [107, 231, 232]),
            (new InflictRandomStatusEffect(20), [204]),
            (Inflict(InflictedCondition.Confusion, 20), [180]),
            (Inflict(InflictedCondition.Confusion, 30), [252]),
            (Inflict(InflictedCondition.Flinch, 10), [124, 135, 197]),
            (Inflict(InflictedCondition.Flinch, 20), [96, 114, 143, 157, 166, 248]),
            (Inflict(InflictedCondition.Flinch, 30), [80, 108, 110, 137, 251]),
            (new InflictConditionIfRaisedEffect(InflictedCondition.Burn), [171]),
            (new InflictConditionIfRaisedEffect(InflictedCondition.Confusion), [223]),
            (Target(BattleStat.Attack, -1, 100), [154, 179, 235]),
            (Target(BattleStat.Attack, -1, 10), [170]),
            (Target(BattleStat.Defense, -1, 100), [127]),
            (Target(BattleStat.Defense, -1, 20), [83]),
            (Target(BattleStat.Defense, -1, 30), [145]),
            (Target(BattleStat.SpAttack, -1, 100), [169, 172, 237, 247]),
            (Target(BattleStat.SpAttack, -1, 10), [225]),
            (Target(BattleStat.SpDefense, -1, 10), [200, 212, 238, 246, 255, 259]),
            (Target(BattleStat.SpDefense, -1, 20), [236]),
            (Target(BattleStat.SpDefense, -2, 100), [216]),
            (Target(BattleStat.Speed, -1, 100), [73, 99, 113, 129, 188, 228, 244]),
            (Target(BattleStat.Accuracy, -1, 30), [184]),
            (Target(BattleStat.Accuracy, -1, 40), [249]),
            (Self(BattleStat.Speed, 1, 100), [66, 86, 123]),
            (Self(BattleStat.Attack, 1, 20), [144]),
            (Self(BattleStat.Defense, 1, 100), [168]),
            (Self(BattleStat.Defense, 1, 10), [142]),
            (Self(BattleStat.SpAttack, 1, 70), [187]),
            (new RaiseAllSelfStatsEffect(1, 10), [256]),
            (Self(BattleStat.Defense, -1, 100), [77, 134]),
            (Self(BattleStat.SpDefense, -1, 100), [77, 134]),
            (Self(BattleStat.Defense, -1, 100), [242]),
            (Self(BattleStat.Speed, -1, 100), [109]),
            (Self(BattleStat.SpAttack, -2, 100), [177, 214, 243, 260]),
            (new ResetTargetStatsEffect(), [217]),
            (new DrainEffect(50), [88, 189, 210, 211]),
            (new DrainEffect(75), [222]),
            (new RecoilEffect(33), [70, 98, 121, 128, 140]),
            (new RecoilEffect(25), [138]),
            (new RecoilEffect(50), [227]),
            (new CrashOnMissEffect(50), [78, 139]),
            (new PaySelfHpEffect(50), [261]),
            (new FaintSelfEffect(), [226]),
            (new RechargeEffect(), [71, 116, 178, 186, 208, 215]),
            (new MultiHitEffect(2), [153, 195]),
            (new AlwaysHitEffect(), [87, 118, 149, 217, 254]),
            (new IgnoreTargetStagesEffect(), [75, 84]),
            (new UseTargetAttackEffect(), [85]),
            (new UsePhysicalDefenseEffect(), [198]),
            (new SuperEffectiveOnWaterEffect(), [230]),
            (new ThawBothEffect(), [128, 181, 245]),
            (new ReleaseSelfEffect(), [66, 159]),
            (new FirstActionOnlyEffect(), [103]),
            (new DoublePowerIfTargetStatusEffect(), [233, 234]),
            (new DoublePowerIfTargetPoisonedEffect(), [161, 218]),
            (new DoublePowerIfSelfStatusEffect(), [67]),
            (new DoublePowerIfMovingLastEffect(), [79]),
            (new DoublePowerIfDamagedEffect(), [106]),
            (new DoublePowerIfStatLoweredEffect(), [82]),
            (new DoublePowerIfLastFailedEffect(), [130]),
            (new DoublePowerByChanceEffect(30), [240]),
            (new PowerPerFaintedAllyEffect(50), [148]),
        ];

        private static IBattleEffect Inflict(InflictedCondition condition, int chance) =>
            new InflictConditionEffect(condition, chance);

        private static IBattleEffect Target(BattleStat stat, int amount, int chance) =>
            new ChangeTargetStatEffect(stat, amount, chance);

        private static IBattleEffect Self(BattleStat stat, int amount, int chance) =>
            new ChangeSelfStatEffect(stat, amount, chance);

        [Fact]
        public void BuildMoveData_AllMoves_MatchEffectList()
        {
            Assert.All(Database.MovesDataTable.All, move => Assert.Equal(
                Expected.Where(e => e.MoveIds.Contains(move.MoveId)).Select(e => e.Effect),
                LoadoutBuilder.BuildMoveData(Database, move).Effects));
        }

        [Fact]
        public void MoveEffects_PostponedMoves_HaveNoRows()
        {
            // 続けて使う、交代や壁、ためる、持ち物、フィールドなどの仕組みがまだ無いため、普通の攻撃技にしている技。
            int[] postponed =
            [
                158, 206,
                94, 101, 190, 155, 74, 167, 92, 120, 122, 194, 213, 258, 151, 196,
                100, 117, 152, 221, 146, 112,
                201, 199, 209, 202,
            ];

            Assert.DoesNotContain(Database.MoveEffectsDataTable.All, row => postponed.Contains(row.MoveId));
        }
    }
}
