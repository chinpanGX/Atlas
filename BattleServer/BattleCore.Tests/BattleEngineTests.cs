using System;
using System.Linq;
using NUnit.Framework;

namespace Atlas.BattleCore.Tests
{
    public class BattleEngineTests
    {
        private static ParticipantStats MakeStats(int hp, int atk, int def, int speed) =>
            new(Level: 50, Hp: hp, Atk: atk, Def: def, SpAtk: atk, SpDef: def, Speed: speed,
                PrimaryType: ElementType.Normal, SecondaryType: null);

        private static PachimonState MakeMon(int hp, int atk = 50, int def = 50, int speed = 50, int accuracy = 100, int maxPp = 15) =>
            new(MakeStats(hp, atk, def, speed),
                new[] { new MoveData(ElementType.Normal, MoveCategory.Physical, BasePower: 40, Accuracy: accuracy, MaxPp: maxPp) });

        [Test]
        public void ProcessTurn_BothUseMoves_FasterActsFirstAndDamageApplied()
        {
            var p1 = new BattleSide(new[] { MakeMon(hp: 100, atk: 60, speed: 100) });
            var p2 = new BattleSide(new[] { MakeMon(hp: 100, def: 30, speed: 10) });
            var state = new BattleState(p1, p2);
            // 1体ごとに命中、急所、ダメージの順に引く。
            var random = new FixedRandomSource(ints: new[] { 5, 100, 100, 5, 100, 100 });
            var typeChart = new StaticTypeChart();

            var result = BattleEngine.ProcessTurn(state, PlayerAction.UseMove(0), PlayerAction.UseMove(0), typeChart, random);

            Assert.AreEqual(1, result.TurnNumber);
            Assert.AreEqual(2, result.Actions.Count);
            Assert.AreEqual(BattleSideId.Player1, result.Actions[0].Side); // p1の方が速い
            Assert.IsTrue(result.Actions[0].Events.OfType<MoveDamagedEvent>().Single().Damage > 0);
            Assert.IsNull(result.BattleEnd);
        }

        [Test]
        public void ProcessTurn_AccuracyRollAboveThreshold_Misses()
        {
            var p1 = new BattleSide(new[] { MakeMon(hp: 100, speed: 100, accuracy: 50) });
            var p2 = new BattleSide(new[] { MakeMon(hp: 100, speed: 10) });
            var state = new BattleState(p1, p2);
            var random = new FixedRandomSource(ints: new[] { 51 });
            var typeChart = new StaticTypeChart();

            var result = BattleEngine.ProcessTurn(state, PlayerAction.UseMove(0), null, typeChart, random);

            var outcome = result.Actions.Single(a => a.Side == BattleSideId.Player1);
            Assert.IsTrue(outcome.Events.OfType<MoveMissedEvent>().Any());
            Assert.IsFalse(outcome.Events.OfType<MoveDamagedEvent>().Any());
            Assert.AreEqual(100, p2.Active.CurrentHp);
        }

        [Test]
        public void ProcessTurn_TargetFaintsButPartyRemains_RequiresForcedSwitchNextTurn()
        {
            var p1 = new BattleSide(new[] { MakeMon(hp: 100, atk: 999, speed: 100) });
            var p2 = new BattleSide(new[] { MakeMon(hp: 5, def: 1, speed: 10), MakeMon(hp: 100, speed: 10) });
            var state = new BattleState(p1, p2);
            var random = new FixedRandomSource(ints: new[] { 5, 100, 100 });
            var typeChart = new StaticTypeChart();

            var result = BattleEngine.ProcessTurn(state, PlayerAction.UseMove(0), PlayerAction.UseMove(0), typeChart, random);

            var outcome = result.Actions.Single(a => a.Side == BattleSideId.Player1);
            Assert.IsTrue(outcome.Events.OfType<FaintedEvent>().Any());
            Assert.IsNull(result.BattleEnd);
            Assert.IsTrue(p2.RequiresForcedSwitch);
            CollectionAssert.Contains(result.PlayersRequiringForcedSwitch, BattleSideId.Player2);
        }

