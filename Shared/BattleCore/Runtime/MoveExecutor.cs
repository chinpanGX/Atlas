using System;
using System.Collections.Generic;

namespace Atlas.BattleCore
{
    // 技1つを、PPの消費から当たった後の処理まで受け持つ。
    internal static class MoveExecutor
    {
        internal static (ActionLog Log, BattleEndResult? BattleEnd) Execute(
            BattleState state,
            BattleSideId side,
            PlayerAction action,
            ITypeChart typeChart,
            IRandomSource random)
        {
            var attackerSide = state.GetSide(side);

            // 自身が同ターン中の先行行動で既に瀕死になっている場合は非行動(Skip)扱い。
            if (attackerSide.Active.IsFainted)
            {
                return (BattleEngine.SkipLog(side, Array.Empty<BattleEvent>()), null);
            }

            var defenderSideId = state.GetOpponentSideId(side);
            var defenderSide = state.GetSide(defenderSideId);
            var attacker = attackerSide.Active;
            var defender = defenderSide.Active;
            var move = attacker.Moves[action.MoveIndex];

            var events = new List<BattleEvent>();
            var log = new ActionLog(side, BattleActionKind.Move, action.MoveIndex, PartySlot: null, events);

            var (canMove, selfEnd) = BeforeMoveCheck.Check(state, side, random, events);
            if (!canMove)
            {
                return (log, selfEnd);
            }

            // PP消費: 命中/外れ/状態技に関わらず、技を選択した時点で1消費する
            attacker.ConsumeMovePp(action.MoveIndex);
            events.Add(new MoveUsedEvent(side, action.MoveIndex));

            // 命中判定Section
            int accuracyStage = attacker.Volatile.Stages[BattleStat.Accuracy] - defender.Volatile.Stages[BattleStat.Evasion];
            if (!TurnResolver.RollHit(move, random, accuracyStage))
            {
                events.Add(new MoveMissedEvent(side));
                return (log, null);
            }

            // 状態技(category=status)は追加効果を実装しない都合上、現状は効果なし。
            if (move.Category == MoveCategory.Status)
            {
                return (log, null);
            }

            // ダメージ付与Section(内部でダメージ計算Section: 攻撃力/防御力決定・ダメージ算出)
            bool physical = move.Category == MoveCategory.Physical;
            var modifiers = new DamageModifiers
            {
                AttackStage = attacker.Volatile.Stages[physical ? BattleStat.Attack : BattleStat.SpAttack],
                DefenseStage = defender.Volatile.Stages[physical ? BattleStat.Defense : BattleStat.SpDefense],
                Burned = attacker.Status == StatusCondition.Burn,
            };
            var damageResult = DamageCalculator.Calculate(
                attacker.Stats, defender.Stats, move, typeChart, random, modifiers);
            if (damageResult.Effectiveness == EffectivenessResult.Immune)
            {
                events.Add(new NoEffectEvent(defenderSideId, defenderSide.ActiveIndex));
                return (log, null);
            }

            defender.ApplyDamage(damageResult.Damage);
            events.Add(new MoveDamagedEvent(defenderSideId, defenderSide.ActiveIndex, damageResult.Damage,
                defender.CurrentHp, damageResult.Critical, damageResult.Effectiveness));

            // 瀕死チェックSection
            BattleEndResult? battleEnd = null;
            if (defender.IsFainted)
            {
                battleEnd = BattleEngine.ResolveFaint(state, defenderSideId, events);
            }
            else if (move.MoveType == ElementType.Fire && !move.Typeless && defender.Status == StatusCondition.Freeze)
            {
                ConditionRules.CureStatus(state, defenderSideId, events);
            }

            return (log, battleEnd);
        }
    }
}
