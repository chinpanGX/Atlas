using System.Threading.Channels;
using Atlas.BattleContracts;
using Grpc.Core;
using Grpc.Net.Client;
using MagicOnion.Client;

namespace Atlas.BattleBot
{
    // BattleServerに接続して1対戦を最後まで行う。選出はパーティからランダム、技は使えるもの(PPが残っているもの)から
    // ランダム(無ければわるあがき)、強制交代(瀕死)の時は生存している先頭の控えに交代する(ClientのMockBattleConnectionの簡易AIと同じ方針)。
    //
    // 受信(IBattleHubReceiver)はMagicOnionの受信処理から呼ばれるため、その中でHubを呼ばず、
    // イベントをChannelに積んでRunAsyncのループで1つずつ処理する。
    public sealed class BotBattle : IBattleHubReceiver
    {
        private readonly Channel<object> events = Channel.CreateUnbounded<object>();
        private readonly string name;
        private readonly Random random = new();

        private IBattleHub hub = null!;
        private string selfId = "";
        private int activeIndex;
        private bool[] fainted = [];
        private string[][] moveIds = [];
        private int[][] currentPp = [];

        public BotBattle(string name)
        {
            this.name = name;
        }

        // 勝者のPlayerIdを返す。
        public async Task<string> RunAsync(string battleServerUrl, string battleToken, string matchId)
        {
            using var channel = GrpcChannel.ForAddress(battleServerUrl);
            hub = await StreamingHubClient.ConnectAsync<IBattleHub, IBattleHubReceiver>(channel, this);
            try
            {
                var join = await hub.JoinAsync(battleToken, matchId);
                if (join.Status != JoinResultStatus.Success)
                {
                    throw new InvalidOperationException($"JoinAsync failed: {join.Status}");
                }

                await foreach (var e in events.Reader.ReadAllAsync())
                {
                    switch (e)
                    {
                        case SelectionStartPayload selection when !selection.SelectionSubmitted:
                            await SelectAsync(selection);
                            break;
                        case BattleStartPayload start:
                            HandleStart(start);
                            await ReadyAsync();
                            if (!start.PlayersUnableToAct.Contains(selfId))
                            {
                                await ActAsync(forcedSwitch: false);
                            }

                            break;
                        case TurnResultPayload turn:
                            HandleTurn(turn);
                            // 演出が無いので、すぐに準備を送る(送らないと、相手の準備がそろっても上限まで待たされる)。
                            await ReadyAsync();
                            // 相手の強制交代ターンは、相手が交代するまで何も送れない(次のターン結果を待つ)。
                            bool forced = turn.PlayersRequiringForcedSwitch.Contains(selfId);
                            if (forced
                                || (turn.PlayersRequiringForcedSwitch.Length == 0 && !turn.PlayersUnableToAct.Contains(selfId)))
                            {
                                await ActAsync(forced);
                            }

                            break;
                        case BattleEndPayload end:
                            Log($"決着: {(end.WinnerId == selfId ? "勝ち" : "負け")} ({end.Reason})");
                            return end.WinnerId;
                    }
                }

                throw new InvalidOperationException("決着前に切断されました。");
            }
            finally
            {
                await hub.DisposeAsync();
            }
        }

        private async Task SelectAsync(SelectionStartPayload selection)
        {
            var selected = selection.SelfParty
                .OrderBy(_ => random.Next())
                .Take(selection.MaxSelectionCount)
                .Select(p => p.PlayerPachimonId)
                .ToArray();
            Log($"選出: {string.Join(",", selected)} (相手のパーティ: {string.Join(",", selection.OpponentPartyPachimonIds)})");
            await hub.SubmitSelectionAsync(selected);
        }

        private void HandleStart(BattleStartPayload start)
        {
            selfId = start.Self.PlayerId;
            activeIndex = start.Self.ActivePachimonIndex;
            fainted = start.Self.SelectedPachimon.Select(s => s.State!.IsFainted).ToArray();
            moveIds = start.SelfMoves.Select(set => set.Moves.Select(m => m.MoveId).ToArray()).ToArray();
            currentPp = start.SelfMoves.Select(set => set.Moves.Select(m => m.CurrentPp).ToArray()).ToArray();
            Log($"対戦開始 vs {start.Opponent.PlayerId} (技: {string.Join(",", moveIds[activeIndex])})");
        }

        private void HandleTurn(TurnResultPayload turn)
        {
            foreach (var battleEvent in turn.Events)
            {
                switch (battleEvent)
                {
                    case SwitchedInPayload switchedIn when switchedIn.PlayerId == selfId:
                        activeIndex = switchedIn.PartyIndex;
                        break;
                    case MoveUsedPayload used when used.PlayerId == selfId:
                        int moveIndex = Array.IndexOf(moveIds[activeIndex], used.MoveId);
                        if (moveIndex >= 0)
                        {
                            currentPp[activeIndex][moveIndex] -= used.PpCost;
                        }

                        break;
                    case FaintedPayload down when down.PlayerId == selfId:
                        fainted[down.PartyIndex] = true;
                        break;
                }
            }

            Log($"ターン{turn.TurnNumber}: {string.Join(" / ", turn.Events.Select(e => e.ToString()))}");
        }

        private async Task ActAsync(bool forcedSwitch)
        {
            try
            {
                if (forcedSwitch)
                {
                    var next = Enumerable.Range(0, fainted.Length).First(i => !fainted[i] && i != activeIndex);
                    await hub.SwitchAsync(next);
                    return;
                }

                var usable = Enumerable.Range(0, moveIds[activeIndex].Length).Where(i => currentPp[activeIndex][i] > 0).ToList();
                var moveId = usable.Count == 0
                    ? BattleMoveIds.Struggle
                    : moveIds[activeIndex][usable[random.Next(usable.Count)]];
                await hub.SubmitMoveAsync(new MoveRequest(moveId));
            }
            catch (RpcException e) when (e.StatusCode == StatusCode.FailedPrecondition)
            {
                // 最終ターンの結果の直後(決着を受信する前)に行動を送った場合。直後にOnBattleEndが届く。
            }
        }

        private async Task ReadyAsync()
        {
            try
            {
                await hub.ReadyForTurnAsync();
            }
            catch (RpcException e) when (e.StatusCode == StatusCode.FailedPrecondition)
            {
            }
        }

        private void Log(string message) => Console.WriteLine($"[{name}] {message}");

        void IBattleHubReceiver.OnSelectionStart(SelectionStartPayload payload) => events.Writer.TryWrite(payload);
        void IBattleHubReceiver.OnMatchStart(BattleStartPayload payload) => events.Writer.TryWrite(payload);
        void IBattleHubReceiver.OnTurnResult(TurnResultPayload payload) => events.Writer.TryWrite(payload);
        void IBattleHubReceiver.OnBattleEnd(BattleEndPayload payload) => events.Writer.TryWrite(payload);
        void IBattleHubReceiver.OnTurnStart(int timeLimitSeconds) { }
        void IBattleHubReceiver.OnOpponentDisconnected() => Log("相手が切断しました(再接続待ち)");
        void IBattleHubReceiver.OnOpponentReconnected() => Log("相手が再接続しました");
    }
}
