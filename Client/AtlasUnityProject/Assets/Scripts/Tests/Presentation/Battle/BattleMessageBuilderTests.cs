using System;
using Atlas.Domain;
using Atlas.Presentation.Battle;
using NUnit.Framework;

namespace Atlas.Tests.Presentation.Battle
{
    public sealed class BattleMessageBuilderTests
    {
        private const string Name = "テスト";

        [Test]
        public void EventMessages_AreNotEmpty()
        {
            foreach (var isSelf in new[] { true, false })
            {
                AssertText(BattleMessageBuilder.MoveUsed(isSelf, Name, BattleMessageBuilder.StruggleName));
                AssertText(BattleMessageBuilder.Missed);
                AssertText(BattleMessageBuilder.Effectiveness(EffectivenessResult.Immune, isSelf, Name));
                AssertText(BattleMessageBuilder.Critical);
                AssertText(BattleMessageBuilder.Fainted(isSelf, Name));
                AssertText(BattleMessageBuilder.SentOut(isSelf, Name));
                AssertText(BattleMessageBuilder.CouldNotAct(isSelf, Name));
                AssertText(BattleMessageBuilder.StatsReset(isSelf, Name));
                AssertText(BattleMessageBuilder.MoveFailed);
                AssertText(BattleMessageBuilder.Protection(isSelf, Name, blocked: false));
                AssertText(BattleMessageBuilder.Protection(isSelf, Name, blocked: true));
                AssertText(BattleMessageBuilder.MultiHit(3));
            }
        }

        [Test]
        public void StatChanged_HasTextForEveryStatAndAmount()
        {
            foreach (BattleStat stat in Enum.GetValues(typeof(BattleStat)))
            {
                foreach (var applied in new[] { -3, -2, -1, 1, 2, 3 })
                {
                    AssertText(BattleMessageBuilder.StatChanged(true, Name, stat, applied, applied));
                }

                AssertText(BattleMessageBuilder.StatChanged(true, Name, stat, 1, 0));
                AssertText(BattleMessageBuilder.StatChanged(true, Name, stat, -1, 0));
            }
        }

        [Test]
        public void StatusMessages_HaveTextForEveryStatus()
        {
            foreach (StatusCondition status in Enum.GetValues(typeof(StatusCondition)))
            {
                if (status == StatusCondition.None)
                {
                    continue;
                }

                AssertText(BattleMessageBuilder.StatusInflicted(true, Name, status));
                AssertText(BattleMessageBuilder.StatusCured(true, Name, status));
            }
        }

        [Test]
        public void VolatileChanged_IsNullOnlyForActiveExceptConfusion()
        {
            foreach (VolatileCondition condition in Enum.GetValues(typeof(VolatileCondition)))
            {
                foreach (VolatilePhase phase in Enum.GetValues(typeof(VolatilePhase)))
                {
                    var message = BattleMessageBuilder.VolatileChanged(true, Name, condition, phase);
                    if (phase == VolatilePhase.Active && condition != VolatileCondition.Confusion)
                    {
                        Assert.IsNull(message);
                    }
                    else
                    {
                        AssertText(message);
                    }
                }
            }
        }

        [Test]
        public void ActionPrevented_HasTextForEveryReason()
        {
            foreach (ActionPreventionReason reason in Enum.GetValues(typeof(ActionPreventionReason)))
            {
                AssertText(BattleMessageBuilder.ActionPrevented(true, Name, reason));
            }
        }

        [Test]
        public void HpChanged_IsNullOnlyForLeechSeedHealAndSelfCost()
        {
            foreach (HpChangeCause cause in Enum.GetValues(typeof(HpChangeCause)))
            {
                var message = BattleMessageBuilder.HpChanged(true, Name, cause);
                if (cause is HpChangeCause.LeechSeedHeal or HpChangeCause.SelfCost)
                {
                    Assert.IsNull(message);
                }
                else
                {
                    AssertText(message);
                }
            }
        }

        private static void AssertText(string message)
        {
            Assert.IsFalse(string.IsNullOrEmpty(message));
        }
    }
}
