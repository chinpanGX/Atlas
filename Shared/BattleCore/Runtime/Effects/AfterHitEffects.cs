using System;

namespace Atlas.BattleCore
{
    public enum InflictedCondition
    {
        Burn,
        Paralysis,
        Poison,
        BadPoison,
        Sleep,
        Freeze,
        Confusion,
        Flinch,
        LeechSeed,
        Bind,
    }

    public sealed record InflictConditionEffect(InflictedCondition Condition, int Chance) : IAfterHitEffect
    {
        public bool AffectsOpponent => true;

        public void Apply(EffectContext context)
        {
            if (context.Roll(Chance))
            {
                context.Inflict(Condition);
            }
        }
    }

    public sealed record InflictRandomStatusEffect(int Chance) : IAfterHitEffect
    {
        private static readonly InflictedCondition[] Candidates =
            { InflictedCondition.Burn, InflictedCondition.Paralysis, InflictedCondition.Freeze };

        public bool AffectsOpponent => true;

        public void Apply(EffectContext context)
        {
            if (context.Roll(Chance))
            {
                context.Inflict(Candidates[context.Random.NextInt(1, Candidates.Length) - 1]);
            }
        }
    }

    public sealed record InflictConditionIfRaisedEffect(InflictedCondition Condition) : IAfterHitEffect
    {
        public bool AffectsOpponent => true;

        public void Apply(EffectContext context)
        {
            if (context.Target.Volatile.StageRaised)
            {
                context.Inflict(Condition);
            }
        }
    }

    public sealed record ChangeTargetStatEffect(BattleStat Stat, int Amount, int Chance) : IAfterHitEffect
    {
        public bool AffectsOpponent => true;

        public void Apply(EffectContext context)
        {
            if (context.Roll(Chance))
            {
                context.ChangeStat(context.TargetSide, Stat, Amount);
            }
        }
    }

    public sealed record ChangeSelfStatEffect(BattleStat Stat, int Amount, int Chance) : IAfterHitEffect
    {
        public bool AffectsOpponent => false;

        public void Apply(EffectContext context)
        {
            if (context.Roll(Chance))
            {
                context.ChangeStat(context.UserSide, Stat, Amount);
            }
        }
    }

    public sealed record RaiseAllSelfStatsEffect(int Amount, int Chance) : IAfterHitEffect
    {
        private static readonly BattleStat[] Stats =
        {
            BattleStat.Attack, BattleStat.Defense, BattleStat.SpAttack, BattleStat.SpDefense, BattleStat.Speed,
        };

        public bool AffectsOpponent => false;

        public void Apply(EffectContext context)
        {
            if (!context.Roll(Chance))
            {
                return;
            }

            foreach (var stat in Stats)
            {
                context.ChangeStat(context.UserSide, stat, Amount);
            }
        }
    }

    public sealed record ResetTargetStatsEffect : IAfterHitEffect
    {
        public bool AffectsOpponent => true;

        public void Apply(EffectContext context)
        {
            var stages = context.Target.Volatile.Stages;
            bool changed = false;
            foreach (BattleStat stat in Enum.GetValues(typeof(BattleStat)))
            {
                changed |= stages.Change(stat, -stages[stat]) != 0;
            }

            if (changed)
            {
                context.Events.Add(new StatsResetEvent(context.TargetSide));
                context.Report(ConditionResult.Applied);
            }
        }
    }

    public sealed record HealSelfEffect(int Percent) : IAfterHitEffect
    {
        public bool AffectsOpponent => false;

        public void Apply(EffectContext context)
        {
            var user = context.User;
            if (user.CurrentHp >= user.Stats.Hp)
            {
                context.Report(ConditionResult.AlreadyAffected);
                return;
            }

            context.HealUser(DamageCalculator.RoundedPercent(user.Stats.Hp, Percent), HpChangeCause.Heal);
        }
    }

    public sealed record DrainEffect(int Percent) : IDrainEffect
    {
        public bool AffectsOpponent => false;

        public void Apply(EffectContext context) =>
            context.HealUser(DamageCalculator.RoundedPercent(context.DamageDealt, Percent), HpChangeCause.Drain);
    }

    public sealed record RecoilEffect(int Percent) : IRecoilEffect
    {
        public bool AffectsOpponent => false;

        public void Apply(EffectContext context) =>
            context.DamageUser(DamageCalculator.RoundedPercent(context.DamageDealt, Percent), HpChangeCause.Recoil);
    }

    public sealed record RechargeEffect : IAfterHitEffect
    {
        public bool AffectsOpponent => false;

        public void Apply(EffectContext context) => context.User.Volatile.MustRecharge = true;
    }

    // わるあがきだけが持つ。与えたダメージではなく最大HPで決まる。
    internal sealed record StruggleRecoilEffect : IRecoilEffect
    {
        private const int Percent = 25;

        public bool AffectsOpponent => false;

        public void Apply(EffectContext context) =>
            context.DamageUser(
                DamageCalculator.RoundedPercent(context.User.Stats.Hp, Percent), HpChangeCause.Struggle);
    }

    public sealed record CrashOnMissEffect(int Percent) : IAfterMissEffect
    {
        public void Apply(EffectContext context) =>
            context.DamageUser(
                DamageCalculator.RoundedPercent(context.User.Stats.Hp, Percent), HpChangeCause.Crash);
    }

    public sealed record ThawBothEffect : IAfterHitEffect
    {
        public bool AffectsOpponent => true;

        public void Apply(EffectContext context)
        {
            if (context.Target.Status == StatusCondition.Freeze)
            {
                ConditionRules.CureStatus(context.State, context.TargetSide, context.Events);
                context.Report(ConditionResult.Applied);
            }
        }
    }

    public sealed record ReleaseSelfEffect : IAfterHitEffect
    {
        public bool AffectsOpponent => false;

        public void Apply(EffectContext context)
        {
            ConditionRules.EndVolatile(context.State, context.UserSide, VolatileCondition.LeechSeed, context.Events);
            ConditionRules.EndVolatile(context.State, context.UserSide, VolatileCondition.Bind, context.Events);
        }
    }
}
