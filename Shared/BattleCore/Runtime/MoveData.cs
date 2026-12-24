using System;
using System.Collections.Generic;

namespace Atlas.BattleCore
{
    public sealed record MoveData(
        ElementType MoveType,
        MoveCategory Category,
        int BasePower,
        int Accuracy,
        int MaxPp)
    {
        public int Priority { get; init; }

        // recordの比較は参照で行うため、効果が無い技は必ず既定の空配列を使う。
        public IReadOnlyList<IBattleEffect> Effects { get; init; } = Array.Empty<IBattleEffect>();
    }
}
