using System.Collections.Concurrent;
using Atlas.BattleCore;
using Atlas.BattleServer.Auth;
using Atlas.BattleContracts;
using Atlas.BattleServer.Internal;
using Cysharp.Runtime.Multicast;
using Grpc.Core;
using MagicOnion;
using MagicOnion.Server.Hubs;
using Microsoft.Extensions.Options;

namespace Atlas.BattleServer.Battle
{
    public sealed record JoinOutcome(JoinResultStatus Status, BattleSession? Session, int Slot);

    // サーバー全体の対戦状態(ConcurrentDictionary<matchId, BattleSession>)と、その進行ロジックを持つ。
    // 猶予タイマー・ターンタイマーはHubインスタンス(1接続=1インスタンス)の外で発火するため、
    // 進行ロジックはHubではなくこのシングルトンに置き、Hubは呼び出しを委譲するだけにする。
    public sealed class BattleCoordinator(
        IParticipantDataSource dataSource,
        BattleResultReporter reporter,
        IOptions<BattleTimingOptions> timingOptions,
        ILogger<BattleCoordinator> logger)
    {
        private const int MaxSelectionCount = 3;

        // BattleEndPayload.WinnerIdで「勝者なし」を表す値(api-codegenの方針に合わせ、nullではなく空文字で表す)。
        public const string NoWinnerId = "";

        private readonly BattleTimingOptions timing = timingOptions.Value;

        private readonly ConcurrentDictionary<string, BattleSession> sessions = new();

        // System.Randomのインスタンスはスレッドセーフでないため、スレッドセーフなRandom.Sharedを使う。
        private readonly IRandomSource random = new SystemRandomSource(Random.Shared);

        public async Task<JoinOutcome> JoinAsync(
            BattleTokenValidationResult token,
            string matchId,
            Guid connectionId,
            Func<string, ValueTask<IGroup<IBattleHubReceiver>>> addToGroup)
        {
            if (token.Claims is not { } claims || token.Status == BattleTokenStatus.Invalid || claims.MatchId != matchId)
            {
                return new JoinOutcome(JoinResultStatus.InvalidToken, null, -1);
            }

            BattleSession? session;
            if (token.Status == BattleTokenStatus.Valid)
            {
                session = sessions.GetOrAdd(matchId, id => new BattleSession(id));
            }
            else if (!sessions.TryGetValue(matchId, out session))
            {
                // 期限切れトークンは既存の対戦への再接続にのみ使える。
                return new JoinOutcome(JoinResultStatus.InvalidToken, null, -1);
            }

            await session.Gate.WaitAsync();
            try
            {
                if (session.Phase == BattlePhase.Finished)
                {
                    return new JoinOutcome(JoinResultStatus.MatchNotFound, null, -1);
                }

                int slot = session.IndexOf(claims.PlayerId);
                bool isReconnect = slot >= 0;
                if (isReconnect)
                {
                    if (session.Participants[slot]!.IsConnected)
                    {
                        return new JoinOutcome(JoinResultStatus.AlreadyJoined, null, -1);
                    }
                }
                else
                {
                    // battle_tokenの有効期限(30秒)は再接続猶予(60秒)より短いため、再接続時に限り
                    // 期限切れ(署名は正当)のトークンを許容する。新規参加には有効なトークンを要求する。
                    if (token.Status == BattleTokenStatus.Expired)
                    {
                        return new JoinOutcome(JoinResultStatus.InvalidToken, null, -1);
                    }

                    slot = Array.IndexOf(session.Participants, null);
                    if (slot < 0)
                    {
                        // Rust側は1対戦につき2人分しかトークンを発行しないため、通常は起こらない。
                        logger.LogWarning("Third player tried to join. matchId={MatchId} playerId={PlayerId}", matchId, claims.PlayerId);
                        return new JoinOutcome(JoinResultStatus.InvalidToken, null, -1);
                    }

                    // ボットは接続してこないため、相手の人が参加した時点で一緒に参加させる。
                    bool withBot = claims.BotPlayerId != "" && session.Participants[1 - slot] is null;
                    IReadOnlyList<PartyPachimon> party;
                    IReadOnlyList<PartyPachimon>? botParty = null;
                    try
                    {
                        party = await dataSource.GetPartyAsync(claims.PlayerId);
                        if (withBot)
                        {
                            botParty = await dataSource.GetPartyAsync(claims.BotPlayerId);
                        }
                    }
                    catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
                    {
                        // 参加は未確定のまま残るため、クライアントは同じトークンで参加し直せる。
                        logger.LogError(e, "Failed to load party. matchId={MatchId} playerId={PlayerId}", matchId, claims.PlayerId);
                        throw new ReturnStatusException(StatusCode.Unavailable, "failed to load party");
                    }

                    session.Participants[slot] = new BattleParticipant(claims.PlayerId, party);
                    if (botParty is not null)
                    {
                        AddBot(session, 1 - slot, claims.BotPlayerId, botParty);
                    }
                }

                var participant = session.Participants[slot]!;
                participant.ConnectionId = connectionId;
                // グループは空になると作り直されることがあるため、参加のたびに取り直した最新のものから送り先を作る。
                var group = await addToGroup(matchId);
                participant.Receiver = group.Single(connectionId);
                CancelTimer(session.AbsenceTimers[slot]);
                session.AbsenceTimers[slot] = null;

                if (isReconnect)
                {
                    logger.LogInformation("Player reconnected. matchId={MatchId} playerId={PlayerId}", matchId, claims.PlayerId);
                    session.Participants[1 - slot]?.Receiver?.OnOpponentReconnected();

                    // 専用の再同期メソッドは設けず、選出中ならOnSelectionStartを、対戦中なら現在の盤面を
                    // OnMatchStartとして再接続者にだけ再送する。
                    if (session.Phase == BattlePhase.Selecting)
                    {
                        participant.Receiver.OnSelectionStart(BuildSelectionStartPayload(session, slot));
                    }
                    else if (session.Phase == BattlePhase.InProgress)
                    {
                        participant.Receiver.OnMatchStart(BuildStartPayload(session, slot));
                        // 戻った側は盤面を戻し終えてから準備を送る。待っていた側の準備は、切断前のものを残す。
                        participant.ReadyForTurn = false;
                        if (session.AllConnected)
                        {
                            StartReadyWait(session);
                        }
                    }
                }
                else
                {
                    logger.LogInformation("Player joined. matchId={MatchId} playerId={PlayerId} slot={Slot}", matchId, claims.PlayerId, slot);
                    int otherSlot = 1 - slot;
                    if (session.Participants[otherSlot] is null)
                    {
                        // 相手が来ない場合も切断と同じ猶予で打ち切る。
                        StartAbsenceTimer(session, otherSlot);
                    }
                    else if (session.Phase == BattlePhase.WaitingForJoin)
                    {
                        StartSelection(session);
                    }
                }

                return new JoinOutcome(JoinResultStatus.Success, session, slot);
            }
            finally
            {
                session.Gate.Release();
            }
        }

        public async Task SubmitSelectionAsync(BattleSession session, int slot, string[] playerPachimonIds)
        {
            await session.Gate.WaitAsync();
            try
            {
                var participant = session.Participants[slot]!;
                if (participant.SelectedIds is not null)
                {
                    // 再接続後にクライアントが自動送信し直すケースを想定し、2回目以降は無視する。
                    return;
                }

                if (session.Phase is not (BattlePhase.WaitingForJoin or BattlePhase.Selecting))
                {
                    throw new ReturnStatusException(StatusCode.FailedPrecondition, "selection is not accepted in this phase");
                }

                if (playerPachimonIds.Length is < 1 or > MaxSelectionCount
                    || playerPachimonIds.Any(string.IsNullOrEmpty)
                    || playerPachimonIds.Distinct().Count() != playerPachimonIds.Length)
                {
                    throw new ReturnStatusException(StatusCode.InvalidArgument, "invalid selection");
                }

                if (playerPachimonIds.Any(id => participant.Party.All(p => p.PlayerPachimonId != id)))
                {
                    throw new ReturnStatusException(StatusCode.InvalidArgument, "selection contains pachimon not in the party");
                }

                IReadOnlyList<ParticipantLoadout>? loadouts;
                try
                {
                    loadouts = await dataSource.ResolveAsync(participant.PlayerId, playerPachimonIds);
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
                {
                    // APIサーバーに繋がらない・マスタと所持データが食い違う等。選出は未確定のまま残るため、
                    // クライアントは同じ選出を送り直せる。
                    logger.LogError(e, "Failed to resolve loadouts. matchId={MatchId} playerId={PlayerId}", session.MatchId, participant.PlayerId);
                    throw new ReturnStatusException(StatusCode.Unavailable, "failed to load selected pachimon");
                }

                if (loadouts is null)
                {
                    throw new ReturnStatusException(StatusCode.InvalidArgument, "selection contains pachimon not owned by the player");
                }

                participant.SelectedIds = playerPachimonIds;
                participant.Loadouts = loadouts.ToArray();
                participant.Revealed = new bool[loadouts.Count];

                if (session.Participants.All(p => p?.SelectedIds is not null))
                {
                    StartBattle(session);
                }
            }
            finally
            {
                session.Gate.Release();
            }
        }

        public Task SubmitMoveAsync(BattleSession session, int slot, MoveRequest move) =>
            SubmitActionAsync(session, slot, side =>
            {
                if (side.RequiresForcedSwitch)
                {
                    throw new ReturnStatusException(StatusCode.FailedPrecondition, "forced switch is required");
                }

                if (move.MoveId == BattleMoveIds.Struggle)
                {
                    if (side.Active.CurrentPp.Any(pp => pp > 0))
                    {
                        throw new ReturnStatusException(StatusCode.FailedPrecondition, "struggle requires all PP to be used up");
                    }

                    return new PendingAction(PlayerAction.Struggle(), move.MoveId);
                }

                var moves = session.Participants[slot]!.Loadouts![side.ActiveIndex].Moves;
                int moveIndex = moves.ToList().FindIndex(m => m.MoveId == move.MoveId);
                if (moveIndex < 0)
                {
                    throw new ReturnStatusException(StatusCode.InvalidArgument, $"unknown move: {move.MoveId}");
                }

                // BattleCoreはPP0の技を渡されると例外を投げるため、ここで弾く。
                if (side.Active.CurrentPp[moveIndex] <= 0)
                {
                    throw new ReturnStatusException(StatusCode.FailedPrecondition, $"no PP left: {move.MoveId}");
                }

                return new PendingAction(PlayerAction.UseMove(moveIndex), move.MoveId);
            });

        public Task SwitchAsync(BattleSession session, int slot, int partySlot) =>
            SubmitActionAsync(session, slot, side =>
            {
                if (partySlot < 0 || partySlot >= side.Party.Count
                    || side.Party[partySlot].IsFainted
                    || partySlot == side.ActiveIndex)
                {
                    throw new ReturnStatusException(StatusCode.InvalidArgument, $"cannot switch to slot {partySlot}");
                }

                if (!side.CanSwitch)
                {
                    throw new ReturnStatusException(StatusCode.FailedPrecondition, "the active pachimon is bound and cannot switch");
                }

                return new PendingAction(PlayerAction.SwitchTo(partySlot), null);
            });

        public async Task ForfeitAsync(BattleSession session, int slot)
        {
            await session.Gate.WaitAsync();
            try
            {
                if (session.Phase == BattlePhase.Finished)
                {
                    return;
                }

                if (session.Participants[1 - slot] is null)
                {
                    throw new ReturnStatusException(StatusCode.FailedPrecondition, "opponent has not joined yet");
                }

                Finish(session, 1 - slot, BattleEndReason.Forfeit);
            }
            finally
            {
                session.Gate.Release();
            }
        }

        public async Task ReadyForTurnAsync(BattleSession session, int slot)
        {
            await session.Gate.WaitAsync();
            try
            {
                // 決着の直前に送られたもの等。何もしない。
                if (session.Phase != BattlePhase.InProgress)
                {
                    return;
                }

                session.Participants[slot]!.ReadyForTurn = true;
                if (session.TurnTimer is null && session.AllConnected
                    && session.Participants.All(p => p!.ReadyForTurn))
                {
                    StartTurnTimer(session);
                }
            }
            finally
            {
                session.Gate.Release();
            }
        }

        public async Task HandleDisconnectAsync(BattleSession session, int slot, Guid connectionId)
        {
            await session.Gate.WaitAsync();
            try
            {
                var participant = session.Participants[slot]!;
                if (session.Phase == BattlePhase.Finished || participant.ConnectionId != connectionId)
                {
                    return;
                }

                logger.LogInformation("Player disconnected. matchId={MatchId} playerId={PlayerId}", session.MatchId, participant.PlayerId);
                participant.ConnectionId = null;
                participant.Receiver = null;
                session.Participants[1 - slot]?.Receiver?.OnOpponentDisconnected();

                // 猶予中は両者とも行動を受け付けない(ターンを進めない)。
                CancelTurnTimers(session);
                StartAbsenceTimer(session, slot);
            }
            finally
            {
                session.Gate.Release();
            }
        }

        private async Task SubmitActionAsync(BattleSession session, int slot, Func<BattleSide, PendingAction> createAction)
        {
            await session.Gate.WaitAsync();
            try
            {
                if (session.Phase != BattlePhase.InProgress)
                {
                    throw new ReturnStatusException(StatusCode.FailedPrecondition, "battle is not in progress");
                }

                if (!session.AllConnected)
                {
                    throw new ReturnStatusException(StatusCode.FailedPrecondition, "waiting for opponent to reconnect");
                }

                if (!IsExpectedToAct(session, slot))
                {
                    throw new ReturnStatusException(StatusCode.FailedPrecondition, IsForcedSwitchTurn(session)
                        ? "opponent is choosing a pachimon to switch in"
                        : "the active pachimon must recharge");
                }

                var participant = session.Participants[slot]!;
                if (participant.Pending is not null)
                {
                    throw new ReturnStatusException(StatusCode.FailedPrecondition, "action already submitted for this turn");
                }

                participant.Pending = createAction(session.Core!.GetSide(ToSideId(slot)));

                if (Enumerable.Range(0, session.Participants.Length)
                    .Where(i => IsExpectedToAct(session, i))
                    .All(i => session.Participants[i]!.Pending is not null))
                {
                    ResolveTurn(session);
                }
            }
            finally
            {
                session.Gate.Release();
            }
        }

        private void StartBattle(BattleSession session)
        {
            var sides = session.Participants.Select(p => new BattleSide(
                p!.Loadouts!.Select(l => new PachimonState(l.Stats, l.Moves.Select(m => m.Data).ToList())).ToList())).ToArray();
            session.Core = new BattleState(sides[0], sides[1]);
            session.Phase = BattlePhase.InProgress;
            CancelTimer(session.SelectionTimer);
            session.SelectionTimer = null;

            foreach (var participant in session.Participants)
            {
                participant!.Revealed[0] = true;
            }

            logger.LogInformation("Battle started. matchId={MatchId}", session.MatchId);

            // Self/Opponentが受信者ごとに異なるため、全体ブロードキャストではなく個別に送る。
            for (int slot = 0; slot < session.Participants.Length; slot++)
            {
                session.Participants[slot]!.Receiver?.OnMatchStart(BuildStartPayload(session, slot));
            }

            if (session.AllConnected)
            {
                BeginTurn(session);
            }
        }

        // 強制交代ターン: 前のターンで瀕死になった側が交代先を選ぶ間、相手は待つ(行動を受け付けない)。
        private static bool IsForcedSwitchTurn(BattleSession session) =>
            session.Core!.Player1.RequiresForcedSwitch || session.Core.Player2.RequiresForcedSwitch;

        // 通常のターンは、反動で動けない側を待たない。
        private static bool IsExpectedToAct(BattleSession session, int slot)
        {
            var side = session.Core!.GetSide(ToSideId(slot));
            return IsForcedSwitchTurn(session) ? side.RequiresForcedSwitch : !side.Active.Volatile.MustRecharge;
        }

        private static string[] PlayersUnableToAct(BattleSession session) =>
            IsForcedSwitchTurn(session)
                ? []
                : PlayerIdsWhere(session, side => side.Active.Volatile.MustRecharge);

        private static string[] PlayersUnableToSwitch(BattleSession session) =>
            PlayerIdsWhere(session, side => !side.CanSwitch);

        private static string[] PlayerIdsWhere(BattleSession session, Func<BattleSide, bool> predicate) =>
            Enumerable.Range(0, session.Participants.Length)
                .Where(i => predicate(session.Core!.GetSide(ToSideId(i))))
                .Select(i => session.Participants[i]!.PlayerId)
                .ToArray();

        // 行動すべき側の行動が揃った、またはターンタイムアウトした時点で呼ぶ。未提出の側は非行動(null)として扱う。
        // 強制交代ターンの時間切れはここに来ない(StartTurnTimerで倒れた側の敗北にする)。
        private void ResolveTurn(BattleSession session)
        {
            CancelTurnTimers(session);

            var pending = session.Participants.Select(p => p!.Pending).ToArray();
            for (int slot = 0; slot < session.Participants.Length; slot++)
            {
                var participant = session.Participants[slot]!;
                // 行動すべき側の行動が揃うまでターンは解決しないため、未提出(null)はタイムアウトによる非行動を意味する。
                // 強制交代ターンで待っていた側は行動できないため、放置の回数に数えない。
                if (IsExpectedToAct(session, slot))
                {
                    participant.ConsecutiveIdleTurns = participant.Pending is null ? participant.ConsecutiveIdleTurns + 1 : 0;
                }

                participant.Pending = null;
            }

            var core = session.Core!;
            var result = BattleEngine.ProcessTurn(core, pending[0]?.Action, pending[1]?.Action, dataSource.TypeChart, random);

            var events = new List<IBattleEventPayload>();
            foreach (var log in result.Actions)
            {
                int actorSlot = ToSlot(log.Side);
                string? moveId = pending[actorSlot]?.MoveId;
                var records = new List<object>(log.Events.Count);
                foreach (var battleEvent in log.Events)
                {
                    var (sent, record) = ConvertEvent(session, battleEvent, moveId);
                    events.Add(sent);
                    records.Add(record);
                }

                session.TurnLog.Add(new BattleTurnRecord(
                    result.TurnNumber,
                    session.Participants[actorSlot]!.PlayerId,
                    new TurnActionData(log.Kind.ToString(), log.Kind == BattleActionKind.Move ? moveId : null, log.PartySlot),
                    new TurnResultData(records)));
            }

            var endOfTurn = new List<(BattleSideId Side, object Record)>();
            foreach (var battleEvent in result.EndOfTurnEvents)
            {
                var (sent, record) = ConvertEvent(session, battleEvent, moveId: null);
                events.Add(sent);
                endOfTurn.Add((AffectedSide(battleEvent), record));
            }

            // 送る順は起きた順のまま、記録だけを影響を受けた側ごとにまとめる。
            foreach (var group in endOfTurn.GroupBy(x => x.Side, x => x.Record))
            {
                session.TurnLog.Add(new BattleTurnRecord(
                    result.TurnNumber,
                    session.Participants[ToSlot(group.Key)]!.PlayerId,
                    new TurnActionData("EndOfTurn", null, null),
                    new TurnResultData(group.ToList())));
            }

            var payload = new TurnResultPayload(
                result.TurnNumber,
                result.PlayersRequiringForcedSwitch.Select(s => session.Participants[ToSlot(s)]!.PlayerId).ToArray(),
                events.ToArray(),
                PlayersUnableToAct(session),
                PlayersUnableToSwitch(session));
            Broadcast(session, r => r.OnTurnResult(payload));

            if (result.BattleEnd is { } end)
            {
                Finish(session, ToSlot(end.Winner), end.Reason);
                return;
            }

            // 放置: 連続で行動しなかったターンが上限に達した側の敗北。両者同時に達した場合は勝者なし。
            var idle = session.Participants.Select(p => p!.ConsecutiveIdleTurns >= timing.MaxConsecutiveIdleTurns).ToArray();
            if (idle[0] || idle[1])
            {
                logger.LogInformation("Player idled out. matchId={MatchId} idle={Idle}", session.MatchId, string.Join(",", idle));
                Finish(session, idle[0] && idle[1] ? null : (idle[0] ? 1 : 0), BattleEndReason.Forfeit);
                return;
            }

            BeginTurn(session);
        }

        // ターン終了時に起きることだけを扱う。
        private static BattleSideId AffectedSide(BattleEvent battleEvent) => battleEvent switch
        {
            HpChangedEvent e => e.Side,
            FaintedEvent e => e.Side,
            VolatileChangedEvent e => e.Side,
            _ => throw new InvalidOperationException($"unknown end of turn event: {battleEvent.GetType().Name}"),
        };

        // 起きたこと1つを、クライアントへ送る形と対戦の記録に残す形にする。
        // 記録は内部用なので、クライアントへ送らないダメージ量とHPの実数も入れる。
        private static (IBattleEventPayload Payload, object Record) ConvertEvent(
            BattleSession session, BattleEvent battleEvent, string? moveId)
        {
            string PlayerIdOf(BattleSideId side) => session.Participants[ToSlot(side)]!.PlayerId;
            int PercentOf(BattleSideId side, int index, int hp) =>
                HpPercent(hp, session.Core!.GetSide(side).Party[index].Stats.Hp);

            switch (battleEvent)
            {
                case MoveUsedEvent e:
                    return (new MoveUsedPayload(PlayerIdOf(e.Side), moveId!, e.PpCost),
                        new { type = "MoveUsed", playerId = PlayerIdOf(e.Side), moveId, ppCost = e.PpCost });
                case MoveMissedEvent e:
                    return (new MoveMissedPayload(PlayerIdOf(e.Side)),
                        new { type = "MoveMissed", playerId = PlayerIdOf(e.Side) });
                case NoEffectEvent e:
                    return (new NoEffectPayload(PlayerIdOf(e.TargetSide), e.TargetIndex),
                        new { type = "NoEffect", targetPlayerId = PlayerIdOf(e.TargetSide), partyIndex = e.TargetIndex });
                case MoveDamagedEvent e:
                    return (new MoveDamagedPayload(
                            PlayerIdOf(e.TargetSide), e.TargetIndex, PercentOf(e.TargetSide, e.TargetIndex, e.RemainingHp),
                            e.Critical, e.Effectiveness),
                        new
                        {
                            type = "MoveDamaged",
                            targetPlayerId = PlayerIdOf(e.TargetSide),
                            partyIndex = e.TargetIndex,
                            damage = e.Damage,
                            remainingHp = e.RemainingHp,
                            critical = e.Critical,
                            effectiveness = e.Effectiveness.ToString(),
                        });
                case FaintedEvent e:
                    return (new FaintedPayload(PlayerIdOf(e.Side), e.PartyIndex),
                        new { type = "Fainted", playerId = PlayerIdOf(e.Side), partyIndex = e.PartyIndex });
                case SwitchedInEvent e:
                {
                    var participant = session.Participants[ToSlot(e.Side)]!;
                    int? revealedPachimonId = null;
                    if (!participant.Revealed[e.PartyIndex])
                    {
                        participant.Revealed[e.PartyIndex] = true;
                        revealedPachimonId = participant.Loadouts![e.PartyIndex].PachimonId;
                    }

                    return (new SwitchedInPayload(
                            participant.PlayerId, e.PartyIndex, PercentOf(e.Side, e.PartyIndex, e.RemainingHp), revealedPachimonId),
                        new { type = "SwitchedIn", playerId = participant.PlayerId, partyIndex = e.PartyIndex, remainingHp = e.RemainingHp });
                }
                case CouldNotActEvent e:
                    return (new CouldNotActPayload(PlayerIdOf(e.Side)),
                        new { type = "CouldNotAct", playerId = PlayerIdOf(e.Side) });
                case StatChangedEvent e:
                    return (new StatChangedPayload(
                            PlayerIdOf(e.Side), e.PartyIndex, e.Stat, e.Requested, e.Applied, e.Stage),
                        new
                        {
                            type = "StatChanged",
                            playerId = PlayerIdOf(e.Side),
                            partyIndex = e.PartyIndex,
                            stat = e.Stat.ToString(),
                            requested = e.Requested,
                            applied = e.Applied,
                            stage = e.Stage,
                        });
                case StatsResetEvent e:
                    return (new StatsResetPayload(PlayerIdOf(e.Side)),
                        new { type = "StatsReset", playerId = PlayerIdOf(e.Side) });
                case StatusInflictedEvent e:
                    return (new StatusInflictedPayload(PlayerIdOf(e.Side), e.PartyIndex, e.Status),
                        new { type = "StatusInflicted", playerId = PlayerIdOf(e.Side), partyIndex = e.PartyIndex, status = e.Status.ToString() });
                case StatusCuredEvent e:
                    return (new StatusCuredPayload(PlayerIdOf(e.Side), e.PartyIndex, e.Status),
                        new { type = "StatusCured", playerId = PlayerIdOf(e.Side), partyIndex = e.PartyIndex, status = e.Status.ToString() });
                case VolatileChangedEvent e:
                    return (new VolatileChangedPayload(PlayerIdOf(e.Side), e.Condition, e.Phase),
                        new { type = "VolatileChanged", playerId = PlayerIdOf(e.Side), condition = e.Condition.ToString(), phase = e.Phase.ToString() });
                case ActionPreventedEvent e:
                    return (new ActionPreventedPayload(PlayerIdOf(e.Side), e.Reason),
                        new { type = "ActionPrevented", playerId = PlayerIdOf(e.Side), reason = e.Reason.ToString() });
                case HpChangedEvent e:
                    return (new HpChangedPayload(
                            PlayerIdOf(e.Side), e.PartyIndex, PercentOf(e.Side, e.PartyIndex, e.RemainingHp), e.Cause),
                        new
                        {
                            type = "HpChanged",
                            playerId = PlayerIdOf(e.Side),
                            partyIndex = e.PartyIndex,
                            amount = e.Amount,
                            remainingHp = e.RemainingHp,
                            cause = e.Cause.ToString(),
                        });
                case MoveFailedEvent e:
                    return (new MoveFailedPayload(PlayerIdOf(e.Side)),
                        new { type = "MoveFailed", playerId = PlayerIdOf(e.Side) });
                case ProtectionEvent e:
                    return (new ProtectionPayload(PlayerIdOf(e.Side), e.Blocked),
                        new { type = "Protection", playerId = PlayerIdOf(e.Side), blocked = e.Blocked });
                case MultiHitEvent e:
                    return (new MultiHitPayload(PlayerIdOf(e.TargetSide), e.Count),
                        new { type = "MultiHit", targetPlayerId = PlayerIdOf(e.TargetSide), count = e.Count });
                default:
                    throw new InvalidOperationException($"unknown battle event: {battleEvent.GetType().Name}");
            }
        }

        // winnerSlotがnullの場合は勝者なし(両者とも未選出・両者とも放置・開始前に両者不在)。
        // OnBattleEnd・結果報告ともWinnerId=""で送り、Rust側はbattle_matchesをabortedにする。
        private void Finish(BattleSession session, int? winnerSlot, BattleEndReason reason)
        {
            session.Phase = BattlePhase.Finished;
            CancelTimer(session.SelectionTimer);
            session.SelectionTimer = null;
            CancelTurnTimers(session);
            for (int i = 0; i < session.AbsenceTimers.Length; i++)
            {
                CancelTimer(session.AbsenceTimers[i]);
                session.AbsenceTimers[i] = null;
            }

            ScheduleRemoval(session);

            string winnerId = winnerSlot is { } winner ? session.Participants[winner]!.PlayerId : NoWinnerId;
            logger.LogInformation("Battle finished. matchId={MatchId} winnerId={WinnerId} reason={Reason}", session.MatchId, winnerId, reason);
            var endPayload = new BattleEndPayload(winnerId, reason);
            Broadcast(session, r => r.OnBattleEnd(endPayload));

            var request = new BattleResultRequest(
                session.MatchId,
                winnerId,
                session.Participants[0]?.PlayerId ?? "",
                session.Participants[1]?.PlayerId ?? "",
                session.Participants[0]?.SelectedIds ?? [],
                session.Participants[1]?.SelectedIds ?? [],
                session.TurnLog.ToList());

            // ReportAsyncは内部で例外を握りつぶしてログに残すため、完了を待たずにGateを解放してよい。
            _ = reporter.ReportAsync(request);
        }

        // 両者の参加が揃った時点で呼ぶ。選出の制限時間を張り、両者にそれぞれの選出画面の内容を送る。
        private void StartSelection(BattleSession session)
        {
            session.Phase = BattlePhase.Selecting;
            session.SelectionDeadline = DateTimeOffset.UtcNow + timing.SelectionTimeLimit;
            StartSelectionTimer(session);

            // SelfParty/OpponentPartyPachimonIdsが受信者ごとに異なるため、個別に送る。
            for (int slot = 0; slot < session.Participants.Length; slot++)
            {
                session.Participants[slot]!.Receiver?.OnSelectionStart(BuildSelectionStartPayload(session, slot));
            }
        }

        private SelectionStartPayload BuildSelectionStartPayload(BattleSession session, int selfSlot)
        {
            var self = session.Participants[selfSlot]!;
            var opponent = session.Participants[1 - selfSlot]!;
            var remaining = session.SelectionDeadline - DateTimeOffset.UtcNow;
            return new SelectionStartPayload(
                self.Party.ToArray(),
                opponent.Party.Select(p => p.PachimonId).ToArray(),
                MaxSelectionCount,
                Math.Max(0, (int)Math.Ceiling(remaining.TotalSeconds)),
                self.SelectedIds is not null);
        }

        private void StartSelectionTimer(BattleSession session)
        {
            var cts = new CancellationTokenSource();
            session.SelectionTimer = cts;
            _ = RunTimerAsync(timing.SelectionTimeLimit, cts.Token, async () =>
            {
                await session.Gate.WaitAsync();
                try
                {
                    if (cts.IsCancellationRequested || session.Phase != BattlePhase.Selecting)
                    {
                        return;
                    }

                    // 選出しなかった側の敗北。両者とも未選出なら勝者なし。
                    var unselected = session.Participants.Select(p => p!.SelectedIds is null).ToArray();
                    logger.LogInformation("Selection timed out. matchId={MatchId}", session.MatchId);
                    Finish(session, unselected[0] && unselected[1] ? null : (unselected[0] ? 1 : 0), BattleEndReason.Forfeit);
                }
                finally
                {
                    session.Gate.Release();
                }
            });
        }

        // 新しいターン。両者の準備(ReadyForTurnAsync)を待ってから制限時間を数え始める。
        private void BeginTurn(BattleSession session)
        {
            foreach (var participant in session.Participants)
            {
                participant!.ReadyForTurn = false;
            }

            StartReadyWait(session);
        }

        // 準備待ちの上限を張る。行動は準備待ちの間も受け付け、両者の行動がそろえば数え始める前でも解決する。
        private void StartReadyWait(BattleSession session)
        {
            CancelTurnTimers(session);
            var cts = new CancellationTokenSource();
            session.ReadyTimer = cts;
            _ = RunTimerAsync(timing.TurnReadyTimeout, cts.Token, async () =>
            {
                await session.Gate.WaitAsync();
                try
                {
                    if (cts.IsCancellationRequested || session.Phase != BattlePhase.InProgress
                        || session.TurnTimer is not null || !session.AllConnected)
                    {
                        return;
                    }

                    logger.LogInformation("Turn ready timed out. matchId={MatchId}", session.MatchId);
                    StartTurnTimer(session);
                }
                finally
                {
                    session.Gate.Release();
                }
            });
        }

        // Gateを取った状態で呼ぶ。
        private void StartTurnTimer(BattleSession session)
        {
            // 両者とも動けないターンは、入力を待つと止まるため、すぐに解決する。
            if (!Enumerable.Range(0, session.Participants.Length).Any(i => IsExpectedToAct(session, i)))
            {
                ResolveTurn(session);
                return;
            }

            CancelTurnTimers(session);
            var cts = new CancellationTokenSource();
            session.TurnTimer = cts;
            int timeLimitSeconds = (int)Math.Ceiling(timing.TurnTimeLimit.TotalSeconds);
            Broadcast(session, r => r.OnTurnStart(timeLimitSeconds));
            _ = RunTimerAsync(timing.TurnTimeLimit, cts.Token, async () =>
            {
                await session.Gate.WaitAsync();
                try
                {
                    // Gate待ちの間に行動が揃った・切断された等でキャンセル済みなら何もしない。
                    if (cts.IsCancellationRequested || session.Phase != BattlePhase.InProgress)
                    {
                        return;
                    }

                    if (IsForcedSwitchTurn(session))
                    {
                        // 交代しなかった側の敗北(待っている相手の番が来ないため、スキップにはしない)。
                        var notSwitched = Enumerable.Range(0, session.Participants.Length)
                            .Select(i => IsExpectedToAct(session, i) && session.Participants[i]!.Pending is null)
                            .ToArray();
                        logger.LogInformation("Forced switch timed out. matchId={MatchId}", session.MatchId);
                        Finish(session, notSwitched[0] && notSwitched[1] ? null : (notSwitched[0] ? 1 : 0), BattleEndReason.Forfeit);
                        return;
                    }

                    logger.LogInformation("Turn timed out. matchId={MatchId}", session.MatchId);
                    ResolveTurn(session);
                }
                finally
                {
                    session.Gate.Release();
                }
            });
        }

        private void StartAbsenceTimer(BattleSession session, int slot)
        {
            CancelTimer(session.AbsenceTimers[slot]);
            var cts = new CancellationTokenSource();
            session.AbsenceTimers[slot] = cts;

            _ = RunTimerAsync(timing.ReconnectGracePeriod, cts.Token, async () =>
            {
                await session.Gate.WaitAsync();
                try
                {
                    if (cts.IsCancellationRequested || session.Phase == BattlePhase.Finished)
                    {
                        return;
                    }

                    var absent = session.Participants[slot];
                    if (absent?.IsConnected == true)
                    {
                        return;
                    }

                    // 対戦開始前に両者とも不在になった場合は勝者を決められない。
                    var other = session.Participants[1 - slot];
                    bool noWinner = other is null || (session.Phase != BattlePhase.InProgress && !other.IsConnected);
                    Finish(session, noWinner ? null : 1 - slot, BattleEndReason.DisconnectTimeout);
                }
                finally
                {
                    session.Gate.Release();
                }
            });
        }

        private void ScheduleRemoval(BattleSession session)
        {
            _ = RunTimerAsync(timing.FinishedSessionRetention, CancellationToken.None, () =>
            {
                sessions.TryRemove(new KeyValuePair<string, BattleSession>(session.MatchId, session));
                return Task.CompletedTask;
            });
        }

        private async Task RunTimerAsync(TimeSpan delay, CancellationToken cancellationToken, Func<Task> onElapsed)
        {
            try
            {
                await Task.Delay(delay, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                await onElapsed();
            }
            catch (Exception e)
            {
                logger.LogError(e, "Battle timer callback failed");
            }
        }

        // 相手が見つからなかったプレイヤーの相手として、ボットをslotに参加させる。ボットは切断しないので、
        // 送り先(Receiver)を入れたまま外さず、常に接続中として扱う。
        private void AddBot(BattleSession session, int slot, string playerId, IReadOnlyList<PartyPachimon> party)
        {
            var bot = new BattleBotPlayer(this, session, slot, dataSource, timing, logger);
            session.Participants[slot] = new BattleParticipant(playerId, party) { Receiver = bot };
            _ = bot.RunAsync();
            logger.LogInformation("Bot joined. matchId={MatchId} playerId={PlayerId} slot={Slot}", session.MatchId, playerId, slot);
        }

        // 接続中の参加者全員への送信。
        private static void Broadcast(BattleSession session, Action<IBattleHubReceiver> send)
        {
            foreach (var participant in session.Participants)
            {
                if (participant?.Receiver is { } receiver)
                {
                    send(receiver);
                }
            }
        }

        private static void CancelTimer(CancellationTokenSource? timer) => timer?.Cancel();

        private static void CancelTurnTimers(BattleSession session)
        {
            CancelTimer(session.ReadyTimer);
            session.ReadyTimer = null;
            CancelTimer(session.TurnTimer);
            session.TurnTimer = null;
        }

        private BattleStartPayload BuildStartPayload(BattleSession session, int selfSlot)
        {
            var core = session.Core!;
            var self = session.Participants[selfSlot]!;
            var selfSide = core.GetSide(ToSideId(selfSlot));
            var opponent = session.Participants[1 - selfSlot]!;
            // 強制交代を求められた側は、交代を送ってもターンが解決するまでRequiresForcedSwitchのまま。
            // 送信済みかどうかはActionSubmittedで分かる。
            var playersRequiringForcedSwitch = Enumerable.Range(0, session.Participants.Length)
                .Where(i => core.GetSide(ToSideId(i)).RequiresForcedSwitch)
                .Select(i => session.Participants[i]!.PlayerId)
                .ToArray();
            return new BattleStartPayload(
                BuildSnapshot(self, selfSide, revealAll: true),
                BuildSnapshot(opponent, core.GetSide(ToSideId(1 - selfSlot)), revealAll: false),
                (int)Math.Ceiling(timing.TurnTimeLimit.TotalSeconds),
                BuildSelfMoves(self, selfSide),
                playersRequiringForcedSwitch,
                ActionSubmitted: self.Pending is not null,
                OpponentDisconnected: !opponent.IsConnected,
                PlayersUnableToAct(session),
                PlayersUnableToSwitch(session));
        }

        // 自分側の選出各枠の技と残りPP。クライアントはこれを表示・送信する(手元の所持データは使わない)。
        private static PachimonMoveSet[] BuildSelfMoves(BattleParticipant participant, BattleSide side)
        {
            var moveSets = new PachimonMoveSet[side.Party.Count];
            for (int i = 0; i < moveSets.Length; i++)
            {
                var loadoutMoves = participant.Loadouts![i].Moves;
                var moves = new MoveState[loadoutMoves.Count];
                for (int m = 0; m < moves.Length; m++)
                {
                    moves[m] = new MoveState(loadoutMoves[m].MoveId, side.Party[i].CurrentPp[m], loadoutMoves[m].Data.MaxPp);
                }

                moveSets[i] = new PachimonMoveSet(moves);
            }

            return moveSets;
        }

        private static ParticipantSnapshot BuildSnapshot(BattleParticipant participant, BattleSide side, bool revealAll)
        {
            var slots = new PachimonSlot[side.Party.Count];
            for (int i = 0; i < slots.Length; i++)
            {
                bool revealed = revealAll || participant.Revealed[i];
                slots[i] = new PachimonSlot(revealed, revealed ? ToPachimonBattleState(participant, side, i) : null);
            }

            var active = side.Active.Volatile;
            var volatiles = new List<VolatileCondition>();
            if (active.ConfusionLeft is not null)
            {
                volatiles.Add(VolatileCondition.Confusion);
            }

            if (active.Seeded)
            {
                volatiles.Add(VolatileCondition.LeechSeed);
            }

            if (active.BindLeft is not null)
            {
                volatiles.Add(VolatileCondition.Bind);
            }

            return new ParticipantSnapshot(
                participant.PlayerId, slots, side.ActiveIndex,
                Enum.GetValues<BattleStat>().Select(stat => active.Stages[stat]).ToArray(),
                volatiles.ToArray());
        }

        private static PachimonBattleState ToPachimonBattleState(BattleParticipant participant, BattleSide side, int index)
        {
            var state = side.Party[index];
            return new PachimonBattleState(
                participant.SelectedIds![index],
                participant.Loadouts![index].PachimonId,
                HpPercent(state.CurrentHp, state.Stats.Hp),
                state.IsFainted,
                state.Status);
        }

        // 0〜100の整数に丸める。生存しているのに0%と表示されないよう、HPが残っていれば最低1にする。
        private static int HpPercent(int currentHp, int maxHp)
        {
            if (currentHp <= 0)
            {
                return 0;
            }

            return Math.Clamp((int)Math.Round(currentHp * 100.0 / maxHp), 1, 100);
        }

        private static BattleSideId ToSideId(int slot) => slot == 0 ? BattleSideId.Player1 : BattleSideId.Player2;

        private static int ToSlot(BattleSideId side) => side == BattleSideId.Player1 ? 0 : 1;
    }
}
