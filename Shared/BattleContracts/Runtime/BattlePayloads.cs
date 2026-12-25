#nullable enable
using Atlas.BattleCore;
using MessagePack;

// IBattleHub/IBattleHubReceiverでやり取りするPayload(MessagePackでシリアライズする)。
// EffectivenessResult/BattleEndReasonはAtlas.BattleCoreの同名enum(定義も同一)をそのまま使う。
namespace Atlas.BattleContracts
{
    public enum JoinResultStatus { Success, InvalidToken, MatchNotFound, AlreadyJoined }

    [MessagePackObject]
    public sealed record JoinResult([property: Key(0)] JoinResultStatus Status);

    // MoveIdはmovesマスタのmove_id(int)を文字列化したもの。
    [MessagePackObject]
    public sealed record MoveRequest([property: Key(0)] string MoveId);

    // 技のマスターに無い技のMoveId。マスターに足すと、DBと育成画面にも出るため足さない。
    public static class BattleMoveIds
    {
        public const string Struggle = "struggle";
    }

    // 選出画面の表示内容。SelfPartyは自分のパーティ(枠番号順)で、SubmitSelectionAsyncにはここから選んだ
    // PlayerPachimonIdを送る。相手のパーティはどのパチモンかだけ見せる(個体ID・技・努力値は送らない)。
    // RemainingSecondsは選出の残り時間(UIのタイマー表示用。再接続時の再送では経過分を引いた値になる)。
    // SelectionSubmittedは自分が選出を送信済みか(再接続時の再送用。送信済みなら相手の選出を待つだけ)。
    [MessagePackObject]
    public sealed record SelectionStartPayload(
        [property: Key(0)] PartyPachimon[] SelfParty,
        [property: Key(1)] int[] OpponentPartyPachimonIds,
        [property: Key(2)] int MaxSelectionCount,
        [property: Key(3)] int RemainingSeconds,
        [property: Key(4)] bool SelectionSubmitted);

    [MessagePackObject]
    public sealed record PartyPachimon(
        [property: Key(0)] string PlayerPachimonId,
        [property: Key(1)] int PachimonId);

    // TurnTimeLimitSecondsはターンの制限時間(数え始めはOnTurnStartで知らせる)。
    // SelfMovesは自分側の選出各枠の技(Self.SelectedPachimonとインデックスが対応)。クライアントは手元の
    // 所持データではなくこれを表示・送信することで、サーバーが判定に使う技と常に一致させる。
    // 相手側の技は非公開のため送らない。
    // 4〜6は再接続時の再送で、ターンの途中の状態を戻すためのもの(対戦開始時は空・false)。
    // PlayersRequiringForcedSwitchは今が強制交代ターンなら交代を求められている側(TurnResultPayloadと同じ意味)。
    // ActionSubmittedは自分がこのターンの行動を送信済みか(送信済みならターン結果を待つだけ)。
    // OpponentDisconnectedは相手が切断して再接続の猶予中か(猶予中は両者とも行動できない)。
    // PlayersUnableToAct/PlayersUnableToSwitchはTurnResultPayloadと同じ意味。
    [MessagePackObject]
    public sealed record BattleStartPayload(
        [property: Key(0)] ParticipantSnapshot Self,
        [property: Key(1)] ParticipantSnapshot Opponent,
        [property: Key(2)] int TurnTimeLimitSeconds,
        [property: Key(3)] PachimonMoveSet[] SelfMoves,
        [property: Key(4)] string[] PlayersRequiringForcedSwitch,
        [property: Key(5)] bool ActionSubmitted,
        [property: Key(6)] bool OpponentDisconnected,
        [property: Key(7)] string[] PlayersUnableToAct,
        [property: Key(8)] string[] PlayersUnableToSwitch);

    // 選出1枠分の技。Movesのインデックスが技スロット(PlayerAction.UseMoveのmoveIndex)。
    [MessagePackObject]
    public sealed record PachimonMoveSet([property: Key(0)] MoveState[] Moves);

