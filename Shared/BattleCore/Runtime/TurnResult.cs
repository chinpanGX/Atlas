#nullable enable
using System;
using System.Collections.Generic;

namespace Atlas.BattleCore
{
    public enum BattleActionKind
    {
        Move,
        Switch,

        // タイムアウト or 強制交代未対応 or 自身が同ターン中に瀕死になったことによる非行動
        Skip,
    }

    public enum BattleEndReason
    {
        AllFainted,
        Forfeit,
        DisconnectTimeout,
    }

    public abstract record BattleEvent;

    public sealed record MoveUsedEvent(BattleSideId Side, int MoveIndex, int PpCost = 1) : BattleEvent;

    public sealed record MoveMissedEvent(BattleSideId Side) : BattleEvent;

    public sealed record NoEffectEvent(BattleSideId TargetSide, int TargetIndex) : BattleEvent;

    public sealed record MoveDamagedEvent(
        BattleSideId TargetSide, int TargetIndex, int Damage, int RemainingHp,
        bool Critical, EffectivenessResult Effectiveness) : BattleEvent;

    public sealed record FaintedEvent(BattleSideId Side, int PartyIndex) : BattleEvent;

    public sealed record SwitchedInEvent(BattleSideId Side, int PartyIndex, int RemainingHp) : BattleEvent;

    public sealed record CouldNotActEvent(BattleSideId Side) : BattleEvent;

    public sealed record StatusInflictedEvent(BattleSideId Side, int PartyIndex, StatusCondition Status) : BattleEvent;

    public sealed record StatusCuredEvent(BattleSideId Side, int PartyIndex, StatusCondition Status) : BattleEvent;

    public enum VolatilePhase
    {
        Started,
        Active,
        Ended,
    }

    public sealed record VolatileChangedEvent(
        BattleSideId Side, VolatileCondition Condition, VolatilePhase Phase) : BattleEvent;

    public enum ActionPreventionReason
    {
        Sleep,
        Freeze,
        Flinch,
        Paralysis,
        Recharge,
    }

    public sealed record ActionPreventedEvent(BattleSideId Side, ActionPreventionReason Reason) : BattleEvent;

    public enum HpChangeCause
    {
        Burn,
        Poison,
        LeechSeed,
        LeechSeedHeal,
        Bind,
        Confusion,
        Recoil,
        Crash,
        Struggle,
        SelfCost,
        Drain,
        Heal,
    }

    // 技のダメージ以外のHPの変化。Amountは、減れば負、増えれば正。
    public sealed record HpChangedEvent(
        BattleSideId Side, int PartyIndex, int Amount, int RemainingHp, HpChangeCause Cause) : BattleEvent;

    // Appliedが0なら、上限か下限で変わらなかった。
    public sealed record StatChangedEvent(
        BattleSideId Side, int PartyIndex, BattleStat Stat, int Requested, int Applied, int Stage) : BattleEvent;

    public sealed record StatsResetEvent(BattleSideId Side) : BattleEvent;

    public sealed record MoveFailedEvent(BattleSideId Side) : BattleEvent;

    // Blockedがfalseなら体勢に入った、trueなら技を防いだ。Sideは守る側。
    public sealed record ProtectionEvent(BattleSideId Side, bool Blocked) : BattleEvent;

    public sealed record MultiHitEvent(BattleSideId TargetSide, int Count) : BattleEvent;

    // 行動1つと、その中で起きたこと。
    public sealed record ActionLog(
        BattleSideId Side, BattleActionKind Kind, int? MoveIndex, int? PartySlot, IReadOnlyList<BattleEvent> Events);

    public sealed record BattleEndResult(BattleSideId Winner, BattleEndReason Reason);

    public sealed record TurnResult(
        int TurnNumber,
        IReadOnlyList<ActionLog> Actions,
        IReadOnlyList<BattleSideId> PlayersRequiringForcedSwitch,
        BattleEndResult? BattleEnd)
    {
        public IReadOnlyList<BattleEvent> EndOfTurnEvents { get; init; } = Array.Empty<BattleEvent>();
    }
}
