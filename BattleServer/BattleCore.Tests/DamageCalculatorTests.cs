using NUnit.Framework;

namespace Atlas.BattleCore.Tests
{
    public class DamageCalculatorTests
    {
        private static ParticipantStats MakeStats(
            int atk = 100, int def = 100, ElementType primary = ElementType.Water, ElementType? secondary = null) =>
            new(Level: 50, Hp: 150, Atk: atk, Def: def, SpAtk: atk, SpDef: def, Speed: 50,
                PrimaryType: primary, SecondaryType: secondary);

        private static MoveData MakeMove(
            ElementType moveType = ElementType.Normal, MoveCategory category = MoveCategory.Physical,
            int basePower = 80, int accuracy = 100, int maxPp = 15) =>
            new(moveType, category, basePower, accuracy, maxPp);

        [Test]
        public void Calculate_NoStabNoCritNormalType_MatchesBaseFormula()
        {
            var attacker = MakeStats(atk: 100, primary: ElementType.Water);
            var defender = MakeStats(def: 100, primary: ElementType.Fire);
            var move = MakeMove(moveType: ElementType.Normal, basePower: 80);
            var random = new FixedRandomSource(ints: new[] { 5, 100 });
            var typeChart = new StaticTypeChart();

            // floor(floor(floor(2*50/5+2)*80*100/100)/50+2) = floor(floor(22*80)/50+2) = 37
            var result = DamageCalculator.Calculate(attacker, defender, move, typeChart, random);

            Assert.AreEqual(37, result.Damage);
            Assert.IsFalse(result.Critical);
            Assert.AreEqual(EffectivenessResult.Normal, result.Effectiveness);
        }

        [Test]
        public void Calculate_StabApplies_MultipliesBy1Point5()
        {
            var attacker = MakeStats(atk: 100, primary: ElementType.Normal);
            var defender = MakeStats(def: 100, primary: ElementType.Fire);
            var move = MakeMove(moveType: ElementType.Normal, basePower: 80);
            var random = new FixedRandomSource(ints: new[] { 5, 100 });
            var typeChart = new StaticTypeChart();

            var result = DamageCalculator.Calculate(attacker, defender, move, typeChart, random);

            Assert.AreEqual(55, result.Damage); // floor(37 * 1.5)
        }

        [Test]
        public void Calculate_CriticalHit_MultipliesBy1Point5()
        {
            var attacker = MakeStats(atk: 100, primary: ElementType.Water);
            var defender = MakeStats(def: 100, primary: ElementType.Fire);
            var move = MakeMove(moveType: ElementType.Normal, basePower: 80);
            var random = new FixedRandomSource(ints: new[] { 1, 100 });
            var typeChart = new StaticTypeChart();

            var result = DamageCalculator.Calculate(attacker, defender, move, typeChart, random);

            Assert.IsTrue(result.Critical);
            Assert.AreEqual(55, result.Damage); // floor(37 * 1.5)
        }

        [Test]
        public void Calculate_SuperEffectiveSingleType_MultipliesBy2()
        {
            var attacker = MakeStats(atk: 100, primary: ElementType.Normal); // moveTypeと不一致(STABなし)
            var defender = MakeStats(def: 100, primary: ElementType.Fire);
            var move = MakeMove(moveType: ElementType.Water, basePower: 80);
            var random = new FixedRandomSource(ints: new[] { 5, 100 });
            var typeChart = new StaticTypeChart().With(ElementType.Water, ElementType.Fire, EffectivenessResult.SuperEffective);

            var result = DamageCalculator.Calculate(attacker, defender, move, typeChart, random);

            Assert.AreEqual(EffectivenessResult.SuperEffective, result.Effectiveness);
            Assert.AreEqual(74, result.Damage); // floor(37 * 2.0)
        }

        [Test]
        public void Calculate_ImmuneSingleType_DamageIsZero()
        {
            var attacker = MakeStats(atk: 100, primary: ElementType.Normal);
            var defender = MakeStats(def: 100, primary: ElementType.Ghost);
            var move = MakeMove(moveType: ElementType.Normal, basePower: 80);
            var random = new FixedRandomSource(ints: new[] { 5, 100 });
            var typeChart = new StaticTypeChart().With(ElementType.Normal, ElementType.Ghost, EffectivenessResult.Immune);

            var result = DamageCalculator.Calculate(attacker, defender, move, typeChart, random);

            Assert.AreEqual(0, result.Damage);
            Assert.AreEqual(EffectivenessResult.Immune, result.Effectiveness);
        }

        [Test]
        public void Calculate_DualTypeEffectivenessCancelsOut_BucketsAsNormal()
        {
            var attacker = MakeStats(atk: 100, primary: ElementType.Normal); // moveTypeと不一致(STABなし)
            var defender = MakeStats(def: 100, primary: ElementType.Steel, secondary: ElementType.Flying);
            var move = MakeMove(moveType: ElementType.Fighting, basePower: 80);
            var random = new FixedRandomSource(ints: new[] { 5, 100 });
            // Fighting->Steel: SuperEffective(x2), Fighting->Flying: NotVeryEffective(x0.5) => 合計等倍
            var typeChart = new StaticTypeChart()
                .With(ElementType.Fighting, ElementType.Steel, EffectivenessResult.SuperEffective)
                .With(ElementType.Fighting, ElementType.Flying, EffectivenessResult.NotVeryEffective);

            var result = DamageCalculator.Calculate(attacker, defender, move, typeChart, random);

            Assert.AreEqual(EffectivenessResult.Normal, result.Effectiveness);
            Assert.AreEqual(37, result.Damage);
        }

