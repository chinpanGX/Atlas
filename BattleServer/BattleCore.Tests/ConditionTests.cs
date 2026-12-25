using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Atlas.BattleCore.Tests
{
    public class ConditionTests
    {
        private const int Hp = 160;

        private static PachimonState Mon(
            int speed = 50, ElementType primary = ElementType.Normal, ElementType? secondary = null,
            ElementType moveType = ElementType.Normal, MoveCategory category = MoveCategory.Status) =>
            new(new ParticipantStats(Level: 50, Hp: Hp, Atk: 100, Def: 100, SpAtk: 100, SpDef: 100, Speed: speed,
                    PrimaryType: primary, SecondaryType: secondary),
                new[] { new MoveData(moveType, category, BasePower: 40, Accuracy: 100, MaxPp: 15) });

        private static BattleState State(PachimonState p1, PachimonState p2) =>
            new(new BattleSide(new[] { p1 }), new BattleSide(new[] { p2 }));

        private static FixedRandomSource Rolls(params int[] ints) => new(ints);

        private static TurnResult Turn(
            BattleState state, PlayerAction? p1, PlayerAction? p2, FixedRandomSource? random = null) =>
            BattleEngine.ProcessTurn(state, p1, p2, new StaticTypeChart(), random ?? Rolls(100));

        private static readonly PlayerAction Move = PlayerAction.UseMove(0);

        private static List<BattleEvent> Events(TurnResult result, BattleSideId side) =>
            result.Actions.Single(a => a.Side == side).Events.ToList();

        private static ActionPreventionReason? Prevented(TurnResult result) =>
            Events(result, BattleSideId.Player1).OfType<ActionPreventedEvent>().SingleOrDefault()?.Reason;

        [Test]
        public void BeforeMove_Sleeping_ChecksOnlySleepAndKeepsPp()
        {
            var mon = Mon();
            mon.Status = StatusCondition.Sleep;
            mon.Volatile.ConfusionLeft = 2;
            mon.Volatile.Flinched = true;
            var random = Rolls(1);

            var result = Turn(State(mon, Mon()), Move, null, random);

            Assert.AreEqual(ActionPreventionReason.Sleep, Prevented(result));
            Assert.AreEqual(15, mon.CurrentPp[0]);
            Assert.AreEqual(2, mon.Volatile.ConfusionLeft);
            Assert.AreEqual(0, random.Calls.Count);
            Assert.AreEqual(BattleActionKind.Move, result.Actions[0].Kind);
        }

        [Test]
        public void BeforeMove_FlinchThenConfusionThenParalysis()
        {
            var mon = Mon();
            mon.Status = StatusCondition.Paralysis;
            mon.Volatile.ConfusionLeft = 2;
            mon.Volatile.Flinched = true;
            var state = State(mon, Mon());

            Assert.AreEqual(ActionPreventionReason.Flinch, Prevented(Turn(state, Move, null)));
            Assert.AreEqual(2, mon.Volatile.ConfusionLeft);

            var random = Rolls(2, 1);
            Assert.AreEqual(ActionPreventionReason.Paralysis, Prevented(Turn(state, Move, null, random)));
            CollectionAssert.AreEqual(new[] { (1, 3), (1, 8) }, random.Calls);
            Assert.AreEqual(15, mon.CurrentPp[0]);
        }

        [Test]
        public void Sleep_CountsOnlyAttempts()
        {
            var sleeper = Mon();
            sleeper.Status = StatusCondition.Sleep;
            var state = new BattleState(
                new BattleSide(new[] { sleeper, Mon() }), new BattleSide(new[] { Mon() }));

            Assert.AreEqual(ActionPreventionReason.Sleep, Prevented(Turn(state, Move, null)));
            Turn(state, null, null);
            Turn(state, PlayerAction.SwitchTo(1), null);
            Turn(state, PlayerAction.SwitchTo(0), null);
            var second = Rolls(2);
            Assert.AreEqual(ActionPreventionReason.Sleep, Prevented(Turn(state, Move, null, second)));
            CollectionAssert.AreEqual(new[] { (1, 3) }, second.Calls);
            var third = Turn(state, Move, null);

            Assert.IsNull(Prevented(third));
            Assert.AreEqual(StatusCondition.None, sleeper.Status);
            Assert.AreEqual(14, sleeper.CurrentPp[0]);
        }

        [Test]
        public void Freeze_ThawsByThirdAttempt()
        {
            var mon = Mon();
            mon.Status = StatusCondition.Freeze;
            var state = State(mon, Mon());

            Assert.AreEqual(ActionPreventionReason.Freeze, Prevented(Turn(state, Move, null, Rolls(26))));
            Assert.AreEqual(ActionPreventionReason.Freeze, Prevented(Turn(state, Move, null, Rolls(26))));
            var third = Turn(state, Move, null);

            Assert.IsNull(Prevented(third));
            Assert.AreEqual(1, Events(third, BattleSideId.Player1).OfType<StatusCuredEvent>().Count());
        }

        [Test]
        public void Freeze_FireDamageThaws()
        {
            var frozen = Mon();
            frozen.Status = StatusCondition.Freeze;
            var state = State(Mon(moveType: ElementType.Fire, category: MoveCategory.Special), frozen);

            Turn(state, Move, null, Rolls(1, 5, 100));

            Assert.AreEqual(StatusCondition.None, frozen.Status);
        }

        [Test]
        public void Confusion_CountsDownHitsSelfAndEnds()
        {
            var mon = Mon(primary: ElementType.Ghost);
            var state = State(mon, Mon());
            var events = new List<BattleEvent>();
            ConditionRules.ApplyVolatile(state, BattleSideId.Player1, VolatileCondition.Confusion, Rolls(2), events);

            var random = Rolls(1, 100);
            var hit = Turn(state, Move, null, random);
            CollectionAssert.AreEqual(new[] { (1, 3), (85, 100) }, random.Calls);
            Assert.AreEqual(-19, Events(hit, BattleSideId.Player1).OfType<HpChangedEvent>().Single().Amount);
            Assert.AreEqual(15, mon.CurrentPp[0]);

            Turn(state, Move, null, Rolls(2));
            var last = Rolls(1);
            var cured = Turn(state, Move, null, last);

            Assert.AreEqual(VolatilePhase.Ended,
                Events(cured, BattleSideId.Player1).OfType<VolatileChangedEvent>().Single().Phase);
            Assert.IsNull(mon.Volatile.ConfusionLeft);
            Assert.AreEqual(13, mon.CurrentPp[0]);
        }

        [Test]
        public void Confusion_SelfFaintOfLastMon_EndsBattle()
        {
            var mon = Mon();
            mon.ApplyDamage(Hp - 1);
            mon.Volatile.ConfusionLeft = 1;

            var result = Turn(State(mon, Mon()), Move, null, Rolls(1, 100));

            Assert.AreEqual(BattleSideId.Player2, result.BattleEnd!.Winner);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Flinch_DoesNotCarryOverToNextTurn(bool acts)
        {
            var mon = Mon();
            var state = State(mon, Mon());
            mon.Volatile.Flinched = true;

            // 行動済みなどで使われなかった印も、ターンの終わりに消える。
            var first = Turn(state, acts ? Move : null, null);

            if (acts)
            {
                Assert.AreEqual(ActionPreventionReason.Flinch, Prevented(first));
            }

            Assert.IsNull(Prevented(Turn(state, Move, null)));
        }

        [TestCase(StatusCondition.Burn, ElementType.Fire)]
        [TestCase(StatusCondition.Paralysis, ElementType.Electric)]
        [TestCase(StatusCondition.Poison, ElementType.Poison)]
        [TestCase(StatusCondition.Poison, ElementType.Steel)]
        [TestCase(StatusCondition.BadPoison, ElementType.Poison)]
        [TestCase(StatusCondition.BadPoison, ElementType.Steel)]
        [TestCase(StatusCondition.Freeze, ElementType.Ice)]
        public void ApplyStatus_ImmuneType_WinsOverAlreadyAffected(StatusCondition status, ElementType type)
        {
            var target = Mon(secondary: type);
            var state = State(target, Mon());
            var events = new List<BattleEvent>();

            Assert.AreEqual(ConditionResult.TypeImmune,
                ConditionRules.ApplyStatus(state, BattleSideId.Player1, status, events));
            target.Status = StatusCondition.Sleep;
            Assert.AreEqual(ConditionResult.TypeImmune,
                ConditionRules.ApplyStatus(state, BattleSideId.Player1, status, events));
            Assert.AreEqual(0, events.Count);
        }

        [Test]
        public void ApplyConditions_AlreadyAffectedAndGrass()
        {
            var state = State(Mon(), Mon(primary: ElementType.Grass));
            var events = new List<BattleEvent>();
            var random = Rolls(4);

            Assert.AreEqual(ConditionResult.Applied,
                ConditionRules.ApplyStatus(state, BattleSideId.Player1, StatusCondition.Sleep, events));
            Assert.AreEqual(ConditionResult.AlreadyAffected,
                ConditionRules.ApplyStatus(state, BattleSideId.Player1, StatusCondition.Burn, events));
            foreach (var condition in new[]
                { VolatileCondition.Confusion, VolatileCondition.LeechSeed, VolatileCondition.Bind })
            {
                Assert.AreEqual(ConditionResult.Applied,
                    ConditionRules.ApplyVolatile(state, BattleSideId.Player1, condition, random, events));
                Assert.AreEqual(ConditionResult.AlreadyAffected,
                    ConditionRules.ApplyVolatile(state, BattleSideId.Player1, condition, random, events));
            }

            Assert.AreEqual(ConditionResult.TypeImmune, ConditionRules.ApplyVolatile(
                state, BattleSideId.Player2, VolatileCondition.LeechSeed, random, events));
            CollectionAssert.AreEqual(new[] { (1, 4), (4, 5) }, random.Calls);
            Assert.AreEqual(4, events.Count);
        }

        [Test]
        public void EndOfTurn_OrdersByKindThenSpeed()
        {
            var slow = Mon(speed: 10);
            var fast = Mon(speed: 90);
            foreach (var mon in new[] { slow, fast })
            {
                mon.Status = StatusCondition.Burn;
                mon.Volatile.Seeded = true;
                mon.Volatile.BindLeft = 4;
            }

            fast.Status = StatusCondition.Poison;
            var state = State(slow, fast);

            var result = Turn(state, null, null);

            CollectionAssert.AreEqual(
                new[]
                {
                    (BattleSideId.Player2, HpChangeCause.LeechSeed),
                    (BattleSideId.Player1, HpChangeCause.LeechSeed),
                    (BattleSideId.Player2, HpChangeCause.LeechSeedHeal),
                    (BattleSideId.Player2, HpChangeCause.Poison),
                    (BattleSideId.Player1, HpChangeCause.Burn),
                    (BattleSideId.Player2, HpChangeCause.Bind),
                    (BattleSideId.Player1, HpChangeCause.Bind),
                },
                result.EndOfTurnEvents.OfType<HpChangedEvent>().Select(e => (e.Side, e.Cause)));
        }

        [TestCase(0, BattleSideId.Player1)]
        [TestCase(1, BattleSideId.Player2)]
        public void EndOfTurn_SpeedTie_DrawsOnce(int roll, BattleSideId first)
        {
            var p1 = Mon();
            var p2 = Mon();
            p1.Status = p2.Status = StatusCondition.Burn;
            p1.Volatile.BindLeft = p2.Volatile.BindLeft = 4;
            var random = Rolls(roll);

            var result = Turn(State(p1, p2), null, null, random);

            Assert.AreEqual(first, result.EndOfTurnEvents.OfType<HpChangedEvent>().First().Side);
            CollectionAssert.AreEqual(new[] { (0, 1) }, random.Calls);
        }

        [Test]
        public void EndOfTurn_ForcedSwitchTurn_DoesNothing()
        {
            var burned = Mon();
            burned.Status = StatusCondition.Burn;
            var state = new BattleState(
                new BattleSide(new[] { burned }), new BattleSide(new[] { Mon(), Mon() }));
            state.Player2.RequiresForcedSwitch = true;

            var result = Turn(state, null, PlayerAction.SwitchTo(1));

            Assert.AreEqual(0, result.EndOfTurnEvents.Count);
            Assert.AreEqual(Hp, burned.CurrentHp);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EndOfTurn_BothWouldFaint_FirstProcessedLosesOrBothSwitch(bool hasReserve)
        {
            var fast = Mon(speed: 90);
            var slow = Mon(speed: 10);
            foreach (var mon in new[] { fast, slow })
            {
                mon.Status = StatusCondition.Burn;
                mon.ApplyDamage(Hp - 1);
            }

            var state = new BattleState(
                new BattleSide(hasReserve ? new[] { fast, Mon() } : new[] { fast }),
                new BattleSide(hasReserve ? new[] { slow, Mon() } : new[] { slow }));

            var result = Turn(state, null, null);

            Assert.AreEqual(hasReserve ? null : BattleSideId.Player2, result.BattleEnd?.Winner);
            Assert.AreEqual(hasReserve ? 2 : 0, result.PlayersRequiringForcedSwitch.Count);
            Assert.AreEqual(hasReserve ? 0 : 1, slow.CurrentHp);
        }

        [Test]
        public void BadPoison_GrowsAndRestartsAfterSwitch()
        {
            var mon = Mon();
            mon.Status = StatusCondition.BadPoison;
            var state = new BattleState(new BattleSide(new[] { mon, Mon() }), new BattleSide(new[] { Mon() }));
            int Damage(TurnResult r) => -r.EndOfTurnEvents.OfType<HpChangedEvent>().Single().Amount;

            Assert.AreEqual(10, Damage(Turn(state, null, null)));
            Assert.AreEqual(20, Damage(Turn(state, null, null)));
            Assert.AreEqual(30, Damage(Turn(state, null, null)));
            Turn(state, PlayerAction.SwitchTo(1), null);
            Assert.AreEqual(10, Damage(Turn(state, PlayerAction.SwitchTo(0), null)));
        }

        [Test]
        public void Bind_EndsAfterCount()
        {
            var mon = Mon();
            mon.Volatile.BindLeft = 4;
            var state = State(mon, Mon());

            var results = Enumerable.Range(0, 5).Select(_ => Turn(state, null, null)).ToList();

            Assert.AreEqual(4, results.Count(r => r.EndOfTurnEvents.OfType<HpChangedEvent>().Any()));
            Assert.AreEqual(VolatilePhase.Ended,
                results[3].EndOfTurnEvents.OfType<VolatileChangedEvent>().Single().Phase);
            Assert.AreEqual(Hp - 80, mon.CurrentHp);
        }

        [TestCase(ElementType.Normal, false)]
        [TestCase(ElementType.Ghost, true)]
        public void Bind_BlocksSwitchExceptGhost(ElementType type, bool canSwitch)
        {
            var mon = Mon(primary: type);
            mon.Volatile.BindLeft = 4;
            var state = new BattleState(new BattleSide(new[] { mon, Mon() }), new BattleSide(new[] { Mon() }));

            Assert.AreEqual(canSwitch, state.Player1.CanSwitch);
            if (canSwitch)
            {
                Turn(state, PlayerAction.SwitchTo(1), null);
                Assert.AreEqual(1, state.Player1.ActiveIndex);
            }
            else
            {
                Assert.Throws<System.ArgumentException>(() => Turn(state, PlayerAction.SwitchTo(1), null));
                Assert.AreEqual(0, state.TurnNumber);
            }
        }

        [Test]
        public void Bind_SourceSwitches_EndsRightAfterSwitchEvent()
        {
            var bound = Mon();
            bound.Volatile.BindLeft = 4;
            var state = new BattleState(new BattleSide(new[] { bound }), new BattleSide(new[] { Mon(), Mon() }));

            var result = Turn(state, null, PlayerAction.SwitchTo(1));

            var events = Events(result, BattleSideId.Player2);
            Assert.IsInstanceOf<SwitchedInEvent>(events[0]);
            Assert.AreEqual(
                new VolatileChangedEvent(BattleSideId.Player1, VolatileCondition.Bind, VolatilePhase.Ended),
                events[1]);
            Assert.AreEqual(0, result.EndOfTurnEvents.Count);
        }

        [Test]
        public void Bind_SourceFaints_EndsRightAfterFaintEvent()
        {
            var bound = Mon();
            bound.Volatile.BindLeft = 4;
            var source = Mon();
            source.Status = StatusCondition.Burn;
            source.ApplyDamage(Hp - 1);
            var state = new BattleState(new BattleSide(new[] { bound }), new BattleSide(new[] { source, Mon() }));

            var events = Turn(state, null, null).EndOfTurnEvents;

            Assert.IsInstanceOf<FaintedEvent>(events[1]);
            Assert.IsInstanceOf<VolatileChangedEvent>(events[2]);
            Assert.AreEqual(3, events.Count);
            Assert.AreEqual(Hp, bound.CurrentHp);
        }
    }
}
