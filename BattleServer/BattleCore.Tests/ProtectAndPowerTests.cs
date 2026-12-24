using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Atlas.BattleCore.Tests
{
    public class ProtectAndPowerTests
    {
        private const int Hp = 1000;
        private const BattleSideId P1 = BattleSideId.Player1;
        private const BattleSideId P2 = BattleSideId.Player2;
        private static readonly PlayerAction Use = PlayerAction.UseMove(0);

        private static MoveData Attack(params IBattleEffect[] effects) =>
            new(ElementType.Normal, MoveCategory.Physical, BasePower: 40, Accuracy: 100, MaxPp: 15)
            {
                Effects = effects,
            };

        private static MoveData Status(params IBattleEffect[] effects) =>
            Attack(effects) with { Category = MoveCategory.Status, BasePower = 0 };

        private static MoveData Protect() => Status(new ProtectEffect()) with { Priority = 4 };

        private static PachimonState Mon(
            MoveData? move = null, int speed = 50, ElementType primary = ElementType.Normal) =>
            new(new ParticipantStats(Level: 50, Hp: Hp, Atk: 100, Def: 100, SpAtk: 100, SpDef: 100, Speed: speed,
                    PrimaryType: primary, SecondaryType: null),
                new[] { move ?? Status() });

        private static BattleState State(PachimonState p1, PachimonState p2) =>
            new(new BattleSide(new[] { p1 }), new BattleSide(new[] { p2 }));

        private static FixedRandomSource Rolls(params int[] ints) => new(ints);

        private static TurnResult Turn(
            BattleState state, PlayerAction? p1, PlayerAction? p2, FixedRandomSource? random = null,
            ITypeChart? chart = null) =>
            BattleEngine.ProcessTurn(state, p1, p2, chart ?? new StaticTypeChart(), random ?? Rolls(1, 5, 100));

        private static List<BattleEvent> Events(TurnResult result, BattleSideId side = P1) =>
            result.Actions.Single(a => a.Side == side).Events.ToList();

        private static bool Has<T>(TurnResult result, BattleSideId side = P1) =>
            Events(result, side).OfType<T>().Any();

        [Test]
        public void Protect_ChainLowersChanceAndResetsAfterFailure()
        {
            var user = Mon(Protect());
            var state = State(user, Mon());

            var random = Rolls(1);
            Turn(state, Use, Use, random);
            Assert.AreEqual(0, random.Calls.Count);
            Turn(state, Use, Use, random);
            Turn(state, Use, Use, random);
            CollectionAssert.AreEqual(new[] { (1, 3), (1, 9) }, random.Calls);
            Assert.AreEqual(3, user.Volatile.ProtectChain);

            var failed = Turn(state, Use, Use, Rolls(2));
            Assert.IsTrue(Has<MoveFailedEvent>(failed));
            Assert.AreEqual(0, user.Volatile.ProtectChain);
            Assert.IsTrue(user.Volatile.LastMoveFailed);
        }

        [Test]
        public void Protect_ChainStopsAtSix()
        {
            var user = Mon(Protect());
            var state = State(user, Mon());

            for (int i = 0; i < 8; i++)
            {
                Turn(state, Use, Use, Rolls(1));
            }

            Assert.AreEqual(6, user.Volatile.ProtectChain);
        }

        [Test]
        public void Protect_FailsWhenOpponentUsesNoMoveLater()
        {
            var state = new BattleState(
                new BattleSide(new[] { Mon(Protect()) }), new BattleSide(new[] { Mon(), Mon() }));

            Assert.IsTrue(Has<MoveFailedEvent>(Turn(state, Use, PlayerAction.SwitchTo(1))));
            Assert.IsTrue(Has<MoveFailedEvent>(Turn(state, Use, null)));

            var first = State(Mon(Protect()), Mon(Status() with { Priority = 5 }));
            Assert.IsTrue(Has<MoveFailedEvent>(Turn(first, Use, Use)));
        }

        [Test]
        public void Protect_BlocksStatusMoveAndStillPaysCosts()
        {
            var status = State(Mon(Status(new InflictConditionEffect(InflictedCondition.Burn, 100))), Mon(Protect()));
            var result = Turn(status, Use, Use);
            Assert.AreEqual(new ProtectionEvent(P2, true), Events(result).Last());
            Assert.AreEqual(StatusCondition.None, status.Player2.Active.Status);
            Assert.IsFalse(status.Player1.Active.Volatile.LastMoveFailed);

            var attacker = Mon(Attack(new CrashOnMissEffect(50), new PaySelfHpEffect(10)));
            Turn(State(attacker, Mon(Protect())), Use, Use);
            Assert.AreEqual(Hp - 500 - 100, attacker.CurrentHp);
        }

        [Test]
        public void Recharge_OnlyAfterHitAndSkipsNextNormalTurn()
        {
            var user = Mon(Attack(new RechargeEffect()));
            var state = State(user, Mon());
            Turn(state, Use, null);
            Assert.IsTrue(user.Volatile.MustRecharge);

            var result = Turn(state, PlayerAction.SwitchTo(0), null);
            CollectionAssert.AreEqual(
                new BattleEvent[] { new ActionPreventedEvent(P1, ActionPreventionReason.Recharge) }, Events(result));
            Assert.IsFalse(user.Volatile.MustRecharge);

            var missing = Mon(Attack(new RechargeEffect()) with { Accuracy = 50 });
            Turn(State(missing, Mon()), Use, null, Rolls(100));
            Assert.IsFalse(missing.Volatile.MustRecharge);
        }

        [Test]
        public void Recharge_SurvivesForcedSwitchTurnAndClearsOnFaint()
        {
            var user = Mon(Attack(new RechargeEffect()));
            var dying = Mon();
            dying.ApplyDamage(Hp - 1);
            var state = new BattleState(
                new BattleSide(new[] { user }), new BattleSide(new[] { dying, Mon() }));
            Turn(state, Use, null);

            var forced = Turn(state, null, PlayerAction.SwitchTo(1));
            Assert.IsEmpty(Events(forced));
            Assert.IsTrue(user.Volatile.MustRecharge);
            Assert.IsTrue(Has<ActionPreventedEvent>(Turn(state, Use, null)));

            Turn(state, Use, null);
            user.ApplyDamage(Hp);
            Assert.IsFalse(user.Volatile.MustRecharge);
        }

        [Test]
        public void Struggle_IgnoresTypesAccuracyAndCostsQuarterHp()
        {
            var user = Mon(Status() with { MaxPp = 0 });
            var ghost = Mon(primary: ElementType.Ghost);
            ghost.Volatile.Stages.Change(BattleStat.Evasion, 6);
            var chart = new StaticTypeChart().With(ElementType.Normal, ElementType.Ghost, EffectivenessResult.Immune);
            var random = Rolls(5, 100);

            var result = Turn(State(user, ghost), PlayerAction.Struggle(), null, random, chart);

            CollectionAssert.AreEqual(new[] { (1, 24), (85, 100) }, random.Calls);
            Assert.AreEqual(new MoveUsedEvent(P1, -1, 0), Events(result)[0]);
            // 威力50、タイプ一致なし。
            Assert.AreEqual(24, Events(result).OfType<MoveDamagedEvent>().Single().Damage);
            Assert.AreEqual(Hp - 250, user.CurrentHp);
            Assert.AreEqual(BattleActionKind.Move, result.Actions[0].Kind);
            Assert.AreEqual(-1, result.Actions[0].MoveIndex);
        }

        [Test]
        public void Struggle_ThrowsWhilePpRemains()
        {
            var state = State(Mon(), Mon());

            Assert.Throws<ArgumentException>(() => Turn(state, PlayerAction.Struggle(), null));
            Assert.AreEqual(0, state.TurnNumber);
        }

        [Test]
        public void FirstActionOnly_CountsNormalTurnsOnField()
        {
            var move = Attack(new FirstActionOnlyEffect());
            var state = new BattleState(
                new BattleSide(new[] { Mon(move), Mon(move) }), new BattleSide(new[] { Mon() }));

            Assert.IsTrue(Has<MoveDamagedEvent>(Turn(state, Use, null)));
            Assert.IsTrue(Has<MoveFailedEvent>(Turn(state, Use, null)));
            Assert.AreEqual(13, state.Player1.Active.CurrentPp[0]);

            Turn(state, PlayerAction.SwitchTo(1), null);
            Assert.IsTrue(Has<MoveDamagedEvent>(Turn(state, Use, null)));

            state.Player1.RequiresForcedSwitch = true;
            Turn(state, PlayerAction.SwitchTo(0), null);
            Assert.IsTrue(Has<MoveDamagedEvent>(Turn(state, Use, null)));

            Turn(state, PlayerAction.SwitchTo(1), null);
            Turn(state, null, null);
            Assert.IsTrue(Has<MoveFailedEvent>(Turn(state, Use, null)));
        }

        [Test]
        public void FailIfDamaged_FailsAfterHitAndSpendsPp()
        {
            var user = Mon(Attack(new FailIfDamagedEffect()) with { Priority = -3 });
            var state = State(user, Mon(Attack()));

            Assert.IsTrue(Has<MoveFailedEvent>(Turn(state, Use, Use)));
            Assert.AreEqual(14, user.CurrentPp[0]);
            Assert.IsTrue(Has<MoveDamagedEvent>(Turn(state, Use, null)));
        }

        // 同じ乱数で、指定した威力の技を使ったときのダメージ。
        private static int Expected(int power)
        {
            var stats = Mon().Stats;
            return DamageCalculator.Calculate(
                stats, stats, Attack() with { BasePower = power }, new StaticTypeChart(), Rolls(5, 100)).Damage;
        }

        private static void AssertPower(
            int expected, IPowerModifier modifier, Action<BattleState>? arrange = null, PlayerAction? p2 = null,
            int speed = 50, int targetSpeed = 50, int[]? rolls = null)
        {
            var state = new BattleState(
                new BattleSide(new[] { Mon(Attack(modifier), speed), Mon() }),
                new BattleSide(new[] { Mon(speed: targetSpeed), Mon() }));
            arrange?.Invoke(state);

            var result = Turn(state, Use, p2, Rolls(rolls ?? new[] { 1, 5, 100 }));

            Assert.AreEqual(Expected(expected), Events(result).OfType<MoveDamagedEvent>().Single().Damage,
                modifier.ToString());
        }

        [Test]
        public void Power_ByTargetState()
        {
            AssertPower(40, new DoublePowerIfTargetStatusEffect());
            AssertPower(80, new DoublePowerIfTargetStatusEffect(),
                s => s.Player2.Active.Status = StatusCondition.Sleep);
            AssertPower(40, new DoublePowerIfTargetPoisonedEffect(),
                s => s.Player2.Active.Status = StatusCondition.Burn);
            AssertPower(80, new DoublePowerIfTargetPoisonedEffect(),
                s => s.Player2.Active.Status = StatusCondition.BadPoison);
            AssertPower(100, new PowerByTargetHpEffect(100));
            AssertPower(50, new PowerByTargetHpEffect(100), s => s.Player2.Active.ApplyDamage(Hp / 2));
        }

        [Test]
        public void Power_BySelfState()
        {
            AssertPower(40, new DoublePowerIfSelfStatusEffect());
            // やけどでも半減しない。
            AssertPower(80, new DoublePowerIfSelfStatusEffect(),
                s => s.Player1.Active.Status = StatusCondition.Burn);
            AssertPower(40, new DoublePowerIfDamagedEffect());
            AssertPower(80, new DoublePowerIfDamagedEffect(), s => s.Player1.Active.Volatile.TookMoveDamage = true);
            AssertPower(40, new DoublePowerIfStatLoweredEffect());
            AssertPower(80, new DoublePowerIfStatLoweredEffect(),
                s => s.Player1.Active.Volatile.StageLowered = true);
            AssertPower(40, new DoublePowerIfLastFailedEffect());
            AssertPower(80, new DoublePowerIfLastFailedEffect(),
                s => s.Player1.Active.Volatile.LastMoveFailed = true);
            AssertPower(40, new PowerPerFaintedAllyEffect(50));
            AssertPower(90, new PowerPerFaintedAllyEffect(50), s => s.Player1.Party[1].ApplyDamage(Hp));
        }

        [Test]
        public void Power_ByOrderAndChance()
        {
            AssertPower(80, new DoublePowerIfMovingLastEffect());
            AssertPower(40, new DoublePowerIfMovingLastEffect(), p2: Use, speed: 90);
            AssertPower(80, new DoublePowerIfMovingLastEffect(), p2: Use, speed: 10);
            AssertPower(40, new DoublePowerIfMovingLastEffect(), p2: PlayerAction.SwitchTo(1));
            AssertPower(80, new DoublePowerByChanceEffect(30), rolls: new[] { 1, 30, 5, 100 });
            AssertPower(40, new DoublePowerByChanceEffect(30), rolls: new[] { 1, 31, 5, 100 });
        }

        [Test]
        public void Power_BySpeedUsesStagesAndParalysis()
        {
            AssertPower(26, new PowerBySlownessEffect());
            AssertPower(150, new PowerBySlownessEffect(), speed: 5, targetSpeed: 100);
            AssertPower(51, new PowerBySlownessEffect(), s => s.Player1.Active.Status = StatusCondition.Paralysis,
                rolls: new[] { 2, 1, 5, 100 });
            AssertPower(60, new PowerBySpeedEffect());
            AssertPower(40, new PowerBySpeedEffect(), speed: 49);
            AssertPower(80, new PowerBySpeedEffect(), speed: 100);
            AssertPower(120, new PowerBySpeedEffect(), speed: 150);
            AssertPower(150, new PowerBySpeedEffect(),
                s => s.Player2.Active.Volatile.Stages.Change(BattleStat.Speed, -6), speed: 100);
        }

        [Test]
        public void Power_ChanceIsNotDrawnAgainstImmuneTarget()
        {
            var chart = new StaticTypeChart().With(ElementType.Normal, ElementType.Ghost, EffectivenessResult.Immune);
            var random = Rolls(1);

            Turn(State(Mon(Attack(new DoublePowerByChanceEffect(30))), Mon(primary: ElementType.Ghost)),
                Use, null, random, chart);

            CollectionAssert.AreEqual(new[] { (1, 100) }, random.Calls);
        }
    }
}
