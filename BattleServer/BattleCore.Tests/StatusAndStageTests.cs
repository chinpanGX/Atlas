using System.Linq;
using NUnit.Framework;

namespace Atlas.BattleCore.Tests
{
    public class StatusAndStageTests
    {
        private static ParticipantStats MakeStats(
            int atk = 100, int def = 100, int speed = 50, ElementType primary = ElementType.Water) =>
            new(Level: 50, Hp: 150, Atk: atk, Def: def, SpAtk: atk, SpDef: def, Speed: speed,
                PrimaryType: primary, SecondaryType: null);

        private static MoveData MakeMove(MoveCategory category = MoveCategory.Physical, int accuracy = 100) =>
            new(ElementType.Normal, category, BasePower: 80, Accuracy: accuracy, MaxPp: 15);

        private static PachimonState MakeMon(int speed = 50, int accuracy = 100) =>
            new(MakeStats(speed: speed), new[] { MakeMove(accuracy: accuracy) });

        // 急所の乱数(1なら急所)、ダメージの乱数の順に引く。
        private static int Damage(
            DamageModifiers modifiers,
            bool critical = false,
            MoveData? move = null,
            ParticipantStats? attacker = null,
            ParticipantStats? defender = null,
            ITypeChart? typeChart = null) =>
            DamageCalculator.Calculate(
                attacker ?? MakeStats(),
                defender ?? MakeStats(primary: ElementType.Fire),
                move ?? MakeMove(),
                typeChart ?? new StaticTypeChart(),
                new FixedRandomSource(ints: new[] { critical ? 1 : 5, 100 }),
                modifiers).Damage;

        [TestCase(-6, 25)]
        [TestCase(-1, 66)]
        [TestCase(0, 100)]
        [TestCase(1, 150)]
        [TestCase(6, 400)]
        public void Apply_Stage_MultipliesAndFloors(int stage, int expected)
        {
            Assert.AreEqual(expected, StatStages.Apply(100, stage));
        }

        [Test]
        public void Change_BeyondLimit_ClampsAndReturnsApplied()
        {
            var stages = new StatStages();

            Assert.AreEqual(6, stages.Change(BattleStat.Attack, 8));
            Assert.AreEqual(0, stages.Change(BattleStat.Attack, 1));
            Assert.AreEqual(-12, stages.Change(BattleStat.Attack, -12));
            Assert.AreEqual(-6, stages[BattleStat.Attack]);
        }

        [Test]
        public void Calculate_Critical_IgnoresUnfavorableStages()
        {
            var modifiers = new DamageModifiers { AttackStage = -2, DefenseStage = 2 };

            Assert.AreEqual(10, Damage(modifiers));
            Assert.AreEqual(37, Damage(default));
            Assert.AreEqual(55, Damage(modifiers, critical: true));
        }

        [TestCase(53, true)]
        [TestCase(54, true)]
        [TestCase(55, false)]
        public void ProcessTurn_AccuracyAndEvasionStages_ChangeThreshold(int roll, bool hits)
        {
            var attacker = MakeMon(accuracy: 90);
            var defender = MakeMon();
            attacker.Volatile.Stages.Change(BattleStat.Accuracy, -1);
            defender.Volatile.Stages.Change(BattleStat.Evasion, 1);
            var state = new BattleState(new BattleSide(new[] { attacker }), new BattleSide(new[] { defender }));

            var result = BattleEngine.ProcessTurn(state, PlayerAction.UseMove(0), null,
                new StaticTypeChart(), new FixedRandomSource(ints: new[] { roll, 100, 100 }));

            Assert.AreEqual(hits, result.Actions[0].Events.OfType<MoveDamagedEvent>().Any());
        }

        [Test]
        public void ApplyAccuracy_StageDifference_IsClamped()
        {
            Assert.AreEqual(30, StatStages.ApplyAccuracy(90, -12));
            Assert.AreEqual(270, StatStages.ApplyAccuracy(90, 12));
        }

        [Test]
        public void Calculate_Burned_HalvesOnlyPhysicalAfterTypeMultiplier()
        {
            var burned = new DamageModifiers { Burned = true };
            var superEffective = new StaticTypeChart()
                .With(ElementType.Normal, ElementType.Fire, EffectivenessResult.SuperEffective);

            Assert.AreEqual(18, Damage(burned));
            Assert.AreEqual(37, Damage(burned, move: MakeMove(MoveCategory.Special)));
            Assert.AreEqual(37, Damage(burned, typeChart: superEffective));
        }

        [TestCase(StatusCondition.Burn, 18)]
        [TestCase(StatusCondition.None, 37)]
        public void ProcessTurn_BurnStatus_ReachesDamage(StatusCondition status, int expected)
        {
            var attacker = MakeMon();
            attacker.Status = status;
            var defender = new PachimonState(MakeStats(primary: ElementType.Fire), new[] { MakeMove() });
            var state = new BattleState(new BattleSide(new[] { attacker }), new BattleSide(new[] { defender }));

            var result = BattleEngine.ProcessTurn(state, PlayerAction.UseMove(0), null,
                new StaticTypeChart(), new FixedRandomSource(ints: new[] { 1, 5, 100 }));

            Assert.AreEqual(expected, result.Actions[0].Events.OfType<MoveDamagedEvent>().Single().Damage);
        }

