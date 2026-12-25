using System;

namespace Atlas.BattleCore
{
    public enum BattleStat
    {
        Attack,
        Defense,
        SpAttack,
        SpDefense,
        Speed,
        Accuracy,
        Evasion,
    }

    // 能力ごとの段階。倍率は整数で計算する。小数を使うと端数がずれるため。
    public sealed class StatStages
    {
        private const int Min = -6;
        private const int Max = 6;

        private readonly int[] values = new int[Enum.GetValues(typeof(BattleStat)).Length];

        public int this[BattleStat stat] => values[(int)stat];

        // 戻り値は実際に変わった段階数。上限か下限なら0になる。
        internal int Change(BattleStat stat, int amount)
        {
            int before = values[(int)stat];
            values[(int)stat] = Math.Clamp(before + amount, Min, Max);
            return values[(int)stat] - before;
        }

        internal StatStages Clone()
        {
            var copy = new StatStages();
            values.CopyTo(copy.values, 0);
            return copy;
        }

        internal static int Apply(int value, int stage) =>
            stage >= 0 ? value * (2 + stage) / 2 : value * 2 / (2 - stage);

        // 段階の差は、使う側と受ける側を足すと範囲を超えるため、ここで収める。
        internal static int ApplyAccuracy(int accuracy, int stage)
        {
            int clamped = Math.Clamp(stage, Min, Max);
            return clamped >= 0 ? accuracy * (3 + clamped) / 3 : accuracy * 3 / (3 - clamped);
        }
    }
}
