using System;
using Cysharp.Threading.Tasks;

namespace Atlas.Domain
{
    // BattleServerとの対戦の接続。IBattleHub/IBattleHubReceiver(Shared/BattleContracts)と対になる。Client側の画面・進行制御は
    // このインターフェースのみに依存し、Atlas.BattleCoreやDomain.MasterDataを直接知らない。実装はRealtimeBattleConnection。
    public interface IBattleConnection
    {
        UniTask<JoinResult> JoinAsync(string battleToken, string matchId);
        UniTask SubmitSelectionAsync(string[] playerPachimonIds);
        UniTask SubmitMoveAsync(MoveRequest move);
        UniTask SwitchAsync(int partySlot);
        UniTask ForfeitAsync();
        // ターン結果の演出を流し終えて入力できる状態になった(対戦開始・再接続の後も送る)。サーバーは両者がそろってから
        // ターンの制限時間を数え始め、OnTurnStartで知らせる。
        UniTask ReadyForTurnAsync();

        event Action<SelectionStartPayload> OnSelectionStart;
        event Action<BattleStartPayload> OnMatchStart;
        event Action<TurnResultPayload> OnTurnResult;
        event Action<BattleEndPayload> OnBattleEnd;
        // ターンの制限時間を数え始めた。引数は制限時間の秒数。
        event Action<int> OnTurnStart;
        event Action OnOpponentDisconnected;
        event Action OnOpponentReconnected;

        // 自分の接続が切れ、同じbattleToken/matchIdで参加し直している間。参加し直せたらOnReconnected
        // (盤面はサーバーが再送するOnSelectionStart/OnMatchStartで戻す)、諦めたらOnConnectionLostが届く。
        // 決着後と、自分から閉じた(Dispose)後は参加し直さない。
        event Action OnReconnecting;
        event Action OnReconnected;
        event Action OnConnectionLost;
    }

    public enum JoinResultStatus { Success, InvalidToken, MatchNotFound, AlreadyJoined }

    public sealed record JoinResult(JoinResultStatus Status);

    public sealed record MoveRequest(string MoveId);

    // 技のマスターに無い技のMoveId。
    public static class BattleMoveIds
    {
        public const string Struggle = "struggle";
    }

    // 選出画面の表示内容。両者の参加が揃った時点で届く。SelfPartyは自分の
    // パーティ(枠番号順)で、SubmitSelectionAsyncにはここから1〜MaxSelectionCount体選んで送る。相手のパーティは
    // どのパチモンかだけ分かる(個体ID・技は送られない)。RemainingSecondsは選出の残り時間(選出中の再接続で
    // 再送された場合は経過分を引いた値)。SelectionSubmittedは自分が選出を送信済みか。
    public sealed record SelectionStartPayload(
        PartyPachimon[] SelfParty, int[] OpponentPartyPachimonIds, int MaxSelectionCount, int RemainingSeconds,
        bool SelectionSubmitted);

    public sealed record PartyPachimon(string PlayerPachimonId, int PachimonId);

    // SelfMovesは自分側の選出各枠の技(Self.SelectedPachimonとインデックスが対応)。サーバーが判定に使う
    // 技そのものなので、技の表示・送信は手元の所持データではなくこれを使う。
    // 残りの3つは再接続時の再送でターンの途中の状態を戻すためのもの(対戦開始時は空・false)。
    // PlayersRequiringForcedSwitchは今が強制交代ターンなら交代を求められている側、ActionSubmittedは自分が
    // このターンの行動を送信済みか、OpponentDisconnectedは相手が切断して再接続の猶予中か。
    // PlayersUnableToAct/PlayersUnableToSwitchはTurnResultPayloadと同じ意味。
    public sealed record BattleStartPayload(
        ParticipantSnapshot Self, ParticipantSnapshot Opponent, int TurnTimeLimitSeconds, PachimonMoveSet[] SelfMoves,
        string[] PlayersRequiringForcedSwitch, bool ActionSubmitted, bool OpponentDisconnected,
        string[] PlayersUnableToAct, string[] PlayersUnableToSwitch);

    // 選出1枠分の技。Movesのインデックスが技スロット。
    public sealed record PachimonMoveSet(MoveState[] Moves);

    public sealed record MoveState(string MoveId, int CurrentPp, int MaxPp);

    // StatStagesとVolatilesは場に出ている1体の分。StatStagesはBattleStatの順。
    public sealed record ParticipantSnapshot(
        string PlayerId, PachimonSlot[] SelectedPachimon, int ActivePachimonIndex,
        int[] StatStages, VolatileCondition[] Volatiles);

    // 選出3体のうち「場に出た(=公開された)」枠だけがIsRevealed=true。Selfは常に全枠true、
    // Opponentは初期状態でActivePachimonIndexの1体だけtrue。一度公開された枠は控えに戻っても公開のまま。
    public sealed record PachimonSlot(bool IsRevealed, PachimonBattleState State);

