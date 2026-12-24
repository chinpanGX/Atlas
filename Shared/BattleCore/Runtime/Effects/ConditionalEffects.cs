using System;
using System.Linq;

namespace Atlas.BattleCore
{
    // 使う条件と、威力を変える部品。
    public sealed record FirstActionOnlyEffect : IUseCondition
    {
        public bool IsMet(EffectContext context) => context.User.Volatile.TurnsOnField == 0;
    }

    public sealed record FailIfDamagedEffect : IUseCondition
    {
        public bool IsMet(EffectContext context) => !context.User.Volatile.TookMoveDamage;
    }

    public sealed record DoublePowerIfTargetStatusEffect : IPowerModifier
    {
        public int ModifyPower(int power, EffectContext context) =>
            context.Target.Status != StatusCondition.None ? power * 2 : power;
    }

    public sealed record DoublePowerIfTargetPoisonedEffect : IPowerModifier
    {
        public int ModifyPower(int power, EffectContext context) =>
            context.Target.Status is StatusCondition.Poison or StatusCondition.BadPoison ? power * 2 : power;
    }

    // やけどの半減を受けないことは、技の流れの側で扱う。
    public sealed record DoublePowerIfSelfStatusEffect : IPowerModifier
    {
        public int ModifyPower(int power, EffectContext context) =>
            context.User.Status is StatusCondition.Burn or StatusCondition.Paralysis
                or StatusCondition.Poison or StatusCondition.BadPoison
                ? power * 2
                : power;
    }

    public sealed record DoublePowerIfMovingLastEffect : IPowerModifier
    {
        public int ModifyPower(int power, EffectContext context) =>
            !context.OpponentWillMove && !context.OpponentSwitched ? power * 2 : power;
    }

    public sealed record DoublePowerIfDamagedEffect : IPowerModifier
    {
        public int ModifyPower(int power, EffectContext context) =>
            context.User.Volatile.TookMoveDamage ? power * 2 : power;
    }

    public sealed record DoublePowerIfStatLoweredEffect : IPowerModifier
    {
        public int ModifyPower(int power, EffectContext context) =>
            context.User.Volatile.StageLowered ? power * 2 : power;
    }

    public sealed record DoublePowerIfLastFailedEffect : IPowerModifier
    {
        public int ModifyPower(int power, EffectContext context) =>
            context.User.Volatile.LastMoveFailed ? power * 2 : power;
    }

    public sealed record DoublePowerByChanceEffect(int Chance) : IPowerModifier
    {
        public int ModifyPower(int power, EffectContext context) => context.Roll(Chance) ? power * 2 : power;
    }

    public sealed record PowerPerFaintedAllyEffect(int Amount) : IPowerModifier
    {
        public int ModifyPower(int power, EffectContext context) =>
            power + Amount * context.State.GetSide(context.UserSide).Party.Count(p => p.IsFainted);
    }

    public sealed record PowerByTargetHpEffect(int MaxPower) : IPowerModifier
    {
        public int ModifyPower(int power, EffectContext context) =>
            Math.Max(1, MaxPower * context.Target.CurrentHp / context.Target.Stats.Hp);
    }

    public sealed record PowerBySlownessEffect : IPowerModifier
    {
        public int ModifyPower(int power, EffectContext context) =>
            // 段階とまひで0になることがあるため、割る数は1以上にする。
            Math.Min(150, 25 * context.Target.EffectiveSpeed / Math.Max(1, context.User.EffectiveSpeed) + 1);
    }

    public sealed record PowerBySpeedEffect : IPowerModifier
    {
        public int ModifyPower(int power, EffectContext context)
        {
            int user = context.User.EffectiveSpeed;
            int target = context.Target.EffectiveSpeed;
            return user >= target * 4 ? 150
                : user >= target * 3 ? 120
                : user >= target * 2 ? 80
                : user >= target ? 60
                : 40;
        }
    }
}
