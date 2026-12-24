using System;
using System.Collections.Generic;

namespace Atlas.BattleCore
{
    // Atlas.BattleCoreの唯一の公開エントリポイント。呼び出し側(Client Mock/バトルサーバーの
    // Hub実装)はターン処理Section以下の内部構造(Section)を知らなくてよい。
    public static class BattleEngine
    {
        public static TurnResult ProcessTurn(
            BattleState state,
            PlayerAction? player1Action,
            PlayerAction? player2Action,
            ITypeChart typeChart,
            IRandomSource random)
        {
            int turnNumber = state.AdvanceTurn();
            // 交代すると解除されるため、行動を処理する前に見ておく。
            bool forcedSwitchTurn = state.Player1.RequiresForcedSwitch || state.Player2.RequiresForcedSwitch;

            // 強制交代チェックSection: 前ターンで瀕死になった側はSwitch以外の行動を非行動化する。
            PlayerAction? p1Effective = ResolveForcedSwitch(state.Player1, player1Action);
            PlayerAction? p2Effective = ResolveForcedSwitch(state.Player2, player2Action);

            // 行動順決定Section
            var order = TurnResolver.DetermineOrder(state, p1Effective, p2Effective, random);

            var actions = new List<ActionLog>();
            BattleEndResult? battleEnd = null;

            // 行動実行Section: 行動順に1体ずつ処理。全滅による決着が付いたら即座に打ち切る。
            foreach (var (side, action) in order)
            {
                var outcome = action.Kind == ActionKind.Switch
                    ? ExecuteSwitch(state, side, action)
                    : ExecuteMove(state, side, action, typeChart, random);

                actions.Add(outcome.Log);

                if (outcome.BattleEnd is { } end)
                {
                    battleEnd = end;
                    break;
                }
            }

            // 実際に処理されなかった側(非行動・強制交代未対応・タイムアウト)をSkipとして報告する。
            AppendSkipIfNeeded(actions, state, BattleSideId.Player1, p1Effective, forcedSwitchTurn);
            AppendSkipIfNeeded(actions, state, BattleSideId.Player2, p2Effective, forcedSwitchTurn);

            var playersRequiringForcedSwitch = battleEnd is null
                ? CollectPlayersRequiringForcedSwitch(state)
                : Array.Empty<BattleSideId>();

            return new TurnResult(turnNumber, actions, playersRequiringForcedSwitch, battleEnd);
        }

        private static PlayerAction? ResolveForcedSwitch(BattleSide side, PlayerAction? action)
        {
            if (!side.RequiresForcedSwitch)
            {
                return action;
            }

            if (action is { Kind: ActionKind.Switch })
            {
                return action;
            }

            // 強制交代未対応 → 非行動
            return null;
        }

        private static void AppendSkipIfNeeded(
            List<ActionLog> actions, BattleState state, BattleSideId side, PlayerAction? effectiveAction, bool forcedSwitchTurn)
        {
            if (effectiveAction is not null)
            {
                return;
            }

            // 交代を待っていた側や、倒れた側には「行動できなかった」と知らせない。
            bool silent = forcedSwitchTurn || state.GetSide(side).Active.IsFainted;
            actions.Add(SkipLog(side, silent ? Array.Empty<BattleEvent>() : new BattleEvent[] { new CouldNotActEvent(side) }));
        }

        private static (ActionLog Log, BattleEndResult? BattleEnd) ExecuteSwitch(
            BattleState state, BattleSideId side, PlayerAction action)
        {
            var battleSide = state.GetSide(side);
            battleSide.SwitchTo(action.PartySlot);

            var log = new ActionLog(side, BattleActionKind.Switch, MoveIndex: null, action.PartySlot,
                new BattleEvent[] { new SwitchedInEvent(side, action.PartySlot, battleSide.Active.CurrentHp) });

            return (log, null);
        }

        private static (ActionLog Log, BattleEndResult? BattleEnd) ExecuteMove(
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
                return (SkipLog(side, Array.Empty<BattleEvent>()), null);
            }

            var defenderSideId = state.GetOpponentSideId(side);
            var defenderSide = state.GetSide(defenderSideId);
            var attacker = attackerSide.Active;
            var defender = defenderSide.Active;
            var move = attacker.Moves[action.MoveIndex];

            // PP消費: 命中/外れ/状態技に関わらず、技を選択した時点で1消費する
            attacker.ConsumeMovePp(action.MoveIndex);

            var events = new List<BattleEvent> { new MoveUsedEvent(side, action.MoveIndex) };
            var log = new ActionLog(side, BattleActionKind.Move, action.MoveIndex, PartySlot: null, events);

            // 命中判定Section
            if (!TurnResolver.RollHit(move, random))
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
            var damageResult = DamageCalculator.Calculate(attacker.Stats, defender.Stats, move, typeChart, random);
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
                events.Add(new FaintedEvent(defenderSideId, defenderSide.ActiveIndex));
                if (defenderSide.AllFainted)
                {
                    battleEnd = new BattleEndResult(side, BattleEndReason.AllFainted);
                }
                else
                {
                    defenderSide.RequiresForcedSwitch = true;
                }
            }

            return (log, battleEnd);
        }

        private static ActionLog SkipLog(BattleSideId side, IReadOnlyList<BattleEvent> events) =>
            new(side, BattleActionKind.Skip, MoveIndex: null, PartySlot: null, events);

        private static IReadOnlyList<BattleSideId> CollectPlayersRequiringForcedSwitch(BattleState state)
        {
            var result = new List<BattleSideId>();
            if (state.Player1.RequiresForcedSwitch)
            {
                result.Add(BattleSideId.Player1);
            }

            if (state.Player2.RequiresForcedSwitch)
            {
                result.Add(BattleSideId.Player2);
            }

            return result;
        }
    }
}
