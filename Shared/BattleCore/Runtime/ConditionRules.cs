using System.Collections.Generic;

namespace Atlas.BattleCore
{
    internal enum ConditionResult
    {
        Applied,
        TypeImmune,
        AlreadyAffected,
    }

    // 状態異常と重ねてかかるものを付ける、治す。かからない条件はここだけに置く。
    internal static class ConditionRules
    {
        private const int ConfusionMinTurns = 1;
        private const int ConfusionMaxTurns = 4;
        private const int BindMinTurns = 4;
        private const int BindMaxTurns = 5;

        internal static ConditionResult ApplyStatus(
            BattleState state, BattleSideId side, StatusCondition status, List<BattleEvent> events)
        {
            var battleSide = state.GetSide(side);
            var target = battleSide.Active;

            // タイプとすでにかかっている場合の両方に当てはまるときは、タイプを理由にする。
            bool immune = status switch
            {
                StatusCondition.Burn => target.HasType(ElementType.Fire),
                StatusCondition.Paralysis => target.HasType(ElementType.Electric),
                StatusCondition.Poison or StatusCondition.BadPoison =>
                    target.HasType(ElementType.Poison) || target.HasType(ElementType.Steel),
                StatusCondition.Freeze => target.HasType(ElementType.Ice),
                _ => false,
            };
            if (immune)
            {
                return ConditionResult.TypeImmune;
            }

            if (target.Status != StatusCondition.None)
            {
                return ConditionResult.AlreadyAffected;
            }

            target.Status = status;
            target.StatusCount = 0;
            events.Add(new StatusInflictedEvent(side, battleSide.ActiveIndex, status));
            return ConditionResult.Applied;
        }

        internal static void CureStatus(BattleState state, BattleSideId side, List<BattleEvent> events)
        {
            var battleSide = state.GetSide(side);
            var target = battleSide.Active;
            var status = target.Status;
            if (status == StatusCondition.None)
            {
                return;
            }

            target.Status = StatusCondition.None;
            target.StatusCount = 0;
            events.Add(new StatusCuredEvent(side, battleSide.ActiveIndex, status));
        }

        // 続く回数の乱数は、付くと決まったときだけ引く。
        internal static ConditionResult ApplyVolatile(
            BattleState state, BattleSideId side, VolatileCondition condition, IRandomSource random,
            List<BattleEvent> events)
        {
            var target = state.GetSide(side).Active;
            var volatileState = target.Volatile;

            if (condition == VolatileCondition.LeechSeed && target.HasType(ElementType.Grass))
            {
                return ConditionResult.TypeImmune;
            }

            bool already = condition switch
            {
                VolatileCondition.Confusion => volatileState.ConfusionLeft is not null,
                VolatileCondition.LeechSeed => volatileState.Seeded,
                _ => volatileState.BindLeft is not null,
            };
            if (already)
            {
                return ConditionResult.AlreadyAffected;
            }

            switch (condition)
            {
                case VolatileCondition.Confusion:
                    volatileState.ConfusionLeft = random.NextInt(ConfusionMinTurns, ConfusionMaxTurns);
                    break;
                case VolatileCondition.LeechSeed:
                    volatileState.Seeded = true;
                    break;
                default:
                    volatileState.BindLeft = random.NextInt(BindMinTurns, BindMaxTurns);
                    break;
            }

            events.Add(new VolatileChangedEvent(side, condition, VolatilePhase.Started));
            return ConditionResult.Applied;
        }

        internal static void EndVolatile(
            BattleState state, BattleSideId side, VolatileCondition condition, List<BattleEvent> events)
        {
            var volatileState = state.GetSide(side).Active.Volatile;
            bool affected;
            switch (condition)
            {
                case VolatileCondition.Confusion:
                    affected = volatileState.ConfusionLeft is not null;
                    volatileState.ConfusionLeft = null;
                    break;
                case VolatileCondition.LeechSeed:
                    affected = volatileState.Seeded;
                    volatileState.Seeded = false;
                    break;
                default:
                    affected = volatileState.BindLeft is not null;
                    volatileState.BindLeft = null;
                    break;
            }

            if (affected)
            {
                events.Add(new VolatileChangedEvent(side, condition, VolatilePhase.Ended));
            }
        }
    }
}
