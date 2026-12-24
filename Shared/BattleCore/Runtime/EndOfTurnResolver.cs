#nullable enable
using System;
using System.Collections.Generic;

namespace Atlas.BattleCore
{
    // ターン終了時の効果を処理する。
    internal static class EndOfTurnResolver
    {
        private const int MaxBadPoisonCount = 15;

        private delegate void Effect(BattleState state, BattleSideId side, List<BattleEvent> events);

        // 効果の種類の順。並びを変えると結果が変わる。
        private static readonly Effect[] Effects = { LeechSeed, Poison, Burn, Bind };

        internal static (IReadOnlyList<BattleEvent> Events, BattleEndResult? BattleEnd) Resolve(
            BattleState state, IRandomSource random)
        {
            var events = new List<BattleEvent>();
            // 順番は1ターンに1回だけ決めて、全種類で使う。
            var order = DetermineOrder(state, random);

            foreach (var effect in Effects)
            {
                foreach (var side in order)
                {
                    var active = state.GetSide(side).Active;
                    if (active.IsFainted)
                    {
                        continue;
                    }

                    effect(state, side, events);

                    // やどりぎは自分側しか減らさないため、調べるのはこの側だけでよい。
                    if (active.IsFainted && BattleEngine.ResolveFaint(state, side, events) is { } end)
                    {
                        return (events, end);
                    }
                }
            }

            return (events, null);
        }

        private static BattleSideId[] DetermineOrder(BattleState state, IRandomSource random)
        {
            var first = state.Player1.Active;
            var second = state.Player2.Active;
            int speed1 = first.EffectiveSpeed;
            int speed2 = second.EffectiveSpeed;

            // 片方にしか効果が無ければ順番は結果に関わらないため、乱数を引かない。
            bool player1First = speed1 != speed2
                ? speed1 > speed2
                : !HasEffect(first) || !HasEffect(second) || random.NextInt(0, 1) == 0;

            return player1First
                ? new[] { BattleSideId.Player1, BattleSideId.Player2 }
                : new[] { BattleSideId.Player2, BattleSideId.Player1 };
        }

        private static bool HasEffect(PachimonState pachimon) =>
            !pachimon.IsFainted
            && (pachimon.Volatile.Seeded
                || pachimon.Volatile.BindLeft is not null
                || pachimon.Status is StatusCondition.Burn or StatusCondition.Poison or StatusCondition.BadPoison);

        private static void LeechSeed(BattleState state, BattleSideId side, List<BattleEvent> events)
        {
            var target = state.GetSide(side).Active;
            var opponentId = state.GetOpponentSideId(side);
            var opponent = state.GetSide(opponentId);
            if (!target.Volatile.Seeded || opponent.Active.IsFainted)
            {
                return;
            }

            int drained = BattleEngine.DamageActive(state, side,
                DamageCalculator.FractionDamage(target.Stats.Hp, 1, 8), HpChangeCause.LeechSeed, events);

            int healed = opponent.Active.Heal(drained);
            if (healed > 0)
            {
                events.Add(new HpChangedEvent(opponentId, opponent.ActiveIndex, healed,
                    opponent.Active.CurrentHp, HpChangeCause.LeechSeedHeal));
            }
        }

        private static void Poison(BattleState state, BattleSideId side, List<BattleEvent> events)
        {
            var target = state.GetSide(side).Active;
            int damage;
            if (target.Status == StatusCondition.Poison)
            {
                damage = DamageCalculator.FractionDamage(target.Stats.Hp, 1, 8);
            }
            else if (target.Status == StatusCondition.BadPoison)
            {
                target.StatusCount = Math.Min(target.StatusCount + 1, MaxBadPoisonCount);
                damage = DamageCalculator.FractionDamage(target.Stats.Hp, target.StatusCount, 16);
            }
            else
            {
                return;
            }

            BattleEngine.DamageActive(state, side, damage, HpChangeCause.Poison, events);
        }

        private static void Burn(BattleState state, BattleSideId side, List<BattleEvent> events)
        {
            var target = state.GetSide(side).Active;
            if (target.Status == StatusCondition.Burn)
            {
                BattleEngine.DamageActive(state, side,
                    DamageCalculator.FractionDamage(target.Stats.Hp, 1, 16), HpChangeCause.Burn, events);
            }
        }

        private static void Bind(BattleState state, BattleSideId side, List<BattleEvent> events)
        {
            var target = state.GetSide(side).Active;
            if (target.Volatile.BindLeft is not { } left)
            {
                return;
            }

            BattleEngine.DamageActive(state, side,
                DamageCalculator.FractionDamage(target.Stats.Hp, 1, 8), HpChangeCause.Bind, events);
            if (target.IsFainted)
            {
                return;
            }

            if (left > 1)
            {
                target.Volatile.BindLeft = left - 1;
            }
            else
            {
                ConditionRules.EndVolatile(state, side, VolatileCondition.Bind, events);
            }
        }
    }
}