        [TestCase(StatusCondition.None, 0, BattleSideId.Player1)]
        [TestCase(StatusCondition.Paralysis, 0, BattleSideId.Player2)]
        [TestCase(StatusCondition.None, -1, BattleSideId.Player2)]
        [TestCase(StatusCondition.Paralysis, 2, BattleSideId.Player1)]
        public void DetermineOrder_UsesStageAndParalysisSpeed(StatusCondition status, int stage, BattleSideId first)
        {
            var mon = MakeMon(speed: 100);
            mon.Status = status;
            mon.Volatile.Stages.Change(BattleStat.Speed, stage);
            var state = new BattleState(new BattleSide(new[] { mon }), new BattleSide(new[] { MakeMon(speed: 70) }));

            var order = TurnResolver.DetermineOrder(
                state, PlayerAction.UseMove(0), PlayerAction.UseMove(0), new FixedRandomSource());

            Assert.AreEqual(first, order[0].Side);
        }

        [Test]
        public void Rounding_TurnEndFloorsAndMoveRoundsWithMinimumOne()
        {
            Assert.AreEqual(1, DamageCalculator.RoundedPercent(1, 33));
            Assert.AreEqual(1, DamageCalculator.FractionDamage(15, 1, 16));
            Assert.AreEqual(51, DamageCalculator.RoundedPercent(101, 50));
            Assert.AreEqual(1, DamageCalculator.FractionDamage(31, 1, 16));
        }

        [Test]
        public void Calculate_Modifiers_ReplacePowerAndStats()
        {
            var strongDefender = MakeStats(atk: 200, def: 200, primary: ElementType.Fire);
            var special = MakeMove(MoveCategory.Special);
            var weakSpecialDefense = strongDefender with { SpDef = 100 };

            Assert.AreEqual(19, Damage(new DamageModifiers { Power = 40 }));
            Assert.AreEqual(37, Damage(new DamageModifiers { UseTargetAttack = true }, defender: strongDefender));
            Assert.AreEqual(19, Damage(
                new DamageModifiers { UsePhysicalDefense = true }, move: special, defender: weakSpecialDefense));
        }

        [Test]
        public void Calculate_SuperEffectiveOnWater_ReplacesWaterMultiplier()
        {
            var water = MakeStats(primary: ElementType.Water);
            var chart = new StaticTypeChart()
                .With(ElementType.Normal, ElementType.Water, EffectivenessResult.NotVeryEffective);

            Assert.AreEqual(74, Damage(new DamageModifiers { SuperEffectiveOnWater = true },
                defender: water, typeChart: chart));
        }

        [Test]
        public void Calculate_Typeless_IgnoresTypeMultiplierAndStab()
        {
            var chart = new StaticTypeChart()
                .With(ElementType.Normal, ElementType.Fire, EffectivenessResult.Immune);

            Assert.AreEqual(37, Damage(default, move: MakeMove() with { Typeless = true },
                attacker: MakeStats(primary: ElementType.Normal), typeChart: chart));
        }

        [Test]
        public void ProcessTurn_Switch_ReplacesVolatileAndResetsBadPoisonCount()
        {
            var leaving = MakeMon();
            leaving.Status = StatusCondition.BadPoison;
            leaving.StatusCount = 3;
            leaving.Volatile.Stages.Change(BattleStat.Attack, 2);
            var entering = MakeMon();
            var opponent = MakeMon();
            var state = new BattleState(
                new BattleSide(new[] { leaving, entering }), new BattleSide(new[] { opponent }));

            BattleEngine.ProcessTurn(state, PlayerAction.SwitchTo(1), null,
                new StaticTypeChart(), new FixedRandomSource());

            Assert.AreEqual(0, leaving.Volatile.Stages[BattleStat.Attack]);
            Assert.AreEqual(StatusCondition.BadPoison, leaving.Status);
            Assert.AreEqual(0, leaving.StatusCount);
            Assert.AreEqual(0, entering.Volatile.TurnsOnField);
            Assert.AreEqual(1, opponent.Volatile.TurnsOnField);
        }

        [Test]
        public void ProcessTurn_FaintAndForcedSwitch_StartFromNewVolatile()
        {
            var fainting = MakeMon();
            fainting.ApplyDamage(149);
            fainting.Volatile.Stages.Change(BattleStat.Defense, 1);
            var next = MakeMon();
            var attacker = MakeMon();
            var state = new BattleState(
                new BattleSide(new[] { attacker }), new BattleSide(new[] { fainting, next }));
            var random = new FixedRandomSource(ints: new[] { 1, 5, 100 });

            BattleEngine.ProcessTurn(state, PlayerAction.UseMove(0), null, new StaticTypeChart(), random);
            Assert.AreEqual(0, fainting.Volatile.Stages[BattleStat.Defense]);

            BattleEngine.ProcessTurn(state, null, PlayerAction.SwitchTo(1), new StaticTypeChart(), random);
            Assert.AreEqual(0, next.Volatile.TurnsOnField);
            Assert.AreEqual(1, attacker.Volatile.TurnsOnField);
        }
    }
}
