namespace Atlas.BattleCore
{
    // 有無を見るだけの部品。処理は技の流れの側に置く。
    public sealed record PaySelfHpEffect(int Percent) : IBattleEffect;

    public sealed record FaintSelfEffect : IBattleEffect;

    // Hitsが0なら、回数を乱数で決める。
    public sealed record MultiHitEffect(int Hits) : IBattleEffect;

    public sealed record AlwaysHitEffect : IBattleEffect;

    public sealed record IgnoreTargetStagesEffect : IBattleEffect;

    public sealed record UseTargetAttackEffect : IBattleEffect;

    public sealed record UsePhysicalDefenseEffect : IBattleEffect;

    public sealed record SuperEffectiveOnWaterEffect : IBattleEffect;

    public sealed record BlockedByTypeImmunityEffect : IBattleEffect;

    public sealed record ProtectEffect : IBattleEffect;
}