    // CurrentPpはOnMatchStart送信時点の残りPP(再接続時の再送では消費済みの値になる)。
    [MessagePackObject]
    public sealed record MoveState(
        [property: Key(0)] string MoveId,
        [property: Key(1)] int CurrentPp,
        [property: Key(2)] int MaxPp);

    // StatStagesとVolatilesは場に出ている1体の分。StatStagesはBattleStatの順。
    [MessagePackObject]
    public sealed record ParticipantSnapshot(
        [property: Key(0)] string PlayerId,
        [property: Key(1)] PachimonSlot[] SelectedPachimon,
        [property: Key(2)] int ActivePachimonIndex,
        [property: Key(3)] int[] StatStages,
        [property: Key(4)] VolatileCondition[] Volatiles);

    // Selfは常に全枠IsRevealed=true。Opponentは場に出た枠だけIsRevealed=trueで、未公開の枠はState=null。
    [MessagePackObject]
    public sealed record PachimonSlot(
        [property: Key(0)] bool IsRevealed,
        [property: Key(1)] PachimonBattleState? State);

    // HpPercentは0〜100の整数。ダメージ計算式の逆算を防ぐため、HPの生値は送らない。
    [MessagePackObject]
    public sealed record PachimonBattleState(
        [property: Key(0)] string PlayerPachimonId,
        [property: Key(1)] int PachimonId,
        [property: Key(2)] int HpPercent,
        [property: Key(3)] bool IsFainted,
        [property: Key(4)] StatusCondition Status);

    // Eventsは起きた順に並ぶ。キー1は行動ごとの結果を送っていた項目の欠番で、
    // 古い形のデータを別の意味で読まないように再利用しない。
    // PlayersUnableToActは次のターンに何も送れない側、PlayersUnableToSwitchは交代を選べない側(表示に使う)。
    [MessagePackObject]
    public sealed record TurnResultPayload(
        [property: Key(0)] int TurnNumber,
        [property: Key(2)] string[] PlayersRequiringForcedSwitch,
        [property: Key(3)] IBattleEventPayload[] Events,
        [property: Key(4)] string[] PlayersUnableToAct,
        [property: Key(5)] string[] PlayersUnableToSwitch);

    // ダメージ量は送らない(HpPercentと同じ理由)。PartyIndexは対象の選出枠。
    [Union(0, typeof(MoveUsedPayload))]
    [Union(1, typeof(MoveMissedPayload))]
    [Union(2, typeof(NoEffectPayload))]
    [Union(3, typeof(MoveDamagedPayload))]
    [Union(4, typeof(FaintedPayload))]
    [Union(5, typeof(SwitchedInPayload))]
    [Union(6, typeof(CouldNotActPayload))]
    [Union(7, typeof(StatChangedPayload))]
    [Union(8, typeof(StatsResetPayload))]
    [Union(9, typeof(StatusInflictedPayload))]
    [Union(10, typeof(StatusCuredPayload))]
    [Union(11, typeof(VolatileChangedPayload))]
    [Union(12, typeof(ActionPreventedPayload))]
    [Union(13, typeof(HpChangedPayload))]
    [Union(14, typeof(MoveFailedPayload))]
    [Union(15, typeof(ProtectionPayload))]
    [Union(16, typeof(MultiHitPayload))]
    public interface IBattleEventPayload { }

    [MessagePackObject]
    public sealed record MoveUsedPayload(
        [property: Key(0)] string PlayerId,
        [property: Key(1)] string MoveId,
        [property: Key(2)] int PpCost) : IBattleEventPayload;

    // PlayerIdは技を使った側。
    [MessagePackObject]
    public sealed record MoveMissedPayload([property: Key(0)] string PlayerId) : IBattleEventPayload;

    // PlayerIdは技を受けた側。
    [MessagePackObject]
    public sealed record NoEffectPayload(
        [property: Key(0)] string PlayerId,
        [property: Key(1)] int PartyIndex) : IBattleEventPayload;

