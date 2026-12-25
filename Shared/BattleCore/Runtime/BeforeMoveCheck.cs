#nullable enable
using System.Collections.Generic;

namespace Atlas.BattleCore
{
    // 技を使う前に動けるかを調べる。動けないときはPPを減らさないため、技の処理より先に呼ぶ。
    internal static class BeforeMoveCheck
    {
        private const int MaxSleepAttempts = 3;
        private const int MaxFreezeAttempts = 3;
        private const int ThawPercent = 25;
        private const int WakeDenominator = 3;
        private const int ConfusionHitDenominator = 3;
        private const int ParalysisDenominator = 8;

        internal static (bool CanMove, BattleEndResult? BattleEnd) Check(
            BattleState state, BattleSideId side, bool thawsSelf, IRandomSource random, List<BattleEvent> events)
        {
            var attacker = state.GetSide(side).Active;

            // こおりでも使える技は、乱数を引かずに自分を治す。
            if (thawsSelf && attacker.Status == StatusCondition.Freeze)
            {
                ConditionRules.CureStatus(state, side, events);
            }

            if (attacker.Status is StatusCondition.Sleep or StatusCondition.Freeze)
            {
                bool sleeping = attacker.Status == StatusCondition.Sleep;
                attacker.StatusCount++;

                // ねむりの1回目は必ず動けない。上限の回は乱数を引かずに治る。
                bool cured = sleeping
                    ? attacker.StatusCount >= MaxSleepAttempts
                        || (attacker.StatusCount > 1 && random.NextInt(1, WakeDenominator) == 1)
                    : attacker.StatusCount >= MaxFreezeAttempts || random.NextInt(1, 100) <= ThawPercent;
                if (!cured)
                {
                    events.Add(new ActionPreventedEvent(
                        side, sleeping ? ActionPreventionReason.Sleep : ActionPreventionReason.Freeze));
                    return (false, null);
                }

                ConditionRules.CureStatus(state, side, events);
            }

            if (attacker.Volatile.Flinched)
            {
                events.Add(new ActionPreventedEvent(side, ActionPreventionReason.Flinch));
                return (false, null);
            }

            if (attacker.Volatile.ConfusionLeft is { } left)
            {
                if (left == 0)
                {
                    ConditionRules.EndVolatile(state, side, VolatileCondition.Confusion, events);
                }
                else
                {
                    attacker.Volatile.ConfusionLeft = left - 1;
                    events.Add(new VolatileChangedEvent(side, VolatileCondition.Confusion, VolatilePhase.Active));
                    if (random.NextInt(1, ConfusionHitDenominator) == 1)
                    {
                        return (false, HitSelf(state, side, random, events));
                    }
                }
            }

            if (attacker.Status == StatusCondition.Paralysis && random.NextInt(1, ParalysisDenominator) == 1)
            {
                events.Add(new ActionPreventedEvent(side, ActionPreventionReason.Paralysis));
                return (false, null);
            }

            return (true, null);
        }

        private static BattleEndResult? HitSelf(
            BattleState state, BattleSideId side, IRandomSource random, List<BattleEvent> events)
        {
            var attacker = state.GetSide(side).Active;
            int damage = DamageCalculator.CalculateConfusionDamage(
                attacker.Stats,
                attacker.Volatile.Stages[BattleStat.Attack],
                attacker.Volatile.Stages[BattleStat.Defense],
                random);
            BattleEngine.DamageActive(state, side, damage, HpChangeCause.Confusion, events);

            return attacker.IsFainted ? BattleEngine.ResolveFaint(state, side, events) : null;
        }
    }
}
