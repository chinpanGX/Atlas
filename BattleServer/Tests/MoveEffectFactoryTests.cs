using Atlas.BattleCore;
using Atlas.BattleServer.Battle;
using Atlas.MasterData.Enums;
using Atlas.MasterData.Models;

namespace Atlas.BattleServer.Tests
{
    public class MoveEffectFactoryTests
    {
        private static MoveEffectsData Row(
            MoveEffectKind effect,
            int param = 0,
            int chance = 100,
            BattleStatKind stat = BattleStatKind.None,
            MoveConditionKind condition = MoveConditionKind.None) =>
            new()
            {
                MoveEffectId = 1, MoveId = 1, Effect = effect, Param = param,
                Chance = chance, Stat = stat, Condition = condition,
            };

        // 種類ごとの正しい行と、できる部品。
        private static readonly (MoveEffectsData Row, IBattleEffect Effect)[] Valid =
        [
            (Row(MoveEffectKind.RaiseCriticalStage, 1), new RaiseCriticalStageEffect(1)),
            (Row(MoveEffectKind.InflictCondition, chance: 30, condition: MoveConditionKind.Bind),
                new InflictConditionEffect(InflictedCondition.Bind, 30)),
            (Row(MoveEffectKind.InflictRandomStatus, chance: 20), new InflictRandomStatusEffect(20)),
            (Row(MoveEffectKind.InflictConditionIfRaised, condition: MoveConditionKind.Burn),
                new InflictConditionIfRaisedEffect(InflictedCondition.Burn)),
            (Row(MoveEffectKind.ChangeTargetStat, -6, 10, BattleStatKind.Attack),
                new ChangeTargetStatEffect(BattleStat.Attack, -6, 10)),
            (Row(MoveEffectKind.ChangeSelfStat, 6, stat: BattleStatKind.Evasion),
                new ChangeSelfStatEffect(BattleStat.Evasion, 6, 100)),
            (Row(MoveEffectKind.RaiseAllSelfStats, 1, 10), new RaiseAllSelfStatsEffect(1, 10)),
            (Row(MoveEffectKind.ResetTargetStats), new ResetTargetStatsEffect()),
            (Row(MoveEffectKind.HealSelf, 50), new HealSelfEffect(50)),
            (Row(MoveEffectKind.Drain, 75), new DrainEffect(75)),
            (Row(MoveEffectKind.Recoil, 33), new RecoilEffect(33)),
            (Row(MoveEffectKind.CrashOnMiss, 100), new CrashOnMissEffect(100)),
            (Row(MoveEffectKind.PaySelfHp, 1), new PaySelfHpEffect(1)),
            (Row(MoveEffectKind.FaintSelf), new FaintSelfEffect()),
            (Row(MoveEffectKind.Recharge), new RechargeEffect()),
            (Row(MoveEffectKind.MultiHit), new MultiHitEffect(0)),
            (Row(MoveEffectKind.Protect), new ProtectEffect()),
            (Row(MoveEffectKind.AlwaysHit), new AlwaysHitEffect()),
            (Row(MoveEffectKind.IgnoreTargetStages), new IgnoreTargetStagesEffect()),
            (Row(MoveEffectKind.UseTargetAttack), new UseTargetAttackEffect()),
            (Row(MoveEffectKind.UsePhysicalDefense), new UsePhysicalDefenseEffect()),
            (Row(MoveEffectKind.SuperEffectiveOnWater), new SuperEffectiveOnWaterEffect()),
            (Row(MoveEffectKind.ThawBoth), new ThawBothEffect()),
            (Row(MoveEffectKind.ReleaseSelf), new ReleaseSelfEffect()),
            (Row(MoveEffectKind.FirstActionOnly), new FirstActionOnlyEffect()),
            (Row(MoveEffectKind.FailIfDamaged), new FailIfDamagedEffect()),
            (Row(MoveEffectKind.BlockedByTypeImmunity), new BlockedByTypeImmunityEffect()),
            (Row(MoveEffectKind.DoublePowerIfTargetStatus), new DoublePowerIfTargetStatusEffect()),
            (Row(MoveEffectKind.DoublePowerIfTargetPoisoned), new DoublePowerIfTargetPoisonedEffect()),
            (Row(MoveEffectKind.DoublePowerIfSelfStatus), new DoublePowerIfSelfStatusEffect()),
            (Row(MoveEffectKind.DoublePowerIfMovingLast), new DoublePowerIfMovingLastEffect()),
            (Row(MoveEffectKind.DoublePowerIfDamaged), new DoublePowerIfDamagedEffect()),
            (Row(MoveEffectKind.DoublePowerIfStatLowered), new DoublePowerIfStatLoweredEffect()),
            (Row(MoveEffectKind.DoublePowerIfLastFailed), new DoublePowerIfLastFailedEffect()),
            (Row(MoveEffectKind.DoublePowerByChance, chance: 30), new DoublePowerByChanceEffect(30)),
            (Row(MoveEffectKind.PowerPerFaintedAlly, 50), new PowerPerFaintedAllyEffect(50)),
            (Row(MoveEffectKind.PowerByTargetHp, 200), new PowerByTargetHpEffect(200)),
            (Row(MoveEffectKind.PowerBySlowness), new PowerBySlownessEffect()),
            (Row(MoveEffectKind.PowerBySpeed), new PowerBySpeedEffect()),
        ];