        [Test]
        public void ProcessTurn_LastPachimonFaints_EndsBattleImmediatelyWithoutProcessingRemainingActions()
        {
            var p1 = new BattleSide(new[] { MakeMon(hp: 100, atk: 999, speed: 100) });
            var p2 = new BattleSide(new[] { MakeMon(hp: 5, def: 1, speed: 10) });
            var state = new BattleState(p1, p2);
            var random = new FixedRandomSource(ints: new[] { 5, 100, 100 });
            var typeChart = new StaticTypeChart();

            var result = BattleEngine.ProcessTurn(state, PlayerAction.UseMove(0), PlayerAction.UseMove(0), typeChart, random);

            Assert.IsNotNull(result.BattleEnd);
            Assert.AreEqual(BattleSideId.Player1, result.BattleEnd!.Winner);
            Assert.AreEqual(BattleEndReason.AllFainted, result.BattleEnd.Reason);
            // 既に決着が付いたp2側の行動は処理されない
            Assert.AreEqual(1, result.Actions.Count);
            Assert.IsEmpty(result.PlayersRequiringForcedSwitch);
        }

        [Test]
        public void ProcessTurn_ForcedSwitchRequiredButMoveSubmitted_IsSkipped()
        {
            var p1 = new BattleSide(new[] { MakeMon(hp: 100, speed: 100) });
            var p2 = new BattleSide(new[] { MakeMon(hp: 5), MakeMon(hp: 100) }) { RequiresForcedSwitch = true };
            var state = new BattleState(p1, p2);
            var random = new FixedRandomSource(ints: new[] { 5, 100, 100 });
            var typeChart = new StaticTypeChart();

            var result = BattleEngine.ProcessTurn(state, PlayerAction.UseMove(0), PlayerAction.UseMove(0), typeChart, random);

            var p2Outcome = result.Actions.Single(a => a.Side == BattleSideId.Player2);
            Assert.AreEqual(BattleActionKind.Skip, p2Outcome.Kind);
            Assert.IsTrue(p2.RequiresForcedSwitch); // 未解消のまま持ち越し
        }

        [Test]
        public void ProcessTurn_ForcedSwitchResolvedWithSwitch_ClearsFlagAndReportsNewActiveIndex()
        {
            var p1 = new BattleSide(new[] { MakeMon(hp: 100, speed: 100) });
            var p2 = new BattleSide(new[] { MakeMon(hp: 5), MakeMon(hp: 100) }) { RequiresForcedSwitch = true };
            var state = new BattleState(p1, p2);
            var random = new FixedRandomSource(ints: new[] { 5, 100, 100 });
            var typeChart = new StaticTypeChart();

            var result = BattleEngine.ProcessTurn(state, PlayerAction.UseMove(0), PlayerAction.SwitchTo(1), typeChart, random);

            var p2Outcome = result.Actions.Single(a => a.Side == BattleSideId.Player2);
            Assert.AreEqual(BattleActionKind.Switch, p2Outcome.Kind);
            Assert.AreEqual(1, p2Outcome.PartySlot);
            Assert.AreEqual(1, p2Outcome.Events.OfType<SwitchedInEvent>().Single().PartyIndex);
            Assert.IsFalse(p2.RequiresForcedSwitch);
            Assert.AreEqual(1, p2.ActiveIndex);
        }

        [Test]
        public void ProcessTurn_StatusMove_DealsNoDamage()
        {
            var p1 = new BattleSide(new[]
            {
                new PachimonState(MakeStats(100, 50, 50, 100),
                    new[] { new MoveData(ElementType.Normal, MoveCategory.Status, BasePower: 0, Accuracy: 100, MaxPp: 15) }),
            });
            var p2 = new BattleSide(new[] { MakeMon(hp: 100, speed: 10) });
            var state = new BattleState(p1, p2);
            var random = new FixedRandomSource(ints: new[] { 100 });
            var typeChart = new StaticTypeChart();

            var result = BattleEngine.ProcessTurn(state, PlayerAction.UseMove(0), null, typeChart, random);

            var outcome = result.Actions.Single(a => a.Side == BattleSideId.Player1);
            Assert.IsFalse(outcome.Events.OfType<MoveMissedEvent>().Any());
            Assert.IsFalse(outcome.Events.OfType<MoveDamagedEvent>().Any());
            Assert.AreEqual(100, p2.Active.CurrentHp);
        }

        [Test]
        public void ProcessTurn_MoveHits_ConsumesOnePp()
        {
            var p1 = new BattleSide(new[] { MakeMon(hp: 100, speed: 100, maxPp: 3) });
            var p2 = new BattleSide(new[] { MakeMon(hp: 100, speed: 10) });
            var state = new BattleState(p1, p2);
            var random = new FixedRandomSource(ints: new[] { 5, 100, 100 });
            var typeChart = new StaticTypeChart();

            BattleEngine.ProcessTurn(state, PlayerAction.UseMove(0), null, typeChart, random);

            Assert.AreEqual(2, p1.Active.CurrentPp[0]);
        }

