using Atlas.Domain;
using Atlas.MasterData.Enums;
using Atlas.Presentation.Battle;
using NUnit.Framework;

namespace Atlas.Tests.Presentation.Battle
{
    public sealed class BattleConditionDisplayTests
    {
        private const string Player = "self";

        [Test]
        public void ConditionLine_ShowsOnlyChangedStatsAndVolatiles()
        {
            var conditions = new BattleConditions(new BattleStartPayload(
                Snapshot(Player), Snapshot("opponent"), 30, new PachimonMoveSet[0], new string[0], false, false,
                new string[0], new string[0]));
            Assert.That(BattleMessageBuilder.ConditionLine(conditions, Player), Is.Empty);

            conditions.Apply(new VolatileChangedEvent(Player, VolatileCondition.Confusion, VolatilePhase.Started));
            conditions.Apply(new StatChangedEvent(Player, 0, BattleStat.Speed, -1, -1, -1));
            conditions.Apply(new StatChangedEvent(Player, 0, BattleStat.Attack, 2, 2, 2));

            Assert.That(
                BattleMessageBuilder.ConditionLine(conditions, Player), Is.EqualTo("こうげき+2 すばやさ-1 こんらん"));
        }

        [TestCase(StatusCondition.Burn, "やけど", PachimonType.Fire)]
        [TestCase(StatusCondition.Paralysis, "まひ", PachimonType.Electric)]
        [TestCase(StatusCondition.Poison, "どく", PachimonType.Poison)]
        [TestCase(StatusCondition.BadPoison, "もうどく", PachimonType.Poison)]
        [TestCase(StatusCondition.Sleep, "ねむり", PachimonType.Ghost)]
        [TestCase(StatusCondition.Freeze, "こおり", PachimonType.Ice)]
        public void Status_HasLabelAndColor(StatusCondition status, string label, PachimonType colorType)
        {
            Assert.That(BattleMessageBuilder.StatusLabel(status), Is.EqualTo(label));
            Assert.That(BattleMessageBuilder.StatusColorType(status), Is.EqualTo(colorType));
        }

        private static ParticipantSnapshot Snapshot(string playerId) =>
            new(playerId, new PachimonSlot[0], 0, new int[7], new VolatileCondition[0]);
    }
}