        [Test]
        public void Calculate_DualTypeBothSuperEffective_IsDoubleSuperEffective()
        {
            var attacker = MakeStats(atk: 100, primary: ElementType.Normal); // moveTypeと不一致(STABなし)
            var defender = MakeStats(def: 100, primary: ElementType.Fire, secondary: ElementType.Rock);
            var move = MakeMove(moveType: ElementType.Ground, basePower: 80);
            var random = new FixedRandomSource(ints: new[] { 5, 100 });
            var typeChart = new StaticTypeChart()
                .With(ElementType.Ground, ElementType.Fire, EffectivenessResult.SuperEffective)
                .With(ElementType.Ground, ElementType.Rock, EffectivenessResult.SuperEffective);

            var result = DamageCalculator.Calculate(attacker, defender, move, typeChart, random);

            Assert.AreEqual(EffectivenessResult.DoubleSuperEffective, result.Effectiveness);
            Assert.AreEqual(148, result.Damage); // floor(37 * 2.0 * 2.0)
        }

        [Test]
        public void Calculate_DualTypeBothNotVeryEffective_IsDoubleNotVeryEffective()
        {
            var attacker = MakeStats(atk: 100, primary: ElementType.Normal); // moveTypeと不一致(STABなし)
            var defender = MakeStats(def: 100, primary: ElementType.Water, secondary: ElementType.Dragon);
            var move = MakeMove(moveType: ElementType.Fire, basePower: 80);
            var random = new FixedRandomSource(ints: new[] { 5, 100 });
            var typeChart = new StaticTypeChart()
                .With(ElementType.Fire, ElementType.Water, EffectivenessResult.NotVeryEffective)
                .With(ElementType.Fire, ElementType.Dragon, EffectivenessResult.NotVeryEffective);

            var result = DamageCalculator.Calculate(attacker, defender, move, typeChart, random);

            Assert.AreEqual(EffectivenessResult.DoubleNotVeryEffective, result.Effectiveness);
            Assert.AreEqual(9, result.Damage); // floor(37 * 0.5 * 0.5)
        }

        [Test]
        public void Calculate_DamageBelowOne_IsClampedToMinimumOne()
        {
            var attacker = new ParticipantStats(Level: 1, Hp: 20, Atk: 1, Def: 1, SpAtk: 1, SpDef: 1, Speed: 1,
                PrimaryType: ElementType.Water, SecondaryType: null);
            var defender = new ParticipantStats(Level: 1, Hp: 20, Atk: 1, Def: 255, SpAtk: 1, SpDef: 255, Speed: 1,
                PrimaryType: ElementType.Fire, SecondaryType: null);
            var move = MakeMove(moveType: ElementType.Normal, basePower: 1);
            var random = new FixedRandomSource(ints: new[] { 5, 85 });
            var typeChart = new StaticTypeChart().With(ElementType.Normal, ElementType.Fire, EffectivenessResult.NotVeryEffective);

            var result = DamageCalculator.Calculate(attacker, defender, move, typeChart, random);

            Assert.AreEqual(1, result.Damage);
        }

        [TestCase(0, 24)]
        [TestCase(1, 8)]
        [TestCase(2, 2)]
        public void Calculate_CriticalStage_RollsWithDenominator(int stage, int denominator)
        {
            var move = MakeMove() with { Effects = new IBattleEffect[] { new RaiseCriticalStageEffect(stage) } };
            var random = new FixedRandomSource(ints: new[] { 2, 100 });

            var result = DamageCalculator.Calculate(MakeStats(), MakeStats(), move, new StaticTypeChart(), random);

            Assert.AreEqual((1, denominator), random.Calls[0]);
            Assert.IsFalse(result.Critical);
        }

        [Test]
        public void Calculate_CriticalStage3_AlwaysCriticalWithoutRoll()
        {
            // 効果を重ねてもランクが合算されることも合わせて確かめる。
            var move = MakeMove() with
            {
                Effects = new IBattleEffect[] { new RaiseCriticalStageEffect(1), new RaiseCriticalStageEffect(2) },
            };
            var random = new FixedRandomSource(ints: new[] { 100 });

            var result = DamageCalculator.Calculate(MakeStats(), MakeStats(), move, new StaticTypeChart(), random);

            Assert.IsTrue(result.Critical);
            CollectionAssert.AreEqual(new[] { (85, 100) }, random.Calls);
        }

        [Test]
        public void Calculate_AppliesCriticalRandomStabTypeInOrder_TruncatingEachStep()
        {
            var attacker = MakeStats(atk: 52, primary: ElementType.Normal);
            var defender = MakeStats(def: 100, primary: ElementType.Fire);
            var typeChart = new StaticTypeChart().With(ElementType.Normal, ElementType.Fire, EffectivenessResult.SuperEffective);
            var random = new FixedRandomSource(ints: new[] { 1, 98 });

            // 20 -> 急所30 -> 乱数29 -> タイプ一致43 -> 相性86
            var result = DamageCalculator.Calculate(attacker, defender, MakeMove(basePower: 80), typeChart, random);

            Assert.AreEqual(86, result.Damage);
        }

        [Test]
        public void Calculate_DamageRoll_IsIntegerFrom85To100()
        {
            var random = new FixedRandomSource(ints: new[] { 5, 100 });

            DamageCalculator.Calculate(MakeStats(), MakeStats(), MakeMove(), new StaticTypeChart(), random);

            Assert.AreEqual((85, 100), random.Calls[1]);
        }
    }
}
