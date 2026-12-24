using Atlas.BattleCore;
using Atlas.MasterData.Enums;
using Atlas.MasterData.Models;

namespace Atlas.BattleServer.Battle
{
    // BattleCoreをマスタの型に依存させないため、効果の行から部品への変換はサーバー側に置く。
    public static class MoveEffectFactory
    {
        private const int CertainChance = 100;

        public static IBattleEffect Create(MoveEffectsData row) => row.Effect switch
        {
            MoveEffectKind.RaiseCriticalStage when Fits(row, param: row.Param is >= 1 and <= 3) =>
                new RaiseCriticalStageEffect(row.Param),
            MoveEffectKind.InflictCondition when Fits(row, chance: true, condition: true) =>
                new InflictConditionEffect(ToCondition(row), row.Chance),
            MoveEffectKind.InflictRandomStatus when Fits(row, chance: true) => new InflictRandomStatusEffect(row.Chance),
            MoveEffectKind.InflictConditionIfRaised when Fits(row, condition: true) =>
                new InflictConditionIfRaisedEffect(ToCondition(row)),
            MoveEffectKind.ChangeTargetStat when Fits(row, param: IsStageChange(row.Param), chance: true, stat: true) =>
                new ChangeTargetStatEffect(ToStat(row), row.Param, row.Chance),
            MoveEffectKind.ChangeSelfStat when Fits(row, param: IsStageChange(row.Param), chance: true, stat: true) =>
                new ChangeSelfStatEffect(ToStat(row), row.Param, row.Chance),
            MoveEffectKind.RaiseAllSelfStats when Fits(row, param: row.Param is >= 1 and <= 6, chance: true) =>
                new RaiseAllSelfStatsEffect(row.Param, row.Chance),
            MoveEffectKind.ResetTargetStats when Fits(row) => new ResetTargetStatsEffect(),
            MoveEffectKind.HealSelf when Fits(row, param: IsPercent(row.Param)) => new HealSelfEffect(row.Param),
            MoveEffectKind.Drain when Fits(row, param: IsPercent(row.Param)) => new DrainEffect(row.Param),
            MoveEffectKind.Recoil when Fits(row, param: IsPercent(row.Param)) => new RecoilEffect(row.Param),
            MoveEffectKind.CrashOnMiss when Fits(row, param: IsPercent(row.Param)) => new CrashOnMissEffect(row.Param),
            MoveEffectKind.PaySelfHp when Fits(row, param: IsPercent(row.Param)) => new PaySelfHpEffect(row.Param),
            MoveEffectKind.FaintSelf when Fits(row) => new FaintSelfEffect(),
            MoveEffectKind.Recharge when Fits(row) => new RechargeEffect(),
            MoveEffectKind.MultiHit when Fits(row, param: row.Param is 0 or (>= 2 and <= 5)) =>
                new MultiHitEffect(row.Param),
            MoveEffectKind.Protect when Fits(row) => new ProtectEffect(),
            MoveEffectKind.AlwaysHit when Fits(row) => new AlwaysHitEffect(),
            MoveEffectKind.IgnoreTargetStages when Fits(row) => new IgnoreTargetStagesEffect(),
            MoveEffectKind.UseTargetAttack when Fits(row) => new UseTargetAttackEffect(),
            MoveEffectKind.UsePhysicalDefense when Fits(row) => new UsePhysicalDefenseEffect(),
            MoveEffectKind.SuperEffectiveOnWater when Fits(row) => new SuperEffectiveOnWaterEffect(),
            MoveEffectKind.ThawBoth when Fits(row) => new ThawBothEffect(),
            MoveEffectKind.ReleaseSelf when Fits(row) => new ReleaseSelfEffect(),
            MoveEffectKind.FirstActionOnly when Fits(row) => new FirstActionOnlyEffect(),
            MoveEffectKind.FailIfDamaged when Fits(row) => new FailIfDamagedEffect(),
            MoveEffectKind.BlockedByTypeImmunity when Fits(row) => new BlockedByTypeImmunityEffect(),
            MoveEffectKind.DoublePowerIfTargetStatus when Fits(row) => new DoublePowerIfTargetStatusEffect(),
            MoveEffectKind.DoublePowerIfTargetPoisoned when Fits(row) => new DoublePowerIfTargetPoisonedEffect(),
            MoveEffectKind.DoublePowerIfSelfStatus when Fits(row) => new DoublePowerIfSelfStatusEffect(),
            MoveEffectKind.DoublePowerIfMovingLast when Fits(row) => new DoublePowerIfMovingLastEffect(),
            MoveEffectKind.DoublePowerIfDamaged when Fits(row) => new DoublePowerIfDamagedEffect(),
            MoveEffectKind.DoublePowerIfStatLowered when Fits(row) => new DoublePowerIfStatLoweredEffect(),
            MoveEffectKind.DoublePowerIfLastFailed when Fits(row) => new DoublePowerIfLastFailedEffect(),
            MoveEffectKind.DoublePowerByChance when Fits(row, chance: true) => new DoublePowerByChanceEffect(row.Chance),
            MoveEffectKind.PowerPerFaintedAlly when Fits(row, param: IsPercent(row.Param)) =>
                new PowerPerFaintedAllyEffect(row.Param),
            MoveEffectKind.PowerByTargetHp when Fits(row, param: row.Param is >= 1 and <= 200) =>
                new PowerByTargetHpEffect(row.Param),
            MoveEffectKind.PowerBySlowness when Fits(row) => new PowerBySlownessEffect(),
            MoveEffectKind.PowerBySpeed when Fits(row) => new PowerBySpeedEffect(),
            _ => throw Unsupported(row),
        };

