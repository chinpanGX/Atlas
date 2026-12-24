using Atlas.BattleCore;
using Atlas.MasterData.Enums;
using Atlas.MasterData.Models;

namespace Atlas.BattleServer.Battle
{
    // BattleCoreをマスタの型に依存させないため、効果の行から部品への変換はサーバー側に置く。
    public static class MoveEffectFactory
    {
        public static IBattleEffect Create(MoveEffectsData row) => row.Effect switch
        {
            MoveEffectKind.RaiseCriticalStage when row.Param is >= 1 and <= 3 => new RaiseCriticalStageEffect(row.Param),
            _ => throw new InvalidOperationException(
                $"move_effect_id {row.MoveEffectId} is not supported: effect={row.Effect}, param={row.Param}"),
        };
    }
}