    // Levelは持たない(全パチモン共通の固定値のためUIが固定表示すればよい)。HpPercentは0〜100の
    // 整数で、CurrentHp/MaxHpの生値は送らない(ダメージ計算式の定数を逆算されないようにするため)。
    public sealed record PachimonBattleState(
        string PlayerPachimonId, int PachimonId, int HpPercent, bool IsFainted, StatusCondition Status);

    // Eventsは起きた順に並ぶ。
    // PlayersUnableToActは次のターンに何も送れない側、PlayersUnableToSwitchは交代を選べない側。
    public sealed record TurnResultPayload(
        int TurnNumber, string[] PlayersRequiringForcedSwitch, BattleEvent[] Events,
        string[] PlayersUnableToAct, string[] PlayersUnableToSwitch);

    // PartyIndexは対象の選出枠。
    public abstract record BattleEvent(string PlayerId);

    public sealed record MoveUsedEvent(string PlayerId, string MoveId, int PpCost) : BattleEvent(PlayerId);

    // PlayerIdは技を使った側。
    public sealed record MoveMissedEvent(string PlayerId) : BattleEvent(PlayerId);

    // PlayerIdは技を受けた側。
    public sealed record NoEffectEvent(string PlayerId, int PartyIndex) : BattleEvent(PlayerId);

    // PlayerIdは技を受けた側。
    public sealed record MoveDamagedEvent(
        string PlayerId, int PartyIndex, int HpPercent, bool Critical, EffectivenessResult Effectiveness)
        : BattleEvent(PlayerId);

    public sealed record FaintedEvent(string PlayerId, int PartyIndex) : BattleEvent(PlayerId);

    // RevealedPachimonIdは枠が初めて場に出た時のみ入る。
    public sealed record SwitchedInEvent(string PlayerId, int PartyIndex, int HpPercent, int? RevealedPachimonId)
        : BattleEvent(PlayerId);

    // タイムアウトで行動しなかった。
    public sealed record CouldNotActEvent(string PlayerId) : BattleEvent(PlayerId);

    // Appliedが0なら、上限か下限で変わらなかった。
    public sealed record StatChangedEvent(
        string PlayerId, int PartyIndex, BattleStat Stat, int Requested, int Applied, int Stage)
        : BattleEvent(PlayerId);

    public sealed record StatsResetEvent(string PlayerId) : BattleEvent(PlayerId);

    public sealed record StatusInflictedEvent(string PlayerId, int PartyIndex, StatusCondition Status)
        : BattleEvent(PlayerId);

    public sealed record StatusCuredEvent(string PlayerId, int PartyIndex, StatusCondition Status)
        : BattleEvent(PlayerId);

    public sealed record VolatileChangedEvent(string PlayerId, VolatileCondition Condition, VolatilePhase Phase)
        : BattleEvent(PlayerId);

    public sealed record ActionPreventedEvent(string PlayerId, ActionPreventionReason Reason) : BattleEvent(PlayerId);

    // 技のダメージ以外でHPが変わった。
    public sealed record HpChangedEvent(string PlayerId, int PartyIndex, int HpPercent, HpChangeCause Cause)
        : BattleEvent(PlayerId);

    public sealed record MoveFailedEvent(string PlayerId) : BattleEvent(PlayerId);

    // PlayerIdは守る側。Blockedがfalseなら体勢に入った、trueなら技を防いだ。
    public sealed record ProtectionEvent(string PlayerId, bool Blocked) : BattleEvent(PlayerId);

    // PlayerIdは技を受けた側。
    public sealed record MultiHitEvent(string PlayerId, int Count) : BattleEvent(PlayerId);

    // 以下の列挙型はAtlas.BattleCoreの同名の型と同じ名前にする(Infrastructureが名前で変換する)。
    public enum StatusCondition { None, Burn, Paralysis, Poison, BadPoison, Sleep, Freeze }

    public enum VolatileCondition { Confusion, LeechSeed, Bind }

    public enum VolatilePhase { Started, Active, Ended }

    public enum BattleStat { Attack, Defense, SpAttack, SpDefense, Speed, Accuracy, Evasion }

    public enum ActionPreventionReason { Sleep, Freeze, Flinch, Paralysis, Recharge }

    public enum HpChangeCause
    {
        Burn, Poison, LeechSeed, LeechSeedHeal, Bind, Confusion, Recoil, Crash, Struggle, SelfCost, Drain, Heal,
    }

    // type_chartマスタのeffectiveness(ENUM)とは別物。Atlas.BattleCore.EffectivenessResultとも
    // 別の型(Domain層はAtlas.BattleCoreを直接知らないため)。
    public enum EffectivenessResult
    {
        Immune,
        DoubleNotVeryEffective,
        NotVeryEffective,
        Normal,
        SuperEffective,
        DoubleSuperEffective,
    }

    public sealed record BattleEndPayload(string WinnerId, BattleEndReason Reason);

    public enum BattleEndReason { AllFainted, Forfeit, DisconnectTimeout }
}