        [Fact]
        public void Create_EveryKind_ConvertsRow()
        {
            Assert.Equal(Enum.GetValues<MoveEffectKind>(), Valid.Select(v => v.Row.Effect));
            Assert.All(Valid, v => Assert.Equal(v.Effect, MoveEffectFactory.Create(v.Row)));
        }

        [Fact]
        public void Create_ValueInUnusedColumn_Throws()
        {
            foreach (var (row, _) in Valid)
            {
                // 正しい行で使っていない(既定値の)列だけを、1つずつ誤りにする。
                var broken = new List<MoveEffectsData>();
                if (row.Param == 0 && row.Effect != MoveEffectKind.MultiHit)
                {
                    broken.Add(Row(row.Effect, 1, row.Chance, row.Stat, row.Condition));
                }

                if (!UsesChance(row.Effect))
                {
                    broken.Add(Row(row.Effect, row.Param, 50, row.Stat, row.Condition));
                }

                if (row.Stat == BattleStatKind.None)
                {
                    broken.Add(Row(row.Effect, row.Param, row.Chance, BattleStatKind.Attack, row.Condition));
                }

                if (row.Condition == MoveConditionKind.None)
                {
                    broken.Add(Row(row.Effect, row.Param, row.Chance, row.Stat, MoveConditionKind.Burn));
                }

                Assert.All(broken, b => Assert.Throws<InvalidOperationException>(() => MoveEffectFactory.Create(b)));
            }
        }

        private static bool UsesChance(MoveEffectKind effect) => effect is
            MoveEffectKind.InflictCondition or MoveEffectKind.InflictRandomStatus
            or MoveEffectKind.ChangeTargetStat or MoveEffectKind.ChangeSelfStat
            or MoveEffectKind.RaiseAllSelfStats or MoveEffectKind.DoublePowerByChance;

        [Theory]
        [InlineData(MoveEffectKind.RaiseCriticalStage, 0, 4)]
        [InlineData(MoveEffectKind.ChangeTargetStat, -7, 0, 7)]
        [InlineData(MoveEffectKind.ChangeSelfStat, -7, 0, 7)]
        [InlineData(MoveEffectKind.RaiseAllSelfStats, 0, 7)]
        [InlineData(MoveEffectKind.HealSelf, 0, 101)]
        [InlineData(MoveEffectKind.Drain, 0, 101)]
        [InlineData(MoveEffectKind.Recoil, 0, 101)]
        [InlineData(MoveEffectKind.CrashOnMiss, 0, 101)]
        [InlineData(MoveEffectKind.PaySelfHp, 0, 101)]
        [InlineData(MoveEffectKind.MultiHit, -1, 1, 6)]
        [InlineData(MoveEffectKind.PowerPerFaintedAlly, 0, 101)]
        [InlineData(MoveEffectKind.PowerByTargetHp, 0, 201)]
        public void Create_OutOfRangeParam_Throws(MoveEffectKind effect, params int[] values)
        {
            var row = Valid.Single(v => v.Row.Effect == effect).Row;

            Assert.All(values, param => Assert.Throws<InvalidOperationException>(
                () => MoveEffectFactory.Create(Row(effect, param, row.Chance, row.Stat, row.Condition))));
        }

        [Fact]
        public void Create_OutOfRangeChanceStatCondition_Throws()
        {
            foreach (var (row, _) in Valid)
            {
                var broken = new List<MoveEffectsData>();
                if (UsesChance(row.Effect))
                {
                    broken.Add(Row(row.Effect, row.Param, 0, row.Stat, row.Condition));
                    broken.Add(Row(row.Effect, row.Param, 101, row.Stat, row.Condition));
                }

                if (row.Stat != BattleStatKind.None)
                {
                    broken.Add(Row(row.Effect, row.Param, row.Chance, BattleStatKind.None, row.Condition));
                    broken.Add(Row(row.Effect, row.Param, row.Chance, (BattleStatKind)999, row.Condition));
                }

                if (row.Condition != MoveConditionKind.None)
                {
                    broken.Add(Row(row.Effect, row.Param, row.Chance, row.Stat, MoveConditionKind.None));
                    broken.Add(Row(row.Effect, row.Param, row.Chance, row.Stat, (MoveConditionKind)999));
                }

                Assert.All(broken, b => Assert.Throws<InvalidOperationException>(() => MoveEffectFactory.Create(b)));
            }
        }

        [Fact]
        public void Create_UnsupportedEffect_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => MoveEffectFactory.Create(Row((MoveEffectKind)999, 1)));
        }
    }
}
