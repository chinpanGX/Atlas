using System.Collections.Generic;

namespace Atlas.BattleCore
{
    // 行動順決定Section・命中判定Section。
    public static class TurnResolver
    {
        // 交代は必ず技より先。技同士は優先度が高い方、次に実効speedが高い方が先で、同値ならランダム。
        // 行動が無い側(null)は結果に含まれない。
        public static IReadOnlyList<(BattleSideId Side, PlayerAction Action)> DetermineOrder(
            BattleState state,
            PlayerAction? player1Action,
            PlayerAction? player2Action,
            IRandomSource random)
        {
            var actions = new List<(BattleSideId Side, PlayerAction Action)>();
            if (player1Action is { } p1)
            {
                actions.Add((BattleSideId.Player1, p1));
            }

            if (player2Action is { } p2)
            {
                actions.Add((BattleSideId.Player2, p2));
            }

            if (actions.Count < 2)
            {
                return actions;
            }

            var (sideA, actionA) = actions[0];
            var (sideB, actionB) = actions[1];

            bool aFirst;
            bool aSwitches = actionA.Kind == ActionKind.Switch;
            if (aSwitches != (actionB.Kind == ActionKind.Switch))
            {
                // 交代 > 技
                aFirst = aSwitches;
            }
            else if (aSwitches)
            {
                // 両者交代: どちらが先でも盤面に影響しないためP1を先とする
                aFirst = true;
            }
            else
            {
                int priorityA = BattleEngine.MoveOf(state, sideA, actionA).Priority;
                int priorityB = BattleEngine.MoveOf(state, sideB, actionB).Priority;
                int speedA = state.GetSide(sideA).Active.EffectiveSpeed;
                int speedB = state.GetSide(sideB).Active.EffectiveSpeed;
                aFirst = priorityA != priorityB ? priorityA > priorityB
                    : speedA != speedB ? speedA > speedB
                    : random.NextInt(0, 1) == 0;
            }

            return aFirst
                ? actions
                : new List<(BattleSideId Side, PlayerAction Action)> { actions[1], actions[0] };
        }

        // 乱数(1〜100) <= 段階を掛けた命中率 なら命中。
        // accuracyStageは、使う側の命中の段階から受ける側の回避の段階を引いた値。
        public static bool RollHit(MoveData move, IRandomSource random, int accuracyStage = 0) =>
            random.NextInt(1, 100) <= StatStages.ApplyAccuracy(move.Accuracy, accuracyStage);
    }
}
