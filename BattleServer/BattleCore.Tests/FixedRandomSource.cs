using System.Collections.Generic;

namespace Atlas.BattleCore.Tests
{
    // テスト用の決定論的IRandomSource実装。あらかじめ用意した値をキューから順に返す。
    // 用意した数を超えて呼ばれた場合は最後の値を返し続ける(テストの安定性優先)。
    internal sealed class FixedRandomSource : IRandomSource
    {
        private readonly Queue<int> ints;
        private int lastInt;

        public FixedRandomSource(IEnumerable<int>? ints = null)
        {
            this.ints = new Queue<int>(ints ?? new int[0]);
        }

        public List<(int Min, int Max)> Calls { get; } = new();

        public int NextInt(int minInclusive, int maxInclusive)
        {
            Calls.Add((minInclusive, maxInclusive));
            lastInt = ints.Count > 0 ? ints.Dequeue() : lastInt;
            return lastInt;
        }
    }
}