        [Test]
        public void ProcessTurn_MoveMisses_StillConsumesPp()
        {
            var p1 = new BattleSide(new[] { MakeMon(hp: 100, speed: 100, accuracy: 50, maxPp: 3) });
            var p2 = new BattleSide(new[] { MakeMon(hp: 100, speed: 10) });
            var state = new BattleState(p1, p2);
            var random = new FixedRandomSource(ints: new[] { 51 });
            var typeChart = new StaticTypeChart();

            BattleEngine.ProcessTurn(state, PlayerAction.UseMove(0), null, typeChart, random);

            Assert.AreEqual(2, p1.Active.CurrentPp[0]);
        }

        [Test]
        public void ProcessTurn_MoveWithNoRemainingPp_ThrowsArgumentException()
        {
            var p1 = new BattleSide(new[] { MakeMon(hp: 100, speed: 100, maxPp: 0) });
            var p2 = new BattleSide(new[] { MakeMon(hp: 100, speed: 10) });
            var state = new BattleState(p1, p2);
            var random = new FixedRandomSource();
            var typeChart = new StaticTypeChart();

            Assert.Throws<ArgumentException>(() =>
                BattleEngine.ProcessTurn(state, PlayerAction.UseMove(0), null, typeChart, random));
        }

        [Test]
        public void ProcessTurn_BothSidesSkip_ReportsSkipForBoth()
        {
            var p1 = new BattleSide(new[] { MakeMon(hp: 100) });
            var p2 = new BattleSide(new[] { MakeMon(hp: 100) });
            var state = new BattleState(p1, p2);
            var random = new FixedRandomSource();
            var typeChart = new StaticTypeChart();

            var result = BattleEngine.ProcessTurn(state, null, null, typeChart, random);

            Assert.AreEqual(2, result.Actions.Count);
            Assert.IsTrue(result.Actions.All(a => a.Kind == BattleActionKind.Skip));
        }

        private static TurnResult Process(
            BattleState state, PlayerAction? player1Action, PlayerAction? player2Action, ITypeChart? typeChart = null, int hitRoll = 100) =>
            // 乱数は命中、急所、ダメージの順に引く。2回目以降の行動は急所なし・必中扱いになる値を続ける。
            BattleEngine.ProcessTurn(state, player1Action, player2Action, typeChart ?? new StaticTypeChart(),
                new FixedRandomSource(ints: new[] { hitRoll, 100, 100 }));

        private static BattleState MakeState(PachimonState p1, params PachimonState[] p2) =>
            new(new BattleSide(new[] { p1 }), new BattleSide(p2));

        [Test]
        public void Events_MoveHits()
        {
            var state = MakeState(MakeMon(hp: 100), MakeMon(hp: 100));

            var events = Process(state, PlayerAction.UseMove(0), null).Actions[0].Events;

            Assert.AreEqual(2, events.Count);
            Assert.AreEqual(new MoveUsedEvent(BattleSideId.Player1, 0), events[0]);
            var damaged = (MoveDamagedEvent)events[1];
            Assert.AreEqual(BattleSideId.Player2, damaged.TargetSide);
            Assert.AreEqual(0, damaged.TargetIndex);
            Assert.AreEqual(100 - damaged.Damage, damaged.RemainingHp);
        }

        [Test]
        public void Events_MoveFaintsTarget()
        {
            var state = MakeState(MakeMon(hp: 100, atk: 999), MakeMon(hp: 5, def: 1));

            var events = Process(state, PlayerAction.UseMove(0), null).Actions[0].Events;

            CollectionAssert.AreEqual(
                new[] { typeof(MoveUsedEvent), typeof(MoveDamagedEvent), typeof(FaintedEvent) },
                events.Select(e => e.GetType()));
            Assert.AreEqual(new FaintedEvent(BattleSideId.Player2, 0), events[2]);
        }

        [Test]
        public void Events_MoveMisses()
        {
            var state = MakeState(MakeMon(hp: 100, accuracy: 50), MakeMon(hp: 100));

            var events = Process(state, PlayerAction.UseMove(0), null, hitRoll: 51).Actions[0].Events;

            CollectionAssert.AreEqual(
                new BattleEvent[] { new MoveUsedEvent(BattleSideId.Player1, 0), new MoveMissedEvent(BattleSideId.Player1) }, events);
        }

