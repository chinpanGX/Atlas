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
            // 交代すると解除されるため、行動を処理する前に見ておく。
            bool forcedSwitchTurn = state.Player1.RequiresForcedSwitch || state.Player2.RequiresForcedSwitch;

            // 強制交代チェックSection: 前ターンで瀕死になった側はSwitch以外の行動を非行動化する。
            PlayerAction? p1Effective = ResolveForcedSwitch(state.Player1, player1Action);
            PlayerAction? p2Effective = ResolveForcedSwitch(state.Player2, player2Action);

            // 状態を変える前に調べる。同じターンに相手が交代すると解除されるが、選んだ時点では交代できないため。
            ThrowIfSwitchBlocked(state.Player1, p1Effective);
            ThrowIfSwitchBlocked(state.Player2, p2Effective);

            int turnNumber = state.AdvanceTurn();

            // 行動順決定Section
            var order = TurnResolver.DetermineOrder(state, p1Effective, p2Effective, random);

            var actions = new List<ActionLog>();
            BattleEndResult? battleEnd = null;

            // 行動実行Section: 行動順に1体ずつ処理。全滅による決着が付いたら即座に打ち切る。
            foreach (var (side, action) in order)
            {
                var outcome = action.Kind == ActionKind.Switch
                    ? ExecuteSwitch(state, side, action, forcedSwitchTurn)
                    : MoveExecutor.Execute(state, side, action, typeChart, random);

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

            IReadOnlyList<BattleEvent> endOfTurnEvents = Array.Empty<BattleEvent>();
            if (!forcedSwitchTurn)
            {
                if (battleEnd is null)
                {
                    (endOfTurnEvents, battleEnd) = EndOfTurnResolver.Resolve(state, random);
                }

                state.Player1.Active.Volatile.ClearTurnFlags();
                state.Player2.Active.Volatile.ClearTurnFlags();
                state.Player1.Active.Volatile.TurnsOnField++;
                state.Player2.Active.Volatile.TurnsOnField++;
            }

            var playersRequiringForcedSwitch = battleEnd is null
                ? CollectPlayersRequiringForcedSwitch(state)
                : Array.Empty<BattleSideId>();

            return new TurnResult(turnNumber, actions, playersRequiringForcedSwitch, battleEnd)
            {
                EndOfTurnEvents = endOfTurnEvents,
            };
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

        private static void ThrowIfSwitchBlocked(BattleSide side, PlayerAction? action)
        {
            if (action is { Kind: ActionKind.Switch } && !side.CanSwitch)
            {
                throw new ArgumentException("しめつけられている間は交代できません。", nameof(action));
            }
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
            BattleState state, BattleSideId side, PlayerAction action, bool forcedSwitchTurn)
        {
            var battleSide = state.GetSide(side);
            battleSide.SwitchTo(action.PartySlot, forcedSwitchTurn);

            var events = new List<BattleEvent> { new SwitchedInEvent(side, action.PartySlot, battleSide.Active.CurrentHp) };
            ReleaseBindBy(state, side, events);
            var log = new ActionLog(side, BattleActionKind.Switch, MoveIndex: null, action.PartySlot, events);

            return (log, null);
        }

        // 戻り値は実際に減ったHP。
        internal static int DamageActive(
            BattleState state, BattleSideId side, int amount, HpChangeCause cause, List<BattleEvent> events)
        {
            var battleSide = state.GetSide(side);
            var target = battleSide.Active;
            int before = target.CurrentHp;
            target.ApplyDamage(amount);
            int lost = before - target.CurrentHp;
            events.Add(new HpChangedEvent(side, battleSide.ActiveIndex, -lost, target.CurrentHp, cause));
            return lost;
        }

        // 倒れた側の後始末。全滅していれば決着を返す。
        internal static BattleEndResult? ResolveFaint(BattleState state, BattleSideId side, List<BattleEvent> events)
        {
            var battleSide = state.GetSide(side);
            events.Add(new FaintedEvent(side, battleSide.ActiveIndex));
            ReleaseBindBy(state, side, events);

            if (battleSide.AllFainted)
            {
                return new BattleEndResult(state.GetOpponentSideId(side), BattleEndReason.AllFainted);
            }

            battleSide.RequiresForcedSwitch = true;
            return null;
        }

        // しめつけは、かけた側が場を離れたら終わる。
        private static void ReleaseBindBy(BattleState state, BattleSideId leavingSide, List<BattleEvent> events) =>
            ConditionRules.EndVolatile(
                state, state.GetOpponentSideId(leavingSide), VolatileCondition.Bind, events);

        internal static ActionLog SkipLog(BattleSideId side, IReadOnlyList<BattleEvent> events) =>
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
