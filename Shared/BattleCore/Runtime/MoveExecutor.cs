#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Atlas.BattleCore
{
    // 技1つを、PPの消費から当たった後の処理まで受け持つ。
    internal static class MoveExecutor
    {
        internal static (ActionLog Log, BattleEndResult? BattleEnd) Execute(
            BattleState state,
            BattleSideId side,
            PlayerAction action,
            ITypeChart typeChart,
            IRandomSource random,
            bool opponentWillMove,
            bool opponentSwitched)
        {
            var attackerSide = state.GetSide(side);

            // 自身が同ターン中の先行行動で既に瀕死になっている場合は非行動(Skip)扱い。
            if (attackerSide.Active.IsFainted)
            {
                return (BattleEngine.SkipLog(side, Array.Empty<BattleEvent>()), null);
            }

            var attacker = attackerSide.Active;
            var move = BattleEngine.MoveOf(state, side, action);
            bool struggle = action.Kind == ActionKind.Struggle;

            var events = new List<BattleEvent>();
            var log = new ActionLog(side, BattleActionKind.Move, action.MoveIndex, PartySlot: null, events);

            var (canMove, selfEnd) = BeforeMoveCheck.Check(state, side, Has<ThawBothEffect>(move), random, events);
            if (!canMove)
            {
                attacker.Volatile.LastMoveFailed = true;
                return (log, selfEnd);
            }

            // PP消費: 命中/外れ/状態技に関わらず、技を選択した時点で1消費する
            if (!struggle)
            {
                attacker.ConsumeMovePp(action.MoveIndex);
            }

            events.Add(new MoveUsedEvent(side, action.MoveIndex, struggle ? 0 : 1));

            var context = new EffectContext(state, side, move, random, events)
            {
                OpponentWillMove = opponentWillMove,
                OpponentSwitched = opponentSwitched,
            };
            var (battleEnd, failed) = Use(context, typeChart);

            // 威力の計算で前の値を読めるように、技の処理が終わってから書き換える。
            attacker.Volatile.LastMoveFailed = failed;
            return (log, battleEnd);
        }

        private static (BattleEndResult? BattleEnd, bool Failed) Use(EffectContext context, ITypeChart typeChart)
        {
            var move = context.Move;
            var attacker = context.User;
            var defender = context.Target;
            var events = context.Events;
            bool attack = move.Category != MoveCategory.Status;
            bool targetsOpponent = TargetsOpponent(move);

            if (!CanUse(context))
            {
                events.Add(new MoveFailedEvent(context.UserSide));
                return (null, true);
            }

            // 倒れると状態が作り直されるため、命中とダメージに使う段階は先に持っておく。
            var attackerVolatile = attacker.Volatile;
            bool faintSelf = Has<FaintSelfEffect>(move);
            if (faintSelf)
            {
                context.DamageUser(attacker.CurrentHp, HpChangeCause.SelfCost);
                if (BattleEngine.ResolveFaint(context.State, context.UserSide, events) is { } end)
                {
                    return (end, false);
                }
            }

            if (Has<ProtectEffect>(move))
            {
                return (null, !Protect(context));
            }

            if (targetsOpponent)
            {
                if (defender.Volatile.Protecting)
                {
                    events.Add(new ProtectionEvent(context.TargetSide, Blocked: true));
                    return (Miss(context, faintSelf), false);
                }

                if (!Has<AlwaysHitEffect>(move) && !TurnResolver.RollHit(
                        move, context.Random, AccuracyStage(move, attackerVolatile, defender.Volatile)))
                {
                    events.Add(new MoveMissedEvent(context.UserSide));
                    return (Miss(context, faintSelf), true);
                }

                if (IsImmune(move, defender.Stats, typeChart))
                {
                    AddNoEffect(context);
                    return (Miss(context, faintSelf), true);
                }
            }

            if (attack && Damage(context, attackerVolatile, typeChart) is { } decided)
            {
                return (decided, false);
            }

            AfterHit(context);

            bool failed = false;
            if (!attack && !context.Applied)
            {
                // タイプが理由のものと混ざるときは、タイプを理由にする。
                if (context.TypeImmune)
                {
                    AddNoEffect(context);
                    failed = true;
                }
                else if (context.Failed)
                {
                    events.Add(new MoveFailedEvent(context.UserSide));
                    failed = true;
                }
            }

            return (ResolveUserFaint(context, faintSelf), failed);
        }

        internal static bool TargetsOpponent(MoveData move) =>
            move.Category != MoveCategory.Status
            || move.Effects.OfType<IAfterHitEffect>().Any(e => e.AffectsOpponent);

        internal static bool CanUse(EffectContext context) =>
            context.Move.Effects.OfType<IUseCondition>().All(c => c.IsMet(context))
            && !(TargetsOpponent(context.Move) && context.Target.IsFainted);

        internal static int AccuracyStage(MoveData move, VolatileState user, VolatileState target) =>
            user.Stages[BattleStat.Accuracy]
            - (Has<IgnoreTargetStagesEffect>(move) ? 0 : target.Stages[BattleStat.Evasion]);

        // 変化技は、相性を見る部品があるものだけが効果なしになる。
        internal static bool IsImmune(MoveData move, ParticipantStats defender, ITypeChart typeChart) =>
            (move.Category != MoveCategory.Status || Has<BlockedByTypeImmunityEffect>(move))
            && DamageCalculator.IsImmune(move, defender, typeChart, Has<SuperEffectiveOnWaterEffect>(move));

        // 戻り値は、体勢に入れたか。
        private static bool Protect(EffectContext context)
        {
            const int maxChain = 6;
            var user = context.User.Volatile;

            // 後から技が来ないときは、乱数を引かずに失敗にする。
            bool success = context.OpponentWillMove
                && (user.ProtectChain == 0
                    || context.Random.NextInt(1, (int)Math.Pow(3, user.ProtectChain)) == 1);
            if (!success)
            {
                context.Events.Add(new MoveFailedEvent(context.UserSide));
                return false;
            }

            user.Protecting = true;
            user.ProtectChain = Math.Min(user.ProtectChain + 1, maxChain);
            context.Events.Add(new ProtectionEvent(context.UserSide, Blocked: false));
            return true;
        }

        // 戻り値は、相手が全滅したときの決着。
        private static BattleEndResult? Damage(
            EffectContext context, VolatileState attackerVolatile, ITypeChart typeChart)
        {
            var move = context.Move;
            var attacker = context.User;
            var defender = context.Target;
            int defenderIndex = context.State.GetSide(context.TargetSide).ActiveIndex;

            var multiHit = move.Effects.OfType<MultiHitEffect>().FirstOrDefault();
            int hits = multiHit is null ? 1 : multiHit.Hits > 0 ? multiHit.Hits : RollHitCount(context.Random);

            // 確率で変わる威力があるため、回数を引いた後に1度だけ決める。
            var modifiers = BuildModifiers(context, attackerVolatile, move.Effects.OfType<IPowerModifier>());
            int count = 0;
            while (count < hits && !defender.IsFainted)
            {
                var result = DamageCalculator.Calculate(
                    attacker.Stats, defender.Stats, move, typeChart, context.Random, modifiers);
                int before = defender.CurrentHp;
                defender.ApplyDamage(result.Damage);
                defender.Volatile.TookMoveDamage = true;
                context.DamageDealt += before - defender.CurrentHp;
                context.Events.Add(new MoveDamagedEvent(context.TargetSide, defenderIndex, result.Damage,
                    defender.CurrentHp, result.Critical, result.Effectiveness));
                count++;
            }

            if (multiHit is not null)
            {
                context.Events.Add(new MultiHitEvent(context.TargetSide, count));
            }

            return defender.IsFainted
                ? BattleEngine.ResolveFaint(context.State, context.TargetSide, context.Events)
                : null;
        }

        internal static DamageModifiers BuildModifiers(
            EffectContext context, VolatileState attackerVolatile, IEnumerable<IPowerModifier> powerModifiers)
        {
            var move = context.Move;
            var defender = context.Target;
            bool physical = move.Category == MoveCategory.Physical;
            bool useTargetAttack = Has<UseTargetAttackEffect>(move);
            bool usePhysicalDefense = Has<UsePhysicalDefenseEffect>(move);
            var attackStages = useTargetAttack ? defender.Volatile.Stages : attackerVolatile.Stages;
            return new DamageModifiers
            {
                Power = powerModifiers.Aggregate(
                    move.BasePower, (current, modifier) => modifier.ModifyPower(current, context)),
                AttackStage = attackStages[physical ? BattleStat.Attack : BattleStat.SpAttack],
                DefenseStage = Has<IgnoreTargetStagesEffect>(move)
                    ? 0
                    : defender.Volatile.Stages[
                        physical || usePhysicalDefense ? BattleStat.Defense : BattleStat.SpDefense],
                Burned = context.User.Status == StatusCondition.Burn && !Has<DoublePowerIfSelfStatusEffect>(move),
                UseTargetAttack = useTargetAttack,
                UsePhysicalDefense = usePhysicalDefense,
                SuperEffectiveOnWater = Has<SuperEffectiveOnWaterEffect>(move),
            };
        }

        private static int RollHitCount(IRandomSource random)
        {
            // 2回と3回は35%ずつ、4回と5回は15%ずつ。
            int roll = random.NextInt(1, 100);
            return roll <= 35 ? 2 : roll <= 70 ? 3 : roll <= 85 ? 4 : 5;
        }

        // 吸収、受けた側への効果、使った側への効果、反動の順。
        private static void AfterHit(EffectContext context)
        {
            var effects = context.Move.Effects.OfType<IAfterHitEffect>().OrderBy(Order).ToList();

            Apply(context, effects.Where(e => Order(e) <= 1));

            var move = context.Move;
            if (move.Category != MoveCategory.Status && move.MoveType == ElementType.Fire && !move.Typeless
                && !context.Target.IsFainted && context.Target.Status == StatusCondition.Freeze)
            {
                ConditionRules.CureStatus(context.State, context.TargetSide, context.Events);
            }

            Apply(context, effects.Where(e => Order(e) > 1));
            PaySelfHp(context);
        }

        private static int Order(IAfterHitEffect effect) => effect switch
        {
            IDrainEffect => 0,
            IRecoilEffect => 3,
            _ => effect.AffectsOpponent ? 1 : 2,
        };

        private static void Apply(EffectContext context, IEnumerable<IAfterHitEffect> effects)
        {
            foreach (var effect in effects)
            {
                // 倒れた側への効果は起こさない。乱数も引かない。
                if (!(effect.AffectsOpponent ? context.Target : context.User).IsFainted)
                {
                    effect.Apply(context);
                }
            }
        }

        private static BattleEndResult? Miss(EffectContext context, bool faintResolved)
        {
            if (!context.User.IsFainted)
            {
                foreach (var effect in context.Move.Effects.OfType<IAfterMissEffect>())
                {
                    effect.Apply(context);
                }

                PaySelfHp(context);
            }

            return ResolveUserFaint(context, faintResolved);
        }

        private static void PaySelfHp(EffectContext context)
        {
            foreach (var cost in context.Move.Effects.OfType<PaySelfHpEffect>())
            {
                context.DamageUser(
                    DamageCalculator.RoundedPercent(context.User.Stats.Hp, cost.Percent), HpChangeCause.SelfCost);
            }
        }

        private static BattleEndResult? ResolveUserFaint(EffectContext context, bool faintResolved) =>
            !faintResolved && context.User.IsFainted
                ? BattleEngine.ResolveFaint(context.State, context.UserSide, context.Events)
                : null;

        private static void AddNoEffect(EffectContext context) =>
            context.Events.Add(new NoEffectEvent(
                context.TargetSide, context.State.GetSide(context.TargetSide).ActiveIndex));

        private static bool Has<T>(MoveData move) where T : IBattleEffect => move.Effects.OfType<T>().Any();
    }
}
