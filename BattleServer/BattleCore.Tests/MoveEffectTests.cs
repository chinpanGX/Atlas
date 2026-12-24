using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Atlas.BattleCore.Tests
{
    public class MoveEffectTests
    {
        private const int Hp = 160;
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

        private static PachimonState Mon(
            MoveData? move = null, ElementType primary = ElementType.Normal, int speed = 50,
            int atk = 100, int def = 100) =>
            new(new ParticipantStats(Level: 50, Hp: Hp, Atk: atk, Def: def, SpAtk: 100, SpDef: 100, Speed: speed,
                    PrimaryType: primary, SecondaryType: null),
                new[] { move ?? Status() });

        private static BattleState State(PachimonState p1, PachimonState p2) =>
            new(new BattleSide(new[] { p1 }), new BattleSide(new[] { p2 }));

        private static FixedRandomSource Rolls(params int[] ints) => new(ints);

        private static TurnResult Turn(
            BattleState state, FixedRandomSource? random = null, PlayerAction? p2 = null, ITypeChart? chart = null) =>
            BattleEngine.ProcessTurn(state, Use, p2, chart ?? new StaticTypeChart(), random ?? Rolls(100));

        private static List<BattleEvent> Events(TurnResult result, BattleSideId side = P1) =>
            result.Actions.Single(a => a.Side == side).Events.ToList();

        private static string[] Names(TurnResult result) =>
            Events(result).Select(e => e is HpChangedEvent hp ? hp.Cause.ToString() : e.GetType().Name).ToArray();

        // 命中、急所(外れ)、ダメージの乱数。
        private static FixedRandomSource Hit() => Rolls(1, 5, 100);

        private static int Damage(PachimonState attacker, PachimonState defender, ITypeChart? chart = null) =>
            Events(Turn(State(attacker, defender), Hit(), chart: chart)).OfType<MoveDamagedEvent>().Single().Damage;

        [Test]
        public void AlwaysHit_DrawsNoAccuracy()
        {
            var defender = Mon();
            defender.Volatile.Stages.Change(BattleStat.Evasion, 6);
            var random = Rolls(5, 100);

            var result = Turn(State(Mon(Attack(new AlwaysHitEffect())), defender), random);

            Assert.AreEqual(1, Events(result).OfType<MoveDamagedEvent>().Count());
            CollectionAssert.AreEqual(new[] { (1, 24), (85, 100) }, random.Calls);
        }

        [Test]
        public void Chance_DrawsOnlyBelowHundredAndOnLivingTarget()
        {
            var sure = Attack(new ChangeTargetStatEffect(BattleStat.Defense, -1, 100));
            var maybe = Attack(new ChangeTargetStatEffect(BattleStat.Defense, -1, 30));

            var random = Hit();
            Turn(State(Mon(sure), Mon()), random);
            Assert.AreEqual(3, random.Calls.Count);

            random = Rolls(1, 5, 100, 30);
            var result = Turn(State(Mon(maybe), Mon()), random);
            Assert.AreEqual(4, random.Calls.Count);
            Assert.AreEqual(-1, Events(result).OfType<StatChangedEvent>().Single().Applied);

            var dying = Mon();
            dying.ApplyDamage(Hp - 1);
            random = Hit();
            Turn(State(Mon(maybe), dying), random);
            Assert.AreEqual(3, random.Calls.Count);
        }

        [Test]
        public void RandomStatus_DrawsChanceThenKind()
        {
            var target = Mon();
            var random = Rolls(1, 5, 100, 20, 2);

            Turn(State(Mon(Attack(new InflictRandomStatusEffect(20))), target), random);

            Assert.AreEqual(StatusCondition.Paralysis, target.Status);
            CollectionAssert.AreEqual(new[] { (1, 100), (1, 24), (85, 100), (1, 100), (1, 3) }, random.Calls);
        }

        [Test]
        public void AfterHit_FollowsFixedOrder()
        {
            var move = Attack(
                new RecoilEffect(50),
                new ChangeSelfStatEffect(BattleStat.Speed, 1, 100),
                new ChangeTargetStatEffect(BattleStat.Defense, -1, 100),
                new DrainEffect(50));
            var attacker = Mon(move);
            attacker.ApplyDamage(80);

            var result = Turn(State(attacker, Mon()), Hit());

            CollectionAssert.AreEqual(
                new[] { "MoveUsedEvent", "MoveDamagedEvent", "Drain", "StatChangedEvent", "StatChangedEvent", "Recoil" },
                Names(result));
            Assert.AreEqual(P2, Events(result).OfType<StatChangedEvent>().First().Side);

            attacker = Mon(move);
            attacker.ApplyDamage(80);
            var dying = Mon();
            dying.ApplyDamage(Hp - 1);
            var state = new BattleState(
                new BattleSide(new[] { attacker }), new BattleSide(new[] { dying, Mon() }));

            CollectionAssert.AreEqual(
                new[] { "MoveUsedEvent", "MoveDamagedEvent", "FaintedEvent", "Drain", "StatChangedEvent", "Recoil" },
                Names(Turn(state, Hit())));
        }

        [Test]
        public void DrainAndRecoil_UseActualLostHpRoundedWithMinimumOne()
        {
            var attacker = Mon(Attack(new DrainEffect(50), new RecoilEffect(33)));
            attacker.ApplyDamage(80);
            var target = Mon();
            target.ApplyDamage(Hp - 1);
            var state = new BattleState(
                new BattleSide(new[] { attacker }), new BattleSide(new[] { target, Mon() }));

            var changes = Events(Turn(state, Hit())).OfType<HpChangedEvent>().Select(e => e.Amount).ToArray();

            CollectionAssert.AreEqual(new[] { 1, -1 }, changes);
        }

        [Test]
        public void Events_RoundDrainHalfUpAndKeepBurnAtLeastOne()
        {
            var attacker = Mon(Attack(new DrainEffect(50)), atk: 2000);
            attacker.ApplyDamage(100);
            var target = Mon();
            target.ApplyDamage(Hp - 101);

            var state = new BattleState(new BattleSide(new[] { attacker }), new BattleSide(new[] { target, Mon() }));
            var drained = Events(Turn(state, Hit())).OfType<HpChangedEvent>().Single();

            Assert.AreEqual(51, drained.Amount);

            var small = new PachimonState(
                new ParticipantStats(50, 15, 100, 100, 100, 100, 50, ElementType.Normal, null), new[] { Status() });
            small.Status = StatusCondition.Burn;
            var burned = Turn(State(small, Mon())).EndOfTurnEvents.OfType<HpChangedEvent>().Single();

            Assert.AreEqual(-1, burned.Amount);
        }

        [TestCase(1, 2)]
        [TestCase(35, 2)]
        [TestCase(36, 3)]
        [TestCase(70, 3)]
        [TestCase(71, 4)]
        [TestCase(85, 4)]
        [TestCase(86, 5)]
        [TestCase(100, 5)]
        public void MultiHit_CountFollowsRoll(int roll, int hits)
        {
            var rolls = new List<int> { 1, roll };
            for (int i = 0; i < hits; i++)
            {
                rolls.AddRange(new[] { 5, 100 });
            }

            var random = new FixedRandomSource(rolls);
            var result = Turn(State(Mon(Attack(new MultiHitEffect(0))), Mon()), random);

            Assert.AreEqual(hits, Events(result).OfType<MoveDamagedEvent>().Count());
            Assert.AreEqual(hits, Events(result).OfType<MultiHitEvent>().Single().Count);
            Assert.AreEqual(2 + hits * 2, random.Calls.Count);
        }

        [Test]
        public void MultiHit_StopsWhenTargetFaints()
        {
            var target = Mon();
            target.ApplyDamage(Hp - 1);

            var result = Turn(State(Mon(Attack(new MultiHitEffect(5))), target), Hit());

            Assert.AreEqual(1, Events(result).OfType<MultiHitEvent>().Single().Count);
            Assert.AreEqual(P1, result.BattleEnd!.Winner);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void FaintedTarget_FailsOnlyMovesAimedAtOpponent(bool aimsAtOpponent)
        {
            var move = aimsAtOpponent
                ? Attack(new CrashOnMissEffect(50), new PaySelfHpEffect(50), new FaintSelfEffect())
                : Status(new ChangeSelfStatEffect(BattleStat.Attack, 2, 100));
            var attacker = Mon(move, speed: 10);
            var recoiling = Mon(Attack(new RecoilEffect(50)), speed: 90);
            recoiling.ApplyDamage(Hp - 1);
            var state = new BattleState(
                new BattleSide(new[] { attacker }), new BattleSide(new[] { recoiling, Mon() }));

            var result = Turn(state, Rolls(1, 5, 100), p2: Use);

            CollectionAssert.AreEqual(
                new[] { "MoveUsedEvent", aimsAtOpponent ? "MoveFailedEvent" : "StatChangedEvent" }, Names(result));
            Assert.IsTrue(recoiling.IsFainted);
            Assert.AreEqual(Hp - Events(result, P2).OfType<MoveDamagedEvent>().Single().Damage, attacker.CurrentHp);
            Assert.AreEqual(aimsAtOpponent, attacker.Volatile.LastMoveFailed);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Recoil_BothFaint_DefenderSideFaintsFirst(bool hasReserve)
        {
            var attacker = Mon(Attack(new RecoilEffect(50)));
            var target = Mon();
            attacker.ApplyDamage(Hp - 1);
            target.ApplyDamage(Hp - 1);
            var state = new BattleState(
                new BattleSide(hasReserve ? new[] { attacker, Mon() } : new[] { attacker }),
                new BattleSide(hasReserve ? new[] { target, Mon() } : new[] { target }));

            var result = Turn(state, Hit());

            Assert.AreEqual(hasReserve ? null : P1, result.BattleEnd?.Winner);
            Assert.AreEqual(hasReserve ? 2 : 0, result.PlayersRequiringForcedSwitch.Count);
            Assert.AreEqual(hasReserve ? 0 : 1, attacker.CurrentHp);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void FaintSelf_UsesStagesThenFaintsFirst(bool hasReserve)
        {
            var attacker = Mon(Attack(new FaintSelfEffect()));
            attacker.Volatile.Stages.Change(BattleStat.Attack, 2);
            var target = Mon();
            target.ApplyDamage(Hp - 30);
            var state = new BattleState(
                new BattleSide(hasReserve ? new[] { attacker, Mon() } : new[] { attacker }),
                new BattleSide(new[] { target }));

            var result = Turn(state, Hit());

            Assert.AreEqual(hasReserve ? P1 : P2, result.BattleEnd!.Winner);
            CollectionAssert.AreEqual(
                hasReserve
                    ? new[] { "MoveUsedEvent", "SelfCost", "FaintedEvent", "MoveDamagedEvent", "FaintedEvent" }
                    : new[] { "MoveUsedEvent", "SelfCost", "FaintedEvent" },
                Names(result));
        }

        [TestCase(2, "miss")]
        [TestCase(1, "immune")]
        public void CrashAndSelfCost_ApplyOnMissAndImmunity(int roll, string kind)
        {
            var move = Attack(new CrashOnMissEffect(50), new PaySelfHpEffect(25)) with
            {
                Accuracy = kind == "miss" ? 1 : 100,
            };
            var chart = new StaticTypeChart().With(ElementType.Normal, ElementType.Ghost,
                EffectivenessResult.Immune);
            var attacker = Mon(move);

            var result = Turn(State(attacker, Mon(primary: ElementType.Ghost)), Rolls(roll), chart: chart);

            CollectionAssert.AreEqual(
                new[] { "MoveUsedEvent", kind == "miss" ? "MoveMissedEvent" : "NoEffectEvent", "Crash", "SelfCost" },
                Names(result));
            Assert.AreEqual(Hp - 120, attacker.CurrentHp);
            Assert.IsTrue(attacker.Volatile.LastMoveFailed);
        }

        [Test]
        public void HealSelf_HealsOrFailsWhenFull()
        {
            var attacker = Mon(Status(new HealSelfEffect(50)));
            var state = State(attacker, Mon());

            CollectionAssert.AreEqual(new[] { "MoveUsedEvent", "MoveFailedEvent" }, Names(Turn(state)));

            attacker.ApplyDamage(100);
            var random = Rolls();
            CollectionAssert.AreEqual(new[] { "MoveUsedEvent", "Heal" }, Names(Turn(state, random)));
            Assert.AreEqual(140, attacker.CurrentHp);
            Assert.AreEqual(0, random.Calls.Count);
        }

        [Test]
        public void ResetTargetStats_ClearsStages()
        {
            var target = Mon();
            target.Volatile.Stages.Change(BattleStat.Attack, 2);

            var result = Turn(State(Mon(Attack(new ResetTargetStatsEffect())), target), Hit());

            Assert.AreEqual(0, target.Volatile.Stages[BattleStat.Attack]);
            Assert.AreEqual(1, Events(result).OfType<StatsResetEvent>().Count());
        }

        [Test]
        public void StatAtLimit_ShownOnlyForStatusMove()
        {
            var effect = new ChangeSelfStatEffect(BattleStat.Attack, 1, 100);
            foreach (var (move, shown) in new[] { (Status(effect), 1), (Attack(effect), 0) })
            {
                var attacker = Mon(move);
                attacker.Volatile.Stages.Change(BattleStat.Attack, 6);

                var result = Turn(State(attacker, Mon()), Hit());

                Assert.AreEqual(shown, Events(result).OfType<StatChangedEvent>().Count(e => e.Applied == 0));
            }
        }

        [Test]
        public void RaiseAllSelfStats_RaisesFive()
        {
            var result = Turn(State(Mon(Status(new RaiseAllSelfStatsEffect(1, 100))), Mon()));

            Assert.AreEqual(5, Events(result).OfType<StatChangedEvent>().Count());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void InflictIfRaised_NeedsRaiseThisTurn(bool raised)
        {
            var target = Mon();
            target.Volatile.StageRaised = raised;

            Turn(State(Mon(Attack(new InflictConditionIfRaisedEffect(InflictedCondition.Burn))), target), Hit());

            Assert.AreEqual(raised ? StatusCondition.Burn : StatusCondition.None, target.Status);
        }

        [TestCase(InflictedCondition.Burn, ElementType.Fire)]
        [TestCase(InflictedCondition.Paralysis, ElementType.Electric)]
        [TestCase(InflictedCondition.Poison, ElementType.Poison)]
        [TestCase(InflictedCondition.Poison, ElementType.Steel)]
        [TestCase(InflictedCondition.BadPoison, ElementType.Poison)]
        [TestCase(InflictedCondition.BadPoison, ElementType.Steel)]
        [TestCase(InflictedCondition.Freeze, ElementType.Ice)]
        [TestCase(InflictedCondition.LeechSeed, ElementType.Grass)]
        public void Immune_StatusMoveShowsNoEffectAndAttackShowsNothing(InflictedCondition condition, ElementType type)
        {
            var effect = new InflictConditionEffect(condition, 100);

            CollectionAssert.AreEqual(
                new[] { "MoveUsedEvent", "NoEffectEvent" },
                Names(Turn(State(Mon(Status(effect)), Mon(primary: type)))));
            CollectionAssert.AreEqual(
                new[] { "MoveUsedEvent", "MoveDamagedEvent" },
                Names(Turn(State(Mon(Attack(effect)), Mon(primary: type)), Hit())));
        }

        [TestCase(InflictedCondition.Sleep)]
        [TestCase(InflictedCondition.Confusion)]
        [TestCase(InflictedCondition.LeechSeed)]
        [TestCase(InflictedCondition.Bind)]
        public void AlreadyAffected_StatusMoveFailsAndAttackShowsNothing(InflictedCondition condition)
        {
            var effect = new InflictConditionEffect(condition, 100);
            PachimonState Affected()
            {
                var mon = Mon();
                mon.Status = StatusCondition.Sleep;
                mon.Volatile.ConfusionLeft = 2;
                mon.Volatile.Seeded = true;
                mon.Volatile.BindLeft = 4;
                return mon;
            }

            var status = Events(Turn(State(Mon(Status(effect)), Affected())));
            var attack = Events(Turn(State(Mon(Attack(effect)), Affected()), Hit()));

            Assert.IsInstanceOf<MoveFailedEvent>(status.Last());
            Assert.AreEqual(2, status.Count);
            Assert.IsInstanceOf<MoveDamagedEvent>(attack.Last());
        }

        [Test]
        public void IgnoreAndBorrowStats_ChangeDamage()
        {
            PachimonState Guarded()
            {
                var mon = Mon(atk: 200, def: 100);
                mon.Volatile.Stages.Change(BattleStat.Defense, 2);
                return mon;
            }

            int plain = Damage(Mon(Attack()), Mon());
            int guarded = Damage(Mon(Attack()), Guarded());

            Assert.Less(guarded, plain);
            Assert.AreEqual(plain, Damage(Mon(Attack(new IgnoreTargetStagesEffect())), Guarded()));
            Assert.Greater(Damage(Mon(Attack(new UseTargetAttackEffect())), Guarded()), guarded);

            var special = Attack() with { Category = MoveCategory.Special };
            Assert.AreEqual(plain, Damage(Mon(special), Guarded()));
            Assert.AreEqual(guarded, Damage(
                Mon(special with { Effects = new IBattleEffect[] { new UsePhysicalDefenseEffect() } }), Guarded()));

            var chart = new StaticTypeChart()
                .With(ElementType.Normal, ElementType.Water, EffectivenessResult.NotVeryEffective);
            Assert.Greater(Damage(Mon(Attack(new SuperEffectiveOnWaterEffect())),
                Mon(primary: ElementType.Water), chart), plain);
        }

        [Test]
        public void ThawBoth_UsableWhileFrozenAndThawsTarget()
        {
            var attacker = Mon(Attack(new ThawBothEffect()));
            attacker.Status = StatusCondition.Freeze;
            var target = Mon();
            target.Status = StatusCondition.Freeze;
            var random = Hit();

            Turn(State(attacker, target), random);

            Assert.AreEqual(StatusCondition.None, attacker.Status);
            Assert.AreEqual(StatusCondition.None, target.Status);
            Assert.AreEqual(3, random.Calls.Count);
        }

        [Test]
        public void ReleaseSelf_ClearsSeedAndBind()
        {
            var attacker = Mon(Status(new ReleaseSelfEffect()));
            attacker.Volatile.Seeded = true;
            attacker.Volatile.BindLeft = 4;

            Turn(State(attacker, Mon()));

            Assert.IsFalse(attacker.Volatile.Seeded);
            Assert.IsNull(attacker.Volatile.BindLeft);
        }

        [Test]
        public void BlockedByTypeImmunity_StatusMoveHasNoEffect()
        {
            var move = Status(
                new InflictConditionEffect(InflictedCondition.Paralysis, 100), new BlockedByTypeImmunityEffect());
            var chart = new StaticTypeChart()
                .With(ElementType.Normal, ElementType.Ground, EffectivenessResult.Immune);
            var target = Mon(primary: ElementType.Ground);

            var result = Turn(State(Mon(move), target), chart: chart);

            CollectionAssert.AreEqual(new[] { "MoveUsedEvent", "NoEffectEvent" }, Names(result));
            Assert.AreEqual(StatusCondition.None, target.Status);
        }
    }
}