        // 使わない列に値があるのは入力の誤りなので、無視せずに弾く。paramを省くと、paramを使わない効果になる。
        // statとconditionを使う効果の値の検査は、部品の型への変換で行う。
        private static bool Fits(
            MoveEffectsData row, bool? param = null, bool chance = false, bool stat = false, bool condition = false) =>
            (param ?? row.Param == 0)
            && (chance ? row.Chance is >= 1 and <= CertainChance : row.Chance == CertainChance)
            && (stat || row.Stat == BattleStatKind.None)
            && (condition || row.Condition == MoveConditionKind.None);

        private static bool IsStageChange(int param) => param is >= -6 and <= 6 and not 0;

        private static bool IsPercent(int param) => param is >= 1 and <= 100;

        private static BattleStat ToStat(MoveEffectsData row) => row.Stat switch
        {
            BattleStatKind.Attack => BattleStat.Attack,
            BattleStatKind.Defense => BattleStat.Defense,
            BattleStatKind.SpAttack => BattleStat.SpAttack,
            BattleStatKind.SpDefense => BattleStat.SpDefense,
            BattleStatKind.Speed => BattleStat.Speed,
            BattleStatKind.Accuracy => BattleStat.Accuracy,
            BattleStatKind.Evasion => BattleStat.Evasion,
            _ => throw Unsupported(row),
        };

        private static InflictedCondition ToCondition(MoveEffectsData row) => row.Condition switch
        {
            MoveConditionKind.Burn => InflictedCondition.Burn,
            MoveConditionKind.Paralysis => InflictedCondition.Paralysis,
            MoveConditionKind.Poison => InflictedCondition.Poison,
            MoveConditionKind.BadPoison => InflictedCondition.BadPoison,
            MoveConditionKind.Sleep => InflictedCondition.Sleep,
            MoveConditionKind.Freeze => InflictedCondition.Freeze,
            MoveConditionKind.Confusion => InflictedCondition.Confusion,
            MoveConditionKind.Flinch => InflictedCondition.Flinch,
            MoveConditionKind.LeechSeed => InflictedCondition.LeechSeed,
            MoveConditionKind.Bind => InflictedCondition.Bind,
            _ => throw Unsupported(row),
        };

        private static InvalidOperationException Unsupported(MoveEffectsData row) => new(
            $"move_effect_id {row.MoveEffectId} is not supported: effect={row.Effect}, param={row.Param}, "
            + $"chance={row.Chance}, stat={row.Stat}, condition={row.Condition}");
    }
}
