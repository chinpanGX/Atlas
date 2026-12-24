namespace Atlas.BattleCore
{
    // 効果の部品の印。どの場面で効くかは、下のような場面ごとのinterfaceで表す。
    public interface IBattleEffect { }

    public interface ICriticalStageModifier : IBattleEffect
    {
        int ModifyCriticalStage(int stage);
    }

    public sealed record RaiseCriticalStageEffect(int Amount) : ICriticalStageModifier
    {
        public int ModifyCriticalStage(int stage) => stage + Amount;
    }
}
