using System;
using System.Linq;

namespace Atlas.BattleCore
{
    // ダメージ計算Section(攻撃力決定/防御力決定/ダメージ算出)。
    public static class DamageCalculator
    {
        private const int GuaranteedCriticalStage = 3;
        private const int RandomMinPercent = 85;
        private const int RandomMaxPercent = 100;
        private const int ConfusionPower = 40;

        public static DamageResult Calculate(
            ParticipantStats attacker,
            ParticipantStats defender,
            MoveData move,
            ITypeChart typeChart,
            IRandomSource random,
            DamageModifiers modifiers = default)
        {
            double rawTypeMultiplier = move.Typeless
                ? 1d
                : ResolveRawTypeMultiplier(move.MoveType, defender, typeChart, modifiers.SuperEffectiveOnWater);
            var effectiveness = BucketEffectiveness(rawTypeMultiplier);

            if (rawTypeMultiplier == 0d)
            {
                // 急所と乱数より先に終える。効果が無い技で乱数列を進めないため。
                return new DamageResult(0, false, effectiveness);
            }

            bool critical = RollCritical(move, random);

            bool physical = move.Category == MoveCategory.Physical;
            var attackSource = modifiers.UseTargetAttack ? defender : attacker;

            // 急所は、攻撃側に不利な段階と防御側に有利な段階を無視する。
            int attackStage = critical ? Math.Max(0, modifiers.AttackStage) : modifiers.AttackStage;
            int defenseStage = critical ? Math.Min(0, modifiers.DefenseStage) : modifiers.DefenseStage;

            int a = StatStages.Apply(physical ? attackSource.Atk : attackSource.SpAtk, attackStage);
            int d = StatStages.Apply(
                physical || modifiers.UsePhysicalDefense ? defender.Def : defender.SpDef, defenseStage);

            // 本家と同じく、掛けるたびに端数を切り捨てる。順番を変えると結果が変わる。
            long value = BaseDamage(attacker.Level, modifiers.Power ?? move.BasePower, a, d);
            if (critical)
            {
                value = value * 3 / 2;
            }

            value = value * random.NextInt(RandomMinPercent, RandomMaxPercent) / 100;

            if (!move.Typeless && (move.MoveType == attacker.PrimaryType || move.MoveType == attacker.SecondaryType))
            {
                value = value * 3 / 2;
            }

            int damage = (int)Math.Floor(value * rawTypeMultiplier);

            if (modifiers.Burned && physical)
            {
                damage /= 2;
            }

            // 本家同様、無効でない限り最低保証ダメージ1。
            damage = Math.Max(1, damage);

            return new DamageResult(damage, critical, effectiveness);
        }

        // 急所と連続技の回数の乱数を引く前に、効果がないかを調べるために使う。
        internal static bool IsImmune(
            MoveData move, ParticipantStats defender, ITypeChart typeChart, bool superEffectiveOnWater) =>
            !move.Typeless
            && ResolveRawTypeMultiplier(move.MoveType, defender, typeChart, superEffectiveOnWater) == 0d;

        // こんらんの自分への攻撃。急所、タイプ一致、相性、やけどは使わない。
        internal static int CalculateConfusionDamage(
            ParticipantStats self, int attackStage, int defenseStage, IRandomSource random)
        {
            long value = BaseDamage(self.Level, ConfusionPower,
                StatStages.Apply(self.Atk, attackStage), StatStages.Apply(self.Def, defenseStage));
            value = value * random.NextInt(RandomMinPercent, RandomMaxPercent) / 100;
            return (int)Math.Max(1, value);
        }

        // floor(floor(floor(2*level/5+2) * base_power * A / D) / 50 + 2)。
        // 本家同様、各段階を整数演算(切り捨て)で行う。
        private static long BaseDamage(int level, int power, int attack, int defense)
        {
            long step1 = 2L * level / 5 + 2;
            long step2 = step1 * power * attack;
            long step3 = step2 / defense;
            return step3 / 50 + 2;
        }

        // ターン終了時のダメージ。切り捨てて、最低1。
        internal static int FractionDamage(int maxHp, int numerator, int denominator) =>
            Math.Max(1, maxHp * numerator / denominator);

        // 技による回復、吸収、反動、自分へのダメージ。四捨五入して、最低1。
        internal static int RoundedPercent(int value, int percent) =>
            Math.Max(1, (value * percent + 50) / 100);

        private static bool RollCritical(MoveData move, IRandomSource random)
        {
            int stage = move.Effects.OfType<ICriticalStageModifier>()
                .Aggregate(0, (current, effect) => effect.ModifyCriticalStage(current));

            if (stage >= GuaranteedCriticalStage)
            {
                return true;
            }

            int denominator = stage switch
            {
                2 => 2,
                1 => 8,
                _ => 24,
            };
            return random.NextInt(1, denominator) == 1;
        }

        // 単体タイプごとの倍率(0/0.5/1/2)を2回掛け合わせる。取り得る値は0/0.25/0.5/1/2/4。
        private static double ResolveRawTypeMultiplier(
            ElementType moveType, ParticipantStats defender, ITypeChart typeChart, bool superEffectiveOnWater)
        {
            double Against(ElementType defendType) =>
                superEffectiveOnWater && defendType == ElementType.Water
                    ? 2.0
                    : ToMultiplier(typeChart.GetEffectiveness(moveType, defendType));

            double multiplier = Against(defender.PrimaryType);
            if (defender.SecondaryType is { } secondaryType)
            {
                multiplier *= Against(secondaryType);
            }

            return multiplier;
        }

        private static double ToMultiplier(EffectivenessResult effectiveness) => effectiveness switch
        {
            EffectivenessResult.Immune => 0.0,
            EffectivenessResult.DoubleNotVeryEffective => 0.25,
            EffectivenessResult.NotVeryEffective => 0.5,
            EffectivenessResult.Normal => 1.0,
            EffectivenessResult.SuperEffective => 2.0,
            EffectivenessResult.DoubleSuperEffective => 4.0,
            _ => throw new ArgumentOutOfRangeException(nameof(effectiveness), effectiveness, null),
        };

        // 倍率を表示・報告用の段階に分ける。0.25倍・4倍は「超いまひとつ」「超バツグン」と表示するため
        // 0.5倍・2倍とは別の値にする。
        private static EffectivenessResult BucketEffectiveness(double rawMultiplier)
        {
            return rawMultiplier switch
            {
                0d => EffectivenessResult.Immune,
                < 0.5 => EffectivenessResult.DoubleNotVeryEffective,
                < 1.0 => EffectivenessResult.NotVeryEffective,
                > 2.0 => EffectivenessResult.DoubleSuperEffective,
                > 1.0 => EffectivenessResult.SuperEffective,
                _ => EffectivenessResult.Normal,
            };
        }
    }

    // 盤面の状況でダメージの計算を変える値。defaultなら何も変えない。
    public readonly struct DamageModifiers
    {
        // nullなら技の威力を使う。
        public int? Power { get; init; }

        // 攻撃に使う値と防御に使う値に掛ける段階。どの能力の段階を渡すかは呼び出し側が選ぶ。
        public int AttackStage { get; init; }
        public int DefenseStage { get; init; }

        public bool Burned { get; init; }
        public bool UseTargetAttack { get; init; }
        public bool UsePhysicalDefense { get; init; }
        public bool SuperEffectiveOnWater { get; init; }
    }

    public sealed record DamageResult(int Damage, bool Critical, EffectivenessResult Effectiveness);
}
