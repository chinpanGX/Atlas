using System;
using Atlas.Domain;
using Atlas.Presentation.Battle;
using NUnit.Framework;

namespace Atlas.Tests.Presentation.Battle
{
    public sealed class BattleConditionsTests
    {
        private const string Self = "self";
        private const string Opponent = "opponent";

        [Test]
        public void Constructor_RestoresFromBattleStart()
        {
            var conditions = Create();

            Assert.AreEqual(StatusCondition.Burn, conditions.Status(Self, 0));
            Assert.AreEqual(StatusCondition.None, conditions.Status(Opponent, 1));
            Assert.AreEqual(2, conditions.Stage(Self, BattleStat.Attack));
            Assert.IsTrue(conditions.Has(Self, VolatileCondition.Confusion));
            Assert.IsFalse(conditions.Has(Opponent, VolatileCondition.Confusion));
        }

        [Test]
        public void Apply_SwitchedIn_ClearsStagesAndVolatilesButKeepsStatus()
        {
            var conditions = Create();

            conditions.Apply(new SwitchedInEvent(Self, 1, 100, null));

            AssertLeftField(conditions);
        }

        [Test]
        public void Apply_Fainted_ClearsStagesAndVolatiles()
        {
            var conditions = Create();

            conditions.Apply(new FaintedEvent(Self, 0));

            AssertLeftField(conditions);
        }

        [Test]
        public void Apply_StatEvents_UpdateStages()
        {
            var conditions = Create();

            conditions.Apply(new StatChangedEvent(Opponent, 0, BattleStat.Evasion, -2, -2, -2));
            Assert.AreEqual(-2, conditions.Stage(Opponent, BattleStat.Evasion));

            conditions.Apply(new StatsResetEvent(Opponent));
            Assert.AreEqual(0, conditions.Stage(Opponent, BattleStat.Evasion));
        }

        [Test]
        public void Apply_StatusAndVolatileEvents_AddAndRemove()
        {
            var conditions = Create();

            conditions.Apply(new StatusInflictedEvent(Opponent, 1, StatusCondition.Sleep));
            conditions.Apply(new VolatileChangedEvent(Opponent, VolatileCondition.Bind, VolatilePhase.Started));
            Assert.AreEqual(StatusCondition.Sleep, conditions.Status(Opponent, 1));
            Assert.IsTrue(conditions.Has(Opponent, VolatileCondition.Bind));

            conditions.Apply(new StatusCuredEvent(Opponent, 1, StatusCondition.Sleep));
            conditions.Apply(new VolatileChangedEvent(Opponent, VolatileCondition.Bind, VolatilePhase.Ended));
            Assert.AreEqual(StatusCondition.None, conditions.Status(Opponent, 1));
            Assert.IsFalse(conditions.Has(Opponent, VolatileCondition.Bind));
        }

        private static void AssertLeftField(BattleConditions conditions)
        {
            Assert.AreEqual(0, conditions.Stage(Self, BattleStat.Attack));
            Assert.IsFalse(conditions.Has(Self, VolatileCondition.Confusion));
            Assert.AreEqual(StatusCondition.Burn, conditions.Status(Self, 0));
        }

        private static BattleConditions Create()
        {
            var self = new ParticipantSnapshot(Self,
                new[] { Slot(StatusCondition.Burn), Slot(StatusCondition.None) }, 0,
                new[] { 2, 0, 0, 0, 0, 0, 0 }, new[] { VolatileCondition.Confusion });
            var opponent = new ParticipantSnapshot(Opponent,
                new[] { Slot(StatusCondition.None), new PachimonSlot(false, null) }, 0,
                new int[7], Array.Empty<VolatileCondition>());
            return new BattleConditions(new BattleStartPayload(
                self, opponent, 60, Array.Empty<PachimonMoveSet>(), Array.Empty<string>(), false, false,
                Array.Empty<string>(), Array.Empty<string>()));
        }

        private static PachimonSlot Slot(StatusCondition status)
        {
            return new PachimonSlot(true, new PachimonBattleState("id", 1, 100, false, status));
        }
    }
}
