using Atlas.BattleCore;
using Atlas.BattleServer.Battle;

namespace Atlas.BattleServer.Tests
{
    public class BotMoveSelectorTests
    {
        private static readonly ParticipantStats Normal = new(50, 200, 100, 100, 100, 100, 100, ElementType.Normal, null);
        private static readonly ParticipantStats Ghost = Normal with { PrimaryType = ElementType.Ghost };
        private static readonly ParticipantStats Grass = Normal with { PrimaryType = ElementType.Grass };
        private static readonly int[] NoStages = new int[7];

        [Fact]
        public void Score_Attack_IsDamageRatioTimesAccuracy()
        {
            var move = Attack() with { Accuracy = 80 };
            // 威力50、攻撃と防御が同じLv50は24。タイプ一致で36
            Assert.Equal(36.0 / 200 * 0.8, Score(Input([move])), 10);
            Assert.Equal(36.0 / 100 * 0.8, Score(Input([move]) with { OpponentHpPercent = 50 }), 10);
            Assert.Equal(0.8, Score(Input([move]) with { OpponentHpPercent = 1 }), 10);
        }

        [Fact]
        public void Score_Heal_IsLostHpRatio()
        {
            var heal = Status(new HealSelfEffect(50));
            Assert.Equal(0.75 * 0.6, Score(Input([heal], hpPercent: 25)), 10);
        }

        [Fact]
        public void Score_ProtectAndOtherStatus()
        {
            Assert.Equal(0.1, Score(Input([Status(new ProtectEffect())])), 10);
            var lower = Status(new ChangeTargetStatEffect(BattleStat.Attack, -1, 100)) with { Accuracy = 50 };
            Assert.Equal(0.3 * 0.5, Score(Input([lower])), 10);
            // 相手が能力を上げるまで分からないので、失敗とは決めない
            var ifRaised = Status(new InflictConditionIfRaisedEffect(InflictedCondition.Burn));
            Assert.Equal(0.3, Score(Input([ifRaised])), 10);
        }

        [Fact]
        public void Score_IsZero_WhenMoveCannotWork()
        {
            var chart = new GhostImmuneChart();
            var ghost = Input([Attack()]) with { OpponentStats = Ghost };
            Assert.Equal(0, Score(ghost, chart));
            var blocked = Status(
                new InflictConditionEffect(InflictedCondition.Paralysis, 100), new BlockedByTypeImmunityEffect());
            Assert.Equal(0, Score(Input([blocked]) with { OpponentStats = Ghost }, chart));

            var seed = Status(new InflictConditionEffect(InflictedCondition.LeechSeed, 100));
            Assert.Equal(0, Score(Input([seed]) with { OpponentStats = Grass }));
            Assert.Equal(0, Score(Input([seed]) with { OpponentVolatiles = [VolatileCondition.LeechSeed] }));
            var burn = Status(new InflictConditionEffect(InflictedCondition.Burn, 100));
            Assert.Equal(0, Score(Input([burn]) with { OpponentStatus = StatusCondition.Poison }));

            var raise = Status(new ChangeSelfStatEffect(BattleStat.Attack, 1, 100));
            Assert.Equal(0, Score(Input([raise]) with { Stages = [6, 0, 0, 0, 0, 0, 0] }));
            var lower = Status(new ChangeTargetStatEffect(BattleStat.Speed, -1, 100));
            Assert.Equal(0, Score(Input([lower]) with { OpponentStages = [0, 0, 0, 0, -6, 0, 0] }));

            var first = Attack(new FirstActionOnlyEffect());
            Assert.True(Score(Input([first])) > 0);
            Assert.Equal(0, Score(Input([first]) with { TurnsOnField = 1 }));

            Assert.Equal(0, Score(Input([Status(new HealSelfEffect(50))])));
            Assert.Equal(0, Score(Input([Status(new ProtectEffect())]) with { ProtectChain = 1 }));
        }

        [Fact]
        public void Select_ChoosesInProportionToSquaredScore_AndSkipsZero()
        {
            // 点数は0、0.3、0.1。2乗の比は0:9:1
            var input = Input([
                Status(new HealSelfEffect(50)),
                Status(new ChangeTargetStatEffect(BattleStat.Attack, -1, 100)),
                Status(new ProtectEffect()),
            ]);

            Assert.Equal(1, Select(input, 1));
            Assert.Equal(1, Select(input, 899_999));
            Assert.Equal(2, Select(input, 900_001));
            Assert.Equal(2, Select(input, 1_000_000));
        }

        [Fact]
        public void Select_PicksUsableMoveWhenAllScoresAreZero_AndStruggleWithoutPp()
        {
            var heal = Status(new HealSelfEffect(50));
            var input = Input([heal, heal], pp: [0, 3]);

            Assert.Equal(1, Select(input, 0));
            Assert.Equal(BotMoveSelector.Struggle, Select(Input([heal], pp: [0]), 0));
        }

        private static int Select(BotMoveInput input, int roll) =>
            new BotMoveSelector(new FixedRandom(roll), new GhostImmuneChart()).Select(input);

        private static double Score(BotMoveInput input, ITypeChart? chart = null) =>
            new BotMoveSelector(new FixedRandom(0), chart ?? new GhostImmuneChart()).Score(input, 0);

        private static BotMoveInput Input(MoveData[] moves, int[]? pp = null, int hpPercent = 100) => new(
            [new BotPartyMember(Normal, moves, pp ?? moves.Select(m => m.MaxPp).ToArray(), hpPercent, StatusCondition.None)],
            0, NoStages, [], 0, 0, Normal, 100, StatusCondition.None, NoStages, []);

        private static MoveData Attack(params IBattleEffect[] effects) =>
            new(ElementType.Normal, MoveCategory.Physical, BasePower: 50, Accuracy: 100, MaxPp: 10) { Effects = effects };

        private static MoveData Status(params IBattleEffect[] effects) =>
            Attack(effects) with { Category = MoveCategory.Status, BasePower = 0 };

        private sealed class FixedRandom(int value) : IRandomSource
        {
            public int NextInt(int minInclusive, int maxInclusive) => value;
        }

        private sealed class GhostImmuneChart : ITypeChart
        {
            public EffectivenessResult GetEffectiveness(ElementType attackType, ElementType defendType) =>
                defendType == ElementType.Ghost ? EffectivenessResult.Immune : EffectivenessResult.Normal;
        }
    }
}
