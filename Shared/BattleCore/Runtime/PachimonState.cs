using System;
using System.Collections.Generic;

namespace Atlas.BattleCore
{
    public enum StatusCondition
    {
        None,
        Burn,
        Paralysis,
        Poison,
        BadPoison,
        Sleep,
        Freeze,
    }

    // 選出された1体の対戦中の状態(現在HP等)。Statsは実効ステータス(生成時点で確定)。
    // 段階による変化はStatsに書き込まず、使うときに掛ける。
    public sealed class PachimonState
    {
        public ParticipantStats Stats { get; }
        public IReadOnlyList<MoveData> Moves { get; }
        public int CurrentHp { get; private set; }
        public bool IsFainted => CurrentHp <= 0;
        public StatusCondition Status { get; internal set; }

        // ねむりとこおりでは技を使おうとした回数、もうどくではダメージを受けた回数。
        public int StatusCount { get; internal set; }
        public VolatileState Volatile { get; private set; } = new();

        internal int EffectiveSpeed
        {
            get
            {
                int speed = StatStages.Apply(Stats.Speed, Volatile.Stages[BattleStat.Speed]);
                return Status == StatusCondition.Paralysis ? speed / 2 : speed;
            }
        }

        private readonly int[] currentPp;
        public IReadOnlyList<int> CurrentPp => currentPp;

        public PachimonState(ParticipantStats stats, IReadOnlyList<MoveData> moves)
        {
            if (moves.Count == 0)
            {
                throw new ArgumentException("習得技が1つも無いパチモンは選出できません。", nameof(moves));
            }

            Stats = stats;
            Moves = moves;
            CurrentHp = stats.Hp;

            currentPp = new int[moves.Count];
            for (int i = 0; i < moves.Count; i++)
            {
                currentPp[i] = moves[i].MaxPp;
            }
        }

        public void ApplyDamage(int amount)
        {
            CurrentHp = Math.Max(0, CurrentHp - amount);
            if (IsFainted)
            {
                ResetVolatile();
            }
        }

        // 戻り値は実際に回復した量。最大HPは超えない。
        internal int Heal(int amount)
        {
            int healed = Math.Min(amount, Stats.Hp - CurrentHp);
            CurrentHp += healed;
            return healed;
        }

        internal bool HasType(ElementType type) => Stats.PrimaryType == type || Stats.SecondaryType == type;

        internal void ResetVolatile() => Volatile = new VolatileState();

        // 技使用時にPPを1消費する。命中/外れ/状態技に関わらず、技を選択した時点で消費する
        // (本家ポケモンの挙動に準拠)。PP0の技を選ばせないのは呼び出し側(UI)の責務であり、
        // それでもPP0の技が渡された場合はSwitchToが瀕死のパーティメンバーを拒否するのと
        // 同じ方針でフェイルファストする。
        internal void ConsumeMovePp(int moveIndex)
        {
            if (currentPp[moveIndex] <= 0)
            {
                throw new ArgumentException("PPが残っていない技は選択できません。", nameof(moveIndex));
            }

            currentPp[moveIndex]--;
        }
    }
}