    // PlayerIdは技を受けた側。
    [MessagePackObject]
    public sealed record MoveDamagedPayload(
        [property: Key(0)] string PlayerId,
        [property: Key(1)] int PartyIndex,
        [property: Key(2)] int HpPercent,
        [property: Key(3)] bool Critical,
        [property: Key(4)] EffectivenessResult Effectiveness) : IBattleEventPayload;

    [MessagePackObject]
    public sealed record FaintedPayload(
        [property: Key(0)] string PlayerId,
        [property: Key(1)] int PartyIndex) : IBattleEventPayload;

    // RevealedPachimonIdは枠が初めて場に出た時のみ入る。
    [MessagePackObject]
    public sealed record SwitchedInPayload(
        [property: Key(0)] string PlayerId,
        [property: Key(1)] int PartyIndex,
        [property: Key(2)] int HpPercent,
        [property: Key(3)] int? RevealedPachimonId) : IBattleEventPayload;

    // タイムアウトで行動しなかった。
    [MessagePackObject]
    public sealed record CouldNotActPayload([property: Key(0)] string PlayerId) : IBattleEventPayload;

    // Appliedが0なら、上限か下限で変わらなかった。
    [MessagePackObject]
    public sealed record StatChangedPayload(
        [property: Key(0)] string PlayerId,
        [property: Key(1)] int PartyIndex,
        [property: Key(2)] BattleStat Stat,
        [property: Key(3)] int Requested,
        [property: Key(4)] int Applied,
        [property: Key(5)] int Stage) : IBattleEventPayload;

    [MessagePackObject]
    public sealed record StatsResetPayload([property: Key(0)] string PlayerId) : IBattleEventPayload;

    [MessagePackObject]
    public sealed record StatusInflictedPayload(
        [property: Key(0)] string PlayerId,
        [property: Key(1)] int PartyIndex,
        [property: Key(2)] StatusCondition Status) : IBattleEventPayload;

    [MessagePackObject]
    public sealed record StatusCuredPayload(
        [property: Key(0)] string PlayerId,
        [property: Key(1)] int PartyIndex,
        [property: Key(2)] StatusCondition Status) : IBattleEventPayload;

    [MessagePackObject]
    public sealed record VolatileChangedPayload(
        [property: Key(0)] string PlayerId,
        [property: Key(1)] VolatileCondition Condition,
        [property: Key(2)] VolatilePhase Phase) : IBattleEventPayload;

    [MessagePackObject]
    public sealed record ActionPreventedPayload(
        [property: Key(0)] string PlayerId,
        [property: Key(1)] ActionPreventionReason Reason) : IBattleEventPayload;

    // 技のダメージ以外でHPが変わった。増減はHpPercentから分かるため、量は送らない。
    [MessagePackObject]
    public sealed record HpChangedPayload(
        [property: Key(0)] string PlayerId,
        [property: Key(1)] int PartyIndex,
        [property: Key(2)] int HpPercent,
        [property: Key(3)] HpChangeCause Cause) : IBattleEventPayload;

    [MessagePackObject]
    public sealed record MoveFailedPayload([property: Key(0)] string PlayerId) : IBattleEventPayload;

    // PlayerIdは守る側。Blockedがfalseなら体勢に入った、trueなら技を防いだ。
    [MessagePackObject]
    public sealed record ProtectionPayload(
        [property: Key(0)] string PlayerId,
        [property: Key(1)] bool Blocked) : IBattleEventPayload;

    // PlayerIdは技を受けた側。
    [MessagePackObject]
    public sealed record MultiHitPayload(
        [property: Key(0)] string PlayerId,
        [property: Key(1)] int Count) : IBattleEventPayload;

    [MessagePackObject]
    public sealed record BattleEndPayload(
        [property: Key(0)] string WinnerId,
        [property: Key(1)] BattleEndReason Reason);
}
