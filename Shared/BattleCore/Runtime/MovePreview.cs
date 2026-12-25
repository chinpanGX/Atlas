using System.Collections.Generic;
using System.Linq;

namespace Atlas.BattleCore
{
    // 技を使った結果の見込み。Damageは攻撃技だけが持つ。HitChanceは0〜100。
    public sealed record MovePreviewResult(bool Fails, int Damage, int HitChance);

    // 盤面を変えずに、技を使った結果を見積もる。条件と式は、対戦で使うものをそのまま呼ぶ。
    public static class MovePreview
    {
        // 回数が乱数で決まる連続技を、何回として見積もるか。
        private const int ExpectedHits = 3;

        private static readonly MovePreviewResult Failure = new(true, 0, 0);

        public static MovePreviewResult Evaluate(
            BattleState state, BattleSideId side, int moveIndex, ITypeChart typeChart)
        {
            var move = state.GetSide(side).Active.Moves[moveIndex];
            var context = new EffectContext(state, side, move, new EdgeRandom(highest: true), new List<BattleEvent>())
            {
                // 行動順は分からないため、後攻で強くなる技は強くならない側で見積もる。
                OpponentWillMove = true,
            };
            var user = context.User;
            var target = context.Target;
            bool targetsOpponent = MoveExecutor.TargetsOpponent(move);

            if (!MoveExecutor.CanUse(context)
                || (targetsOpponent && MoveExecutor.IsImmune(move, target.Stats, typeChart)))
            {
                return Failure;
            }

            int hitChance = !targetsOpponent || move.Effects.OfType<AlwaysHitEffect>().Any()
                ? 100
                : System.Math.Min(100, StatStages.ApplyAccuracy(
                    move.Accuracy, MoveExecutor.AccuracyStage(move, user.Volatile, target.Volatile)));

            if (move.Category == MoveCategory.Status)
            {
                return ChangesNothing(state, side, move) ? Failure : new MovePreviewResult(false, 0, hitChance);
            }

            var modifiers = MoveExecutor.BuildModifiers(context, user.Volatile,
                move.Effects.OfType<IPowerModifier>().Where(m => m is not DoublePowerByChanceEffect));

            // 必ず急所になる技も、急所なしで見積もる。
            var withoutCritical = move with
            {
                Effects = move.Effects.Where(e => e is not ICriticalStageModifier).ToArray(),
            };
            int damage = DamageCalculator.Calculate(
                user.Stats, target.Stats, withoutCritical, typeChart, context.Random, modifiers).Damage;
            var multiHit = move.Effects.OfType<MultiHitEffect>().FirstOrDefault();
            int hits = multiHit is null ? 1 : multiHit.Hits > 0 ? multiHit.Hits : ExpectedHits;
            return new MovePreviewResult(false, damage * hits, hitChance);
        }

        // 変化技の効果を盤面の写しに当てて、何も起きないかを調べる。確率の効果は起きる側で見る。
        private static bool ChangesNothing(BattleState state, BattleSideId side, MoveData move)
        {
            var copy = new BattleState(CopyOf(state.Player1), CopyOf(state.Player2));
            var events = new List<BattleEvent>();
            var context = new EffectContext(copy, side, move, new EdgeRandom(highest: false), events);

            // 種類が乱数で決まる状態異常は、どれか1つは付くため、状態異常でなければ失敗と決めない。
            if (move.Effects.OfType<InflictRandomStatusEffect>().Any() && context.Target.Status == StatusCondition.None)
            {
                return false;
            }

            foreach (var effect in move.Effects.OfType<IAfterHitEffect>())
            {
                effect.Apply(context);
            }

            // 上限か下限の能力変化は、起きたことには出るが、何も変えていない。
            return events.Count > 0
                ? events.All(e => e is StatChangedEvent { Applied: 0 })
                : !context.Applied && (context.Failed || context.TypeImmune);
        }

        private static BattleSide CopyOf(BattleSide side) =>
            new(side.Party.Select(p => p.Clone()).ToArray(), side.ActiveIndex);

        // 範囲の端を返す。最大なら、急所と確率の効果が起きず、ダメージの乱数は100になる。
        private sealed class EdgeRandom : IRandomSource
        {
            private readonly bool highest;

            public EdgeRandom(bool highest) => this.highest = highest;

            public int NextInt(int minInclusive, int maxInclusive) => highest ? maxInclusive : minInclusive;
        }
    }
}
