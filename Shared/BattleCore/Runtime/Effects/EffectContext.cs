using System.Collections.Generic;

namespace Atlas.BattleCore
{
    // 部品が盤面を変えるときに使う。中身は計算の内側だけで触る。
    public sealed class EffectContext
    {
        private const int CertainChance = 100;

        internal EffectContext(
            BattleState state, BattleSideId userSide, MoveData move, IRandomSource random, List<BattleEvent> events)
        {
            State = state;
            UserSide = userSide;
            TargetSide = state.GetOpponentSideId(userSide);
            Move = move;
            Random = random;
            Events = events;
        }

        internal BattleState State { get; }
        internal BattleSideId UserSide { get; }
        internal BattleSideId TargetSide { get; }
        internal MoveData Move { get; }
        internal IRandomSource Random { get; }
        internal List<BattleEvent> Events { get; }

        // このターンの、まだ処理していない相手の行動に技があるか。
        internal bool OpponentWillMove { get; init; }
        internal bool OpponentSwitched { get; init; }
        internal PachimonState User => State.GetSide(UserSide).Active;
        internal PachimonState Target => State.GetSide(TargetSide).Active;

        // 相手の実際に減ったHP。連続技は合計。
        internal int DamageDealt { get; set; }

        // 変化技が失敗したかを、部品の結果から決めるために持つ。
        internal bool Applied { get; private set; }
        internal bool TypeImmune { get; private set; }
        internal bool Failed { get; private set; }

        internal void Report(ConditionResult result)
        {
            switch (result)
            {
                case ConditionResult.Applied:
                    Applied = true;
                    break;
                case ConditionResult.TypeImmune:
                    TypeImmune = true;
                    break;
                default:
                    Failed = true;
                    break;
            }
        }

        internal bool Roll(int chance) => chance >= CertainChance || Random.NextInt(1, CertainChance) <= chance;

        internal void Inflict(InflictedCondition condition)
        {
            switch (condition)
            {
                case InflictedCondition.Flinch:
                    Target.Volatile.Flinched = true;
                    Report(ConditionResult.Applied);
                    break;
                case InflictedCondition.Confusion:
                    InflictVolatile(VolatileCondition.Confusion);
                    break;
                case InflictedCondition.LeechSeed:
                    InflictVolatile(VolatileCondition.LeechSeed);
                    break;
                case InflictedCondition.Bind:
                    InflictVolatile(VolatileCondition.Bind);
                    break;
                default:
                    var status = condition switch
                    {
                        InflictedCondition.Burn => StatusCondition.Burn,
                        InflictedCondition.Paralysis => StatusCondition.Paralysis,
                        InflictedCondition.Poison => StatusCondition.Poison,
                        InflictedCondition.BadPoison => StatusCondition.BadPoison,
                        InflictedCondition.Sleep => StatusCondition.Sleep,
                        _ => StatusCondition.Freeze,
                    };
                    Report(ConditionRules.ApplyStatus(State, TargetSide, status, Events));
                    break;
            }
        }

        private void InflictVolatile(VolatileCondition condition) =>
            Report(ConditionRules.ApplyVolatile(State, TargetSide, condition, Random, Events));

        internal void ChangeStat(BattleSideId side, BattleStat stat, int amount)
        {
            var battleSide = State.GetSide(side);
            var volatileState = battleSide.Active.Volatile;
            int applied = volatileState.Stages.Change(stat, amount);

            // 攻撃技は、上限か下限で変わらなかったことを知らせない。
            if (applied == 0 && Move.Category != MoveCategory.Status)
            {
                return;
            }

            volatileState.StageRaised |= applied > 0;
            volatileState.StageLowered |= applied < 0;
            Events.Add(new StatChangedEvent(
                side, battleSide.ActiveIndex, stat, amount, applied, volatileState.Stages[stat]));
            Report(ConditionResult.Applied);
        }

        internal void HealUser(int amount, HpChangeCause cause)
        {
            int healed = User.Heal(amount);
            if (healed > 0)
            {
                Events.Add(new HpChangedEvent(
                    UserSide, State.GetSide(UserSide).ActiveIndex, healed, User.CurrentHp, cause));
                Report(ConditionResult.Applied);
            }
        }

        internal void DamageUser(int amount, HpChangeCause cause)
        {
            if (!User.IsFainted)
            {
                BattleEngine.DamageActive(State, UserSide, amount, cause, Events);
            }
        }
    }
}
