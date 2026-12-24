namespace Atlas.BattleCore
{
    // 効果の部品の印。どの場面で効くかは、下のような場面ごとのinterfaceで表す。
    public interface IBattleEffect { }

    public interface ICriticalStageModifier : IBattleEffect
    {
        int ModifyCriticalStage(int stage);
    }

    // 技が当たった後に効く。
    public interface IAfterHitEffect : IBattleEffect
    {
        bool AffectsOpponent { get; }

        void Apply(EffectContext context);
    }

    // 吸収と反動は、ほかの効果との前後が決まっているため印で分ける。
    public interface IDrainEffect : IAfterHitEffect { }

    public interface IRecoilEffect : IAfterHitEffect { }

    // 外れたか、効果がなかったときに効く。
    public interface IAfterMissEffect : IBattleEffect
    {
        void Apply(EffectContext context);
    }

    public sealed record RaiseCriticalStageEffect(int Amount) : ICriticalStageModifier
    {
        public int ModifyCriticalStage(int stage) => stage + Amount;
    }
}
