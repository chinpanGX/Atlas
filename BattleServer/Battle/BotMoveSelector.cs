using Atlas.BattleCore;

namespace Atlas.BattleServer.Battle
{
    // 自分の選出1枠分。HPは、人に見えるものと同じ%で持つ。
    public sealed record BotPartyMember(
        ParticipantStats Stats,
        IReadOnlyList<MoveData> Moves,
        IReadOnlyList<int> CurrentPp,
        int HpPercent,
        StatusCondition Status);

    // ボットが技を選ぶときに分かっていること。段階はBattleStatの順。
    public sealed record BotMoveInput(
        IReadOnlyList<BotPartyMember> Party,
        int ActiveIndex,
        IReadOnlyList<int> Stages,
        IReadOnlyCollection<VolatileCondition> Volatiles,
        int TurnsOnField,
        int ProtectChain,
        ParticipantStats OpponentStats,
        int OpponentHpPercent,
        StatusCondition OpponentStatus,
        IReadOnlyList<int> OpponentStages,
        IReadOnlyCollection<VolatileCondition> OpponentVolatiles);

    // 失敗すると分かる技と効果がない技を除き、点数の2乗に比例した確率で技を選ぶ。
    public sealed class BotMoveSelector(IRandomSource random, ITypeChart typeChart)
    {
        public const int Struggle = -1;

        private const double HealWeight = 0.6;
        private const double ProtectScore = 0.1;
        private const double StatusScore = 0.3;
        private const int RollResolution = 1_000_000;

        // 相手の技は分からないが、状態の組み立てには1つ以上要る。
        private static readonly MoveData[] UnknownMoves =
            [new(ElementType.Normal, MoveCategory.Status, BasePower: 0, Accuracy: 100, MaxPp: 1)];

        // 戻り値は技の番号。PPがすべて0ならStruggle。
        public int Select(BotMoveInput input)
        {
            var pp = input.Party[input.ActiveIndex].CurrentPp;
            var usable = Enumerable.Range(0, pp.Count).Where(i => pp[i] > 0).ToArray();
            if (usable.Length == 0)
            {
                return Struggle;
            }

            var weights = usable.Select(i => Math.Pow(Score(input, i), 2)).ToArray();
            double total = weights.Sum();
            if (total <= 0)
            {
                return usable[random.NextInt(0, usable.Length - 1)];
            }

            double rest = total * random.NextInt(1, RollResolution) / RollResolution;
            for (int i = 0; i < usable.Length; i++)
            {
                rest -= weights[i];
                if (weights[i] > 0 && rest <= 0)
                {
                    return usable[i];
                }
            }

            // 小数の誤差で残った場合。
            return usable[Array.FindLastIndex(weights, w => w > 0)];
        }

        public double Score(BotMoveInput input, int moveIndex)
        {
            var state = Restore(input);
            var preview = MovePreview.Evaluate(state, BattleSideId.Player1, moveIndex, typeChart);
            if (preview.Fails)
            {
                return 0;
            }

            var user = state.Player1.Active;
            var move = user.Moves[moveIndex];
            double hitChance = preview.HitChance / 100.0;
            if (move.Category != MoveCategory.Status)
            {
                return Math.Min(1, (double)preview.Damage / state.Player2.Active.CurrentHp) * hitChance;
            }

            if (move.Effects.OfType<HealSelfEffect>().Any())
            {
                return (1 - (double)user.CurrentHp / user.Stats.Hp) * HealWeight;
            }

            if (move.Effects.OfType<ProtectEffect>().Any())
            {
                return input.ProtectChain > 0 ? 0 : ProtectScore;
            }

            return StatusScore * hitChance;
        }

        // 自分をPlayer1、相手をPlayer2にした盤面。
        private static BattleState Restore(BotMoveInput input)
        {
            var party = input.Party.Select((member, i) =>
            {
                bool active = i == input.ActiveIndex;
                return PachimonState.Restore(
                    member.Stats, member.Moves, Hp(member.Stats, member.HpPercent), member.CurrentPp, member.Status,
                    active ? input.Stages : null, active ? input.Volatiles : null,
                    active ? input.TurnsOnField : 0, active ? input.ProtectChain : 0);
            }).ToArray();
            var opponent = PachimonState.Restore(
                input.OpponentStats, UnknownMoves, Hp(input.OpponentStats, input.OpponentHpPercent),
                status: input.OpponentStatus, stages: input.OpponentStages, volatiles: input.OpponentVolatiles);

            return new BattleState(new BattleSide(party, input.ActiveIndex), new BattleSide([opponent]));
        }

        private static int Hp(ParticipantStats stats, int percent) =>
            percent <= 0 ? 0 : Math.Max(1, (stats.Hp * percent + 50) / 100);
    }
}
