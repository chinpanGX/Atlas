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

    public sealed record MoveUsedEvent(BattleSideId Side, int MoveIndex) : BattleEvent;

    public sealed record MoveMissedEvent(BattleSideId Side) : BattleEvent;

    public sealed record NoEffectEvent(BattleSideId TargetSide, int TargetIndex) : BattleEvent;

    public sealed record MoveDamagedEvent(
        BattleSideId TargetSide, int TargetIndex, int Damage, int RemainingHp,
        bool Critical, EffectivenessResult Effectiveness) : BattleEvent;

    public sealed record FaintedEvent(BattleSideId Side, int PartyIndex) : BattleEvent;

    public sealed record SwitchedInEvent(BattleSideId Side, int PartyIndex, int RemainingHp) : BattleEvent;

    public sealed record CouldNotActEvent(BattleSideId Side) : BattleEvent;

    // 行動1つと、その中で起きたこと。
    public sealed record ActionLog(
        BattleSideId Side, BattleActionKind Kind, int? MoveIndex, int? PartySlot, IReadOnlyList<BattleEvent> Events);

    public sealed record BattleEndResult(BattleSideId Winner, BattleEndReason Reason);

    public sealed record TurnResult(
        int TurnNumber,
        IReadOnlyList<ActionLog> Actions,
        IReadOnlyList<BattleSideId> PlayersRequiringForcedSwitch,
        BattleEndResult? BattleEnd);
}