        [Test]
        public void Events_ImmuneTarget()
        {
            var state = MakeState(MakeMon(hp: 100), MakeMon(hp: 100));
            var typeChart = new StaticTypeChart().With(ElementType.Normal, ElementType.Normal, EffectivenessResult.Immune);

            var events = Process(state, PlayerAction.UseMove(0), null, typeChart).Actions[0].Events;

            CollectionAssert.AreEqual(
                new BattleEvent[] { new MoveUsedEvent(BattleSideId.Player1, 0), new NoEffectEvent(BattleSideId.Player2, 0) }, events);
            Assert.AreEqual(100, state.Player2.Active.CurrentHp);
        }

        [Test]
        public void ProcessTurn_ImmuneTarget_DrawsOnlyHitRoll()
        {
            var state = MakeState(MakeMon(hp: 100), MakeMon(hp: 100));
            var typeChart = new StaticTypeChart().With(ElementType.Normal, ElementType.Normal, EffectivenessResult.Immune);
            var random = new FixedRandomSource(ints: new[] { 100 });

            var result = BattleEngine.ProcessTurn(state, PlayerAction.UseMove(0), null, typeChart, random);

            CollectionAssert.AreEqual(
                new BattleEvent[] { new MoveUsedEvent(BattleSideId.Player1, 0), new NoEffectEvent(BattleSideId.Player2, 0) },
                result.Actions[0].Events);
            CollectionAssert.AreEqual(new[] { (1, 100) }, random.Calls);
        }

        [Test]
        public void Events_StatusMove()
        {
            var user = new PachimonState(MakeStats(100, 50, 50, 50),
                new[] { new MoveData(ElementType.Normal, MoveCategory.Status, BasePower: 0, Accuracy: 100, MaxPp: 15) });
            var state = MakeState(user, MakeMon(hp: 100));

            var events = Process(state, PlayerAction.UseMove(0), null).Actions[0].Events;

            CollectionAssert.AreEqual(new BattleEvent[] { new MoveUsedEvent(BattleSideId.Player1, 0) }, events);
        }

        [Test]
        public void Events_Switch()
        {
            var state = MakeState(MakeMon(hp: 100), MakeMon(hp: 100), MakeMon(hp: 80));

            var log = Process(state, null, PlayerAction.SwitchTo(1)).Actions[0];

            CollectionAssert.AreEqual(new BattleEvent[] { new SwitchedInEvent(BattleSideId.Player2, 1, 80) }, log.Events);
        }

        [Test]
        public void Events_Timeout()
        {
            var state = MakeState(MakeMon(hp: 100), MakeMon(hp: 100));

            var log = Process(state, PlayerAction.UseMove(0), null).Actions[1];

            Assert.AreEqual(BattleActionKind.Skip, log.Kind);
            CollectionAssert.AreEqual(new BattleEvent[] { new CouldNotActEvent(BattleSideId.Player2) }, log.Events);
        }

        [Test]
        public void Events_ForcedSwitchTurn_WaitingSideGetsNoEvent()
        {
            var state = MakeState(MakeMon(hp: 100), MakeMon(hp: 5), MakeMon(hp: 100));
            state.Player2.RequiresForcedSwitch = true;

            var result = Process(state, null, PlayerAction.SwitchTo(1));

            var waiting = result.Actions.Single(a => a.Side == BattleSideId.Player1);
            Assert.AreEqual(BattleActionKind.Skip, waiting.Kind);
            Assert.IsEmpty(waiting.Events);
        }

        [Test]
        public void Events_FaintedBeforeActing()
        {
            var state = MakeState(MakeMon(hp: 100, atk: 999, speed: 100), MakeMon(hp: 5, def: 1), MakeMon(hp: 100));

            var log = Process(state, PlayerAction.UseMove(0), PlayerAction.UseMove(0)).Actions[1];

            Assert.AreEqual(BattleActionKind.Skip, log.Kind);
            Assert.IsEmpty(log.Events);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Events_TimedOutSideFaints_NoCouldNotAct(bool battleEnds)
        {
            var defenders = battleEnds
                ? new[] { MakeMon(hp: 5, def: 1) }
                : new[] { MakeMon(hp: 5, def: 1), MakeMon(hp: 100) };
            var state = MakeState(MakeMon(hp: 100, atk: 999), defenders);

            var result = Process(state, PlayerAction.UseMove(0), null);

            Assert.AreEqual(battleEnds, result.BattleEnd is not null);
            Assert.AreEqual(2, result.Actions.Count);
            Assert.AreEqual(BattleActionKind.Skip, result.Actions[1].Kind);
            Assert.IsEmpty(result.Actions[1].Events);
        }
    }
}
