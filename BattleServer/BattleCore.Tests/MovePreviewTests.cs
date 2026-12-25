using System.Linq;
using NUnit.Framework;

namespace Atlas.BattleCore.Tests
{
    public class MovePreviewTests
    {
        private const BattleSideId P1 = BattleSideId.Player1;
        private static readonly ParticipantStats Stats =
            new(50, 1000, 100, 100, 100, 100, 100, ElementType.Normal, null);

        private static MoveData Attack(params IBattleEffect[] effects) =>
            new(ElementType.Normal, MoveCategory.Physical, BasePower: 60, Accuracy: 90, MaxPp: 10) { Effects = effects };

        private static BattleState State(PachimonState user, PachimonState? target = null) => new(
            new BattleSide(new[] { user }),
            new BattleSide(new[] { target ?? new PachimonState(Stats with { Speed = 50 }, new[] { Attack() }) }));

        private static MovePreviewResult Preview(BattleState state) =>
            MovePreview.Evaluate(state, P1, 0, new StaticTypeChart());

        [Test]
        public void Restore_SetsGivenValues()
        {
            var state = PachimonState.Restore(
                Stats, new[] { Attack() }, 400, new[] { 3 }, StatusCondition.Burn, new[] { 2, 0, 0, 0, -1, 0, 0 },
                new[] { VolatileCondition.Confusion, VolatileCondition.LeechSeed, VolatileCondition.Bind },
                turnsOnField: 2, protectChain: 1);

            Assert.AreEqual(400, state.CurrentHp);
            Assert.AreEqual(3, state.CurrentPp[0]);
            Assert.AreEqual(StatusCondition.Burn, state.Status);
            Assert.AreEqual(2, state.Volatile.Stages[BattleStat.Attack]);
            Assert.AreEqual(-1, state.Volatile.Stages[BattleStat.Speed]);
            Assert.IsNotNull(state.Volatile.ConfusionLeft);
            Assert.IsNotNull(state.Volatile.BindLeft);
            Assert.IsTrue(state.Volatile.Seeded);
            Assert.AreEqual(2, state.Volatile.TurnsOnField);
            Assert.AreEqual(1, state.Volatile.ProtectChain);
        }

        [Test]
        public void Damage_MatchesActualWithoutCriticalAndMaxRoll()
        {
            var user = PachimonState.Restore(
                Stats, new[] { Attack() }, 1000, status: StatusCondition.Burn, stages: new[] { 2 });
            var state = State(user);
            var preview = Preview(state);

            var result = BattleEngine.ProcessTurn(
                state, PlayerAction.UseMove(0), null, new StaticTypeChart(), new FixedRandomSource(new[] { 1, 24, 100 }));

            var damaged = result.Actions.SelectMany(a => a.Events).OfType<MoveDamagedEvent>().Single();
            Assert.IsFalse(damaged.Critical);
            Assert.AreEqual(damaged.Damage, preview.Damage);
            Assert.AreEqual(90, preview.HitChance);
        }

        [Test]
        public void MultiHit_CountsThreeOrFixedHits_AndIgnoresChanceDouble()
        {
            int single = Preview(State(new PachimonState(Stats, new[] { Attack() }))).Damage;
            int Damage(IBattleEffect effect) =>
                Preview(State(new PachimonState(Stats, new[] { Attack(effect) }))).Damage;

            Assert.AreEqual(single * 3, Damage(new MultiHitEffect(0)));
            Assert.AreEqual(single * 2, Damage(new MultiHitEffect(2)));
            Assert.AreEqual(single, Damage(new DoublePowerByChanceEffect(100)));
            Assert.AreEqual(single, Damage(new RaiseCriticalStageEffect(3)));
        }

        [Test]
        public void Fails_WhenConditionIsNotMetOrNothingChanges_WithoutChangingState()
        {
            var late = PachimonState.Restore(
                Stats, new[] { Attack(new FirstActionOnlyEffect()) }, 1000, turnsOnField: 1);
            Assert.IsTrue(Preview(State(late)).Fails);

            var heal = Attack(new HealSelfEffect(50)) with { Category = MoveCategory.Status };
            Assert.IsTrue(Preview(State(new PachimonState(Stats, new[] { heal }))).Fails);

            var burn = Attack(new InflictConditionEffect(InflictedCondition.Burn, 30)) with
            {
                Category = MoveCategory.Status,
            };
            var state = State(new PachimonState(Stats, new[] { burn }));
            Assert.IsFalse(Preview(state).Fails);
            Assert.AreEqual(StatusCondition.None, state.Player2.Active.Status);
        }
    }
}
