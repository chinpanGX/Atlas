using System.Threading.Channels;
using Atlas.BattleContracts;
using Atlas.BattleCore;
using Grpc.Core;
using MagicOnion;

namespace Atlas.BattleServer.Battle
{
    // マッチングで相手が見つからなかったプレイヤーの対戦相手。人の接続の代わりに参加者の送り先(Receiver)になり、
    // BattleHubと同じようにBattleCoordinatorのメソッドで選出・行動する(検証・制限時間も人と同じに通る)。
    // 判断には人のクライアントと同じ通知の内容だけを使い、サーバーの盤面(HPの実数・相手の未公開の個体)は見ない。
    // 選出はパーティからランダム、技はBotMoveSelectorが決め、強制交代は生存している先頭の控え。
    // 相手の能力は、通知で分かる種族から見積もる。
    //
    // すぐに送るとボットだと気付かれやすいため、人と同じように間を置いて送る。技・交代は、人が選び始めた時点
    // (両者の準備がそろって制限時間を数え始めた、OnTurnStart)から間を置く。相手の再接続の後もOnTurnStartが届くので、
    // 相手の切断中に送って弾かれた行動はそこで送り直す。
    //
    // 通知はBattleCoordinatorがsession.Gateを取ったまま呼ぶ。行動のメソッドもGateを取るため、通知の中では
    // 行動せず、Channelに積んでRunAsyncのループで1つずつ処理する。
    public sealed class BattleBotPlayer(
        BattleCoordinator coordinator,
        BattleSession session,
        int slot,
        IParticipantDataSource dataSource,
        BattleTimingOptions timing,
        ILogger logger) : IBattleHubReceiver
    {
        private sealed record TurnStarted;

        private readonly Channel<object> events = Channel.CreateUnbounded<object>();

        private readonly BotMoveSelector selector = new(new SystemRandomSource(Random.Shared), dataSource.TypeChart);

        private readonly SideMemory self = new();
        private readonly SideMemory opponent = new();
        private string[][] moveIds = [];
        private int[][] currentPp = [];
        private int turnsOnField;
        private int protectChain;

        // 次に解決されるターンが強制交代のターンか。場に出たターン数とまもるの回数は、このターンには数えない。
        private bool forcedSwitchTurn;

        // このターンに、まだ行動を受け付けてもらっていないか。
        private bool actionPending;
        private bool forcedSwitch;

        // 決着(OnBattleEnd)を受けたら終わる。
        public async Task RunAsync()
        {
            try
            {
                await foreach (var e in events.Reader.ReadAllAsync())
                {
                    switch (e)
                    {
                        case SelectionStartPayload selection when !selection.SelectionSubmitted:
                            await SelectAsync(selection);
                            break;
                        case BattleStartPayload start:
                            HandleStart(start);
                            // 演出が無いので、すぐに準備を送る(送らないと、相手は準備待ちの上限まで待たされる)。
                            await coordinator.ReadyForTurnAsync(session, slot);
                            actionPending = !start.PlayersUnableToAct.Contains(self.PlayerId);
                            forcedSwitch = false;
                            break;
                        case TurnResultPayload turn:
                            HandleTurn(turn);
                            await coordinator.ReadyForTurnAsync(session, slot);
                            // 相手の強制交代ターンは、相手が交代するまで何も送れない(次のターン結果を待つ)。
                            forcedSwitch = turn.PlayersRequiringForcedSwitch.Contains(self.PlayerId);
                            actionPending = forcedSwitch
                                || (turn.PlayersRequiringForcedSwitch.Length == 0 && !turn.PlayersUnableToAct.Contains(self.PlayerId));
                            break;
                        case TurnStarted:
                            await ActAsync();
                            break;
                        case BattleEndPayload:
                            return;
                    }
                }
            }
            catch (Exception e)
            {
                // 行動しなくなっても、制限時間で対戦は終わる。
                logger.LogError(e, "Bot stopped. matchId={MatchId}", session.MatchId);
            }
        }

        private async Task SelectAsync(SelectionStartPayload selection)
        {
            var selected = selection.SelfParty
                .OrderBy(_ => Random.Shared.Next())
                .Take(selection.MaxSelectionCount)
                .Select(p => p.PlayerPachimonId)
                .ToArray();
            await Task.Delay(RandomDelay(timing.BotSelectionDelayMin, timing.BotSelectionDelayMax));
            try
            {
                await coordinator.SubmitSelectionAsync(session, slot, selected);
            }
            catch (ReturnStatusException e) when (e.StatusCode == StatusCode.FailedPrecondition)
            {
                // 間を置いている間に決着した場合(相手の降参等)。直後にOnBattleEndが届く。
            }
        }

        private void HandleStart(BattleStartPayload start)
        {
            self.Load(start.Self);
            opponent.Load(start.Opponent);
            moveIds = start.SelfMoves.Select(set => set.Moves.Select(m => m.MoveId).ToArray()).ToArray();
            currentPp = start.SelfMoves.Select(set => set.Moves.Select(m => m.CurrentPp).ToArray()).ToArray();
            turnsOnField = 0;
            protectChain = 0;
            forcedSwitchTurn = start.PlayersRequiringForcedSwitch.Length > 0;
        }

        private void HandleTurn(TurnResultPayload turn)
        {
            bool protectedThisTurn = false;
            foreach (var battleEvent in turn.Events)
            {
                switch (battleEvent)
                {
                    case SwitchedInPayload e:
                        var side = SideOf(e.PlayerId);
                        side.ActiveIndex = e.PartyIndex;
                        side.ResetVolatile();
                        side.HpPercent[e.PartyIndex] = e.HpPercent;
                        if (e.RevealedPachimonId is { } revealed)
                        {
                            side.PachimonIds[e.PartyIndex] = revealed;
                        }

                        if (side == self)
                        {
                            // 通常のターンに出たときは、ターンの終わりの加算で0になる。
                            turnsOnField = forcedSwitchTurn ? 0 : -1;
                            protectChain = 0;
                        }

                        break;
                    case MoveUsedPayload e when e.PlayerId == self.PlayerId:
                        int moveIndex = Array.IndexOf(moveIds[self.ActiveIndex], e.MoveId);
                        if (moveIndex >= 0)
                        {
                            currentPp[self.ActiveIndex][moveIndex] -= e.PpCost;
                        }

                        break;
                    case MoveDamagedPayload e:
                        SideOf(e.PlayerId).HpPercent[e.PartyIndex] = e.HpPercent;
                        break;
                    case HpChangedPayload e:
                        SideOf(e.PlayerId).HpPercent[e.PartyIndex] = e.HpPercent;
                        break;
                    case FaintedPayload e:
                        SideOf(e.PlayerId).HpPercent[e.PartyIndex] = 0;
                        SideOf(e.PlayerId).ResetVolatile();
                        break;
                    case StatChangedPayload e:
                        SideOf(e.PlayerId).Stages[(int)e.Stat] = e.Stage;
                        break;
                    case StatsResetPayload e:
                        Array.Clear(SideOf(e.PlayerId).Stages);
                        break;
                    case StatusInflictedPayload e:
                        SideOf(e.PlayerId).Status[e.PartyIndex] = e.Status;
                        break;
                    case StatusCuredPayload e:
                        SideOf(e.PlayerId).Status[e.PartyIndex] = StatusCondition.None;
                        break;
                    case VolatileChangedPayload e when e.Phase == VolatilePhase.Ended:
                        SideOf(e.PlayerId).Volatiles.Remove(e.Condition);
                        break;
                    case VolatileChangedPayload e:
                        SideOf(e.PlayerId).Volatiles.Add(e.Condition);
                        break;
                    case ProtectionPayload { Blocked: false } e when e.PlayerId == self.PlayerId:
                        protectedThisTurn = true;
                        break;
                }
            }

            if (!forcedSwitchTurn)
            {
                turnsOnField++;
                protectChain = protectedThisTurn ? protectChain + 1 : 0;
            }

            forcedSwitchTurn = turn.PlayersRequiringForcedSwitch.Length > 0;
        }

        private SideMemory SideOf(string playerId) => playerId == self.PlayerId ? self : opponent;

        private int SelectMove()
        {
            // 自分の能力と技だけを読む。相手の分は、通知で覚えたものと種族値から作る。
            var loadouts = session.Participants[slot]!.Loadouts!;
            var party = loadouts
                .Select((loadout, i) => new BotPartyMember(
                    loadout.Stats, loadout.Moves.Select(m => m.Data).ToArray(), currentPp[i],
                    self.HpPercent[i], self.Status[i]))
                .ToArray();
            int target = opponent.ActiveIndex;
            return selector.Select(new BotMoveInput(
                party, self.ActiveIndex, self.Stages, self.Volatiles, turnsOnField, protectChain,
                dataSource.GetSpeciesStats(opponent.PachimonIds[target]), opponent.HpPercent[target],
                opponent.Status[target], opponent.Stages, opponent.Volatiles));
        }

        private async Task ActAsync()
        {
            if (!actionPending)
            {
                return;
            }

            await Task.Delay(RandomDelay(timing.BotActionDelayMin, timing.BotActionDelayMax));
            try
            {
                if (forcedSwitch)
                {
                    int next = Enumerable.Range(0, moveIds.Length)
                        .First(i => self.HpPercent[i] > 0 && i != self.ActiveIndex);
                    await coordinator.SwitchAsync(session, slot, next);
                }
                else
                {
                    int moveIndex = SelectMove();
                    var moveId = moveIndex < 0 ? BattleMoveIds.Struggle : moveIds[self.ActiveIndex][moveIndex];
                    await coordinator.SubmitMoveAsync(session, slot, new MoveRequest(moveId));
                }

                actionPending = false;
            }
            catch (ReturnStatusException e) when (e.StatusCode == StatusCode.FailedPrecondition)
            {
                // 間を置いている間に相手が切断した(戻ったら届くOnTurnStartで送り直す)、または決着した場合。
            }
        }

        // 片側について通知で分かったこと。添字は選出枠。相手の未公開の枠は0のまま。
        private sealed class SideMemory
        {
            public string PlayerId { get; private set; } = "";
            public int ActiveIndex { get; set; }
            public int[] PachimonIds { get; private set; } = [];
            public int[] HpPercent { get; private set; } = [];
            public StatusCondition[] Status { get; private set; } = [];
            public int[] Stages { get; private set; } = [];
            public HashSet<VolatileCondition> Volatiles { get; private set; } = [];

            public void Load(ParticipantSnapshot snapshot)
            {
                PlayerId = snapshot.PlayerId;
                ActiveIndex = snapshot.ActivePachimonIndex;
                PachimonIds = snapshot.SelectedPachimon.Select(s => s.State?.PachimonId ?? 0).ToArray();
                HpPercent = snapshot.SelectedPachimon.Select(s => s.State?.HpPercent ?? 0).ToArray();
                Status = snapshot.SelectedPachimon.Select(s => s.State?.Status ?? StatusCondition.None).ToArray();
                Stages = [.. snapshot.StatStages];
                Volatiles = [.. snapshot.Volatiles];
            }

            public void ResetVolatile()
            {
                Array.Clear(Stages);
                Volatiles.Clear();
            }
        }

        private static TimeSpan RandomDelay(TimeSpan min, TimeSpan max) =>
            min + (max - min) * Random.Shared.NextDouble();

        void IBattleHubReceiver.OnSelectionStart(SelectionStartPayload payload) => events.Writer.TryWrite(payload);
        void IBattleHubReceiver.OnMatchStart(BattleStartPayload payload) => events.Writer.TryWrite(payload);
        void IBattleHubReceiver.OnTurnResult(TurnResultPayload payload) => events.Writer.TryWrite(payload);
        void IBattleHubReceiver.OnBattleEnd(BattleEndPayload payload) => events.Writer.TryWrite(payload);
        void IBattleHubReceiver.OnTurnStart(int timeLimitSeconds) => events.Writer.TryWrite(new TurnStarted());
        void IBattleHubReceiver.OnOpponentDisconnected() { }
        void IBattleHubReceiver.OnOpponentReconnected() { }
    }
}
