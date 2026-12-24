using System.Text.Json;
using Atlas.BattleCore;
using Atlas.BattleContracts;
using Grpc.Core;

namespace Atlas.BattleServer.Tests
{
    // BattleHub(MagicOnion StreamingHub)を2クライアントから操作する結合テスト。
    // ステータス・技はDummyParticipantDataSource(全員同一ステータス、技19/20)を前提にしている。
    public class BattleHubTests
    {
        [Fact]
        public async Task JoinAsync_RejectsInvalidTokens()
        {
            await using var host = new BattleServerTestHost();
            var (hub, _) = await host.ConnectAsync();

            var valid = BattleServerTestHost.Token("m", "p");
            var tampered = valid[..^4] + (valid[^4] == 'A' ? "BBBB" : "AAAA");

            Assert.Equal(JoinResultStatus.InvalidToken, (await hub.JoinAsync("garbage", "m")).Status);
            Assert.Equal(JoinResultStatus.InvalidToken, (await hub.JoinAsync(valid, "other-match")).Status);
            Assert.Equal(JoinResultStatus.InvalidToken, (await hub.JoinAsync(tampered, "m")).Status);
            Assert.Equal(JoinResultStatus.InvalidToken, (await hub.JoinAsync(BattleServerTestHost.Token("m", "p", secret: "wrong-secret-wrong-secret-wrong-secret"), "m")).Status);
            // 期限切れトークンは既存の対戦への再接続にしか使えない
            Assert.Equal(JoinResultStatus.InvalidToken, (await hub.JoinAsync(BattleServerTestHost.Token("m", "p", expOffsetSeconds: -60), "m")).Status);

            Assert.Equal(JoinResultStatus.Success, (await hub.JoinAsync(valid, "m")).Status);
            Assert.Equal(JoinResultStatus.AlreadyJoined, (await hub.JoinAsync(valid, "m")).Status);

            var (another, _) = await host.ConnectAsync();
            Assert.Equal(JoinResultStatus.AlreadyJoined, (await another.JoinAsync(valid, "m")).Status);
        }

        [Fact]
        public async Task SelectionStart_IsSentToBothAfterBothJoined_WithOpponentPachimonOnly()
        {
            await using var host = new BattleServerTestHost();
            var (a, ra) = await host.ConnectAsync();
            var (b, rb) = await host.ConnectAsync();
            await a.JoinAsync(BattleServerTestHost.Token("m", "pA"), "m");
            await Task.Delay(100);
            Assert.Empty(ra.SelectionStarts);

            await b.JoinAsync(BattleServerTestHost.Token("m", "pB"), "m");
            await ra.WaitForAsync(r => r.SelectionStarts.Count == 1);
            await rb.WaitForAsync(r => r.SelectionStarts.Count == 1);

            var selection = ra.SelectionStarts[0];
            Assert.Equal(["a1", "a2", "a3", "a4", "a5", "a6"], selection.SelfParty.Select(p => p.PlayerPachimonId));
            Assert.Equal([1001, 1002, 1003, 1004, 1005, 1006], selection.SelfParty.Select(p => p.PachimonId));
            Assert.Equal([1001, 1002, 1003, 1004, 1005, 1006], selection.OpponentPartyPachimonIds);
            Assert.Equal(3, selection.MaxSelectionCount);
            Assert.Equal(120, selection.RemainingSeconds);
            Assert.False(selection.SelectionSubmitted);
            Assert.Equal(["b1", "b2", "b3", "b4", "b5", "b6"], rb.SelectionStarts[0].SelfParty.Select(p => p.PlayerPachimonId));
        }

        [Fact]
        public async Task Selection_RejectsPachimonNotInParty()
        {
            await using var host = new BattleServerTestHost();
            var (a, ra) = await host.ConnectAsync();
            var (b, _) = await host.ConnectAsync();
            await a.JoinAsync(BattleServerTestHost.Token("m", "pA"), "m");
            await b.JoinAsync(BattleServerTestHost.Token("m", "pB"), "m");

            // 相手のパーティの個体・パーティに無い個体は選べない
            await AssertRpcStatus(StatusCode.InvalidArgument, () => a.SubmitSelectionAsync(["a1", "b2"]));
            await AssertRpcStatus(StatusCode.InvalidArgument, () => a.SubmitSelectionAsync(["a7"]));

            await a.SubmitSelectionAsync(["a4", "a6"]);
            await b.SubmitSelectionAsync(["b1"]);
            await ra.WaitForAsync(r => r.Starts.Count == 1);
            Assert.Equal(2, ra.Starts[0].Self.SelectedPachimon.Length);
            Assert.Equal("a4", ra.Starts[0].Self.SelectedPachimon[0].State!.PlayerPachimonId);
        }

        [Fact]
        public async Task Reconnect_DuringSelection_ResendsSelectionStartToReconnectedPlayerOnly()
        {
            await using var host = new BattleServerTestHost();
            var tokenA = BattleServerTestHost.Token("m", "pA");
            var (a, ra) = await host.ConnectAsync();
            var (b, rb) = await host.ConnectAsync();
            await a.JoinAsync(tokenA, "m");
            await b.JoinAsync(BattleServerTestHost.Token("m", "pB"), "m");
            await a.SubmitSelectionAsync(["a1", "a2", "a3"]);
            await ra.WaitForAsync(r => r.SelectionStarts.Count == 1);

            await a.DisposeAsync();
            await rb.WaitForAsync(r => r.OpponentDisconnectedCount == 1);

            var (a2, ra2) = await host.ConnectAsync();
            Assert.Equal(JoinResultStatus.Success, (await a2.JoinAsync(tokenA, "m")).Status);
            await ra2.WaitForAsync(r => r.SelectionStarts.Count == 1);
            Assert.True(ra2.SelectionStarts[0].SelectionSubmitted);
            Assert.InRange(ra2.SelectionStarts[0].RemainingSeconds, 1, 120);
            Assert.Single(rb.SelectionStarts);

            await b.SubmitSelectionAsync(["b1"]);
            await ra2.WaitForAsync(r => r.Starts.Count == 1);
        }

        [Fact]
        public async Task MatchStart_IsSentOnlyAfterBothSelected_AndHidesUnrevealedOpponentSlots()
        {
            await using var host = new BattleServerTestHost();
            var (a, ra) = await host.ConnectAsync();
            var (b, rb) = await host.ConnectAsync();
            await a.JoinAsync(BattleServerTestHost.Token("m", "pA"), "m");
            await b.JoinAsync(BattleServerTestHost.Token("m", "pB"), "m");

            await AssertRpcStatus(StatusCode.InvalidArgument, () => a.SubmitSelectionAsync(["a1", "a1"]));
            await a.SubmitSelectionAsync(["a1", "a2", "a3"]);
            await Task.Delay(100);
            Assert.Empty(ra.Starts);

            await b.SubmitSelectionAsync(["b1", "b2", "b3"]);
            await ra.WaitForAsync(r => r.Starts.Count == 1);
            await rb.WaitForAsync(r => r.Starts.Count == 1);

            var start = ra.Starts[0];
            Assert.Equal("pA", start.Self.PlayerId);
            Assert.Equal("pB", start.Opponent.PlayerId);
            Assert.All(start.Self.SelectedPachimon, slot => Assert.True(slot.IsRevealed && slot.State is not null));
            Assert.True(start.Opponent.SelectedPachimon[0].IsRevealed);
            Assert.All(start.Opponent.SelectedPachimon.Skip(1), slot => Assert.True(!slot.IsRevealed && slot.State is null));
            Assert.Equal(100, start.Opponent.SelectedPachimon[0].State!.HpPercent);
            Assert.Equal(30, start.TurnTimeLimitSeconds);

            // 自分側の技(サーバーが判定に使う技)が選出各枠分届く。DummyParticipantDataSourceは技19/20固定。
            Assert.Equal(3, start.SelfMoves.Length);
            Assert.All(start.SelfMoves, set =>
            {
                Assert.Equal(["19", "20"], set.Moves.Select(m => m.MoveId));
                Assert.All(set.Moves, m => Assert.Equal(m.MaxPp, m.CurrentPp));
            });
        }

        [Fact]
        public async Task Actions_AreValidated()
        {
            await using var host = new BattleServerTestHost();
            var (a, _) = await host.ConnectAsync();
            await a.JoinAsync(BattleServerTestHost.Token("m", "pA"), "m");
            await AssertRpcStatus(StatusCode.FailedPrecondition, () => a.SubmitMoveAsync(new MoveRequest("19")));

            var (b, _) = await host.ConnectAsync();
            await b.JoinAsync(BattleServerTestHost.Token("m", "pB"), "m");
            await a.SubmitSelectionAsync(["a1", "a2"]);
            await b.SubmitSelectionAsync(["b1", "b2"]);
            await Task.Delay(100);

            await AssertRpcStatus(StatusCode.InvalidArgument, () => a.SubmitMoveAsync(new MoveRequest("999")));
            await AssertRpcStatus(StatusCode.InvalidArgument, () => a.SwitchAsync(0)); // 場に出ている枠
            await AssertRpcStatus(StatusCode.InvalidArgument, () => a.SwitchAsync(5)); // 範囲外
            await a.SubmitMoveAsync(new MoveRequest("19"));
            await AssertRpcStatus(StatusCode.FailedPrecondition, () => a.SubmitMoveAsync(new MoveRequest("19")));
        }

        [Fact]
        public async Task Battle_ProgressesUntilAllFainted_AndReportsResult()
        {
            await using var host = new BattleServerTestHost();
            var (a, ra, b, rb) = await host.StartBattleAsync("m", ["a1", "a2", "a3"], ["b1", "b2", "b3"]);

            // 1ターン目: Bが交代(初公開)、Aは技。交代は技より先に処理される
            await b.SwitchAsync(1);
            await a.SubmitMoveAsync(new MoveRequest("19"));
            await ra.WaitForAsync(r => r.Turns.Count == 1);
            var switchedIn = Assert.IsType<SwitchedInPayload>(ra.Turns[0].Events[0]);
            Assert.Equal("pB", switchedIn.PlayerId);
            Assert.Equal(1, switchedIn.PartyIndex);
            Assert.Equal(1002, switchedIn.RevealedPachimonId);
            Assert.Equal("pA", Assert.IsType<MoveUsedPayload>(ra.Turns[0].Events[1]).PlayerId);

            // 決着まで殴り合う。強制交代ターンは、倒れた側だけが生存している枠へ交代する(相手は待つ)
            var fainted = new Dictionary<string, bool[]> { ["pA"] = new bool[3], ["pB"] = new bool[3] };
            var forcedTurns = new List<(int TurnNumber, string[] Switching)>();
            while (true)
            {
                Assert.True(ra.Turns.Count < 200, "battle did not finish");
                var last = ra.Turns[^1];
                foreach (var down in last.Events.OfType<FaintedPayload>())
                {
                    fainted[down.PlayerId][down.PartyIndex] = true;
                }

                // 最後のターンの結果の直後は、決着の通知がまだ届いていないことがある。全滅したら送らずに決着を待つ
                if (fainted["pA"].All(f => f) || fainted["pB"].All(f => f))
                {
                    break;
                }

                bool forcedSwitchTurn = last.PlayersRequiringForcedSwitch.Length > 0;
                int before = ra.Turns.Count;
                if (forcedSwitchTurn)
                {
                    // 待っている側は何も送れない。交代が届くとターンが進むため、先に確かめてから交代させる
                    foreach (var (hub, playerId) in new[] { (a, "pA"), (b, "pB") }.Where(x => !last.PlayersRequiringForcedSwitch.Contains(x.Item2)))
                    {
                        await AssertRpcStatus(StatusCode.FailedPrecondition, () => hub.SubmitMoveAsync(new MoveRequest("19")));
                    }

                    foreach (var (hub, playerId) in new[] { (a, "pA"), (b, "pB") }.Where(x => last.PlayersRequiringForcedSwitch.Contains(x.Item2)))
                    {
                        await hub.SwitchAsync(Array.FindIndex(fainted[playerId], f => !f));
                    }
                }
                else
                {
                    await Task.WhenAll(a.SubmitMoveAsync(new MoveRequest("19")), b.SubmitMoveAsync(new MoveRequest("20")));
                }

                await ra.WaitForAsync(r => r.Turns.Count > before);

                if (forcedSwitchTurn)
                {
                    // 倒れた側の交代だけが処理され、待っていた側には何も起きない(Skipになることは結果報告で確かめる)
                    var forced = ra.Turns[before];
                    Assert.Equal(last.PlayersRequiringForcedSwitch,
                        forced.Events.Select(e => Assert.IsType<SwitchedInPayload>(e).PlayerId));
                    forcedTurns.Add((forced.TurnNumber, last.PlayersRequiringForcedSwitch));
                }
            }

            await ra.WaitForAsync(r => r.Ends.Count == 1);
            await rb.WaitForAsync(r => r.Ends.Count == 1);
            Assert.Equal(BattleEndReason.AllFainted, ra.Ends[0].Reason);
            Assert.Equal(ra.Ends[0], rb.Ends[0]);
            Assert.Contains(ra.Turns, t => t.PlayersRequiringForcedSwitch.Length > 0);

            await host.ApiServer.WaitForCountAsync(1);
            Assert.True(host.ApiServer.Received.TryPeek(out var received));
            Assert.Equal(BattleServerTestHost.InternalSecret, received.Secret);

            // 2つの接続には、同じイベントが同じ順で届く
            await rb.WaitForAsync(r => r.Turns.Count == ra.Turns.Count);
            for (int i = 0; i < ra.Turns.Count; i++)
            {
                Assert.Equal(ra.Turns[i].Events, rb.Turns[i].Events);
            }

            var report = received.Request;
            Assert.Equal("m", report.MatchId);
            Assert.Equal(ra.Ends[0].WinnerId, report.WinnerId);
            Assert.Equal("pA", report.Player1Id);
            Assert.Equal("pB", report.Player2Id);
            Assert.Equal(["a1", "a2", "a3"], report.Player1SelectedPachimon);
            // 記録は行動1つにつき1行。決着したターンだけは、処理されなかった行動の分が無い
            var finalTurn = ra.Turns[^1];
            int finalActions = finalTurn.Events.Count(e => e is MoveUsedPayload or SwitchedInPayload);
            Assert.Equal((ra.Turns.Count - 1) * 2 + finalActions, report.Turns.Count);
            Assert.All(ra.Turns.SkipLast(1), t => Assert.Equal(2, report.Turns.Count(x => x.TurnNumber == t.TurnNumber)));
            Assert.NotEmpty(forcedTurns);
            foreach (var (turnNumber, switching) in forcedTurns)
            {
                var waiting = report.Turns.Single(x => x.TurnNumber == turnNumber && !switching.Contains(x.PlayerId));
                AssertSkipRecord(waiting);
            }

            var damaged = report.Turns
                .SelectMany(x => JsonDocument.Parse(x.ResultDataJson).RootElement.GetProperty("events").EnumerateArray())
                .First(e => e.GetProperty("type").GetString() == "MoveDamaged");
            Assert.True(damaged.GetProperty("damage").GetInt32() > 0);
            Assert.Equal(140 - damaged.GetProperty("damage").GetInt32(), damaged.GetProperty("remainingHp").GetInt32());

            using var actionData = JsonDocument.Parse(report.Turns[0].ActionDataJson);
            Assert.Equal("Switch", actionData.RootElement.GetProperty("type").GetString());
            Assert.Equal(1, actionData.RootElement.GetProperty("partySlot").GetInt32());

            // 決着後は行動も参加も受け付けない
            await AssertRpcStatus(StatusCode.FailedPrecondition, () => a.SubmitMoveAsync(new MoveRequest("19")));
            var (late, _) = await host.ConnectAsync();
            Assert.Equal(JoinResultStatus.MatchNotFound, (await late.JoinAsync(BattleServerTestHost.Token("m", "pA"), "m")).Status);
        }

        [Fact]
        public async Task Forfeit_EndsBattleWithOpponentAsWinner()
        {
            await using var host = new BattleServerTestHost();
            var (a, ra, _, rb) = await host.StartBattleAsync("m", ["a1"], ["b1", "b2"]);

            await a.ForfeitAsync();

            await ra.WaitForAsync(r => r.Ends.Count == 1);
            await rb.WaitForAsync(r => r.Ends.Count == 1);
            Assert.Equal(new BattleEndPayload("pB", BattleEndReason.Forfeit), rb.Ends[0]);
            await host.ApiServer.WaitForCountAsync(1);
        }

        [Fact]
        public async Task Reconnect_RestoresBoardAndContinuesBattle()
        {
            await using var host = new BattleServerTestHost();
            var tokenA = BattleServerTestHost.Token("m", "pA");
            var (a, ra) = await host.ConnectAsync();
            var (b, rb) = await host.ConnectAsync();
            await a.JoinAsync(tokenA, "m");
            await b.JoinAsync(BattleServerTestHost.Token("m", "pB"), "m");
            await a.SubmitSelectionAsync(["a1", "a2", "a3"]);
            await b.SubmitSelectionAsync(["b1", "b2", "b3"]);
            await ra.WaitForAsync(r => r.Starts.Count == 1);

            await b.SwitchAsync(2);
            await a.SubmitMoveAsync(new MoveRequest("19"));
            await ra.WaitForAsync(r => r.Turns.Count == 1);
            int opponentHpAfterHit = ra.Turns[0].Events.OfType<MoveDamagedPayload>().Single(x => x.PlayerId == "pB").HpPercent;

            await a.DisposeAsync();
            await rb.WaitForAsync(r => r.OpponentDisconnectedCount == 1);
            // 猶予中は両者とも行動できない
            await AssertRpcStatus(StatusCode.FailedPrecondition, () => b.SubmitMoveAsync(new MoveRequest("19")));

            var (a2, ra2) = await host.ConnectAsync();
            Assert.Equal(JoinResultStatus.Success, (await a2.JoinAsync(tokenA, "m")).Status);
            await a2.SubmitSelectionAsync(["a1", "a2", "a3"]); // クライアントの自動再送は無視される
            await rb.WaitForAsync(r => r.OpponentReconnectedCount == 1);
            await ra2.WaitForAsync(r => r.Starts.Count == 1);
            Assert.Single(rb.Starts); // 再送は再接続者にだけ

            var restored = ra2.Starts[0];
            Assert.Equal(2, restored.Opponent.ActivePachimonIndex);
            Assert.True(restored.Opponent.SelectedPachimon[0].IsRevealed);
            Assert.False(restored.Opponent.SelectedPachimon[1].IsRevealed);
            Assert.True(restored.Opponent.SelectedPachimon[2].IsRevealed);
            Assert.Equal(opponentHpAfterHit, restored.Opponent.SelectedPachimon[2].State!.HpPercent);
            Assert.Empty(restored.PlayersRequiringForcedSwitch);
            Assert.False(restored.ActionSubmitted);
            Assert.False(restored.OpponentDisconnected);

            await a2.SubmitMoveAsync(new MoveRequest("19"));
            await b.SubmitMoveAsync(new MoveRequest("19"));
            await ra2.WaitForAsync(r => r.Turns.Count == 1);
            Assert.Equal(2, ra2.Turns[0].TurnNumber);
        }

        [Fact]
        public async Task Reconnect_ResendsSubmittedActionAndAbsentOpponent()
        {
            await using var host = new BattleServerTestHost();
            var tokenA = BattleServerTestHost.Token("m", "pA");
            var (a, ra, b, _) = await host.StartBattleAsync("m", ["a1"], ["b1"]);

            await a.SubmitMoveAsync(new MoveRequest("19"));
            await b.DisposeAsync();
            await ra.WaitForAsync(r => r.OpponentDisconnectedCount == 1);
            await a.DisposeAsync();

            var (a2, ra2) = await host.ConnectAsync();
            Assert.Equal(JoinResultStatus.Success, (await a2.JoinAsync(tokenA, "m")).Status);
            await ra2.WaitForAsync(r => r.Starts.Count == 1);

            Assert.True(ra2.Starts[0].ActionSubmitted);
            Assert.True(ra2.Starts[0].OpponentDisconnected);
        }

        [Fact]
        public async Task Reconnect_DuringForcedSwitchTurn_ResendsForcedSwitchState()
        {
            await using var host = new BattleServerTestHost();
            var (a, ra, b, rb) = await host.StartBattleAsync("m", ["a1", "a2"], ["b1", "b2"]);

            await HitUntilForcedSwitchAsync(a, ra, b);
            var switching = ra.Turns[^1].PlayersRequiringForcedSwitch.Single();
            var waiting = switching == "pA" ? "pB" : "pA";

            // 交代する側・待つ側の両方が切断し、それぞれ再接続する
            await a.DisposeAsync();
            await rb.WaitForAsync(r => r.OpponentDisconnectedCount == 1);
            var (a2, ra2) = await host.ConnectAsync();
            Assert.Equal(JoinResultStatus.Success, (await a2.JoinAsync(BattleServerTestHost.Token("m", "pA"), "m")).Status);
            await ra2.WaitForAsync(r => r.Starts.Count == 1);

            await b.DisposeAsync();
            await ra2.WaitForAsync(r => r.OpponentDisconnectedCount == 1);
            var (b2, rb2) = await host.ConnectAsync();
            Assert.Equal(JoinResultStatus.Success, (await b2.JoinAsync(BattleServerTestHost.Token("m", "pB"), "m")).Status);
            await rb2.WaitForAsync(r => r.Starts.Count == 1);

            Assert.Equal([switching], ra2.Starts[0].PlayersRequiringForcedSwitch);
            Assert.Equal([switching], rb2.Starts[0].PlayersRequiringForcedSwitch);
            Assert.False(ra2.Starts[0].ActionSubmitted);
            Assert.False(rb2.Starts[0].ActionSubmitted);

            // 戻した状態のまま、交代する側が交代すれば強制交代ターンが進む
            await (switching == "pA" ? a2 : b2).SwitchAsync(1);
            await ra2.WaitForAsync(r => r.Turns.Count == 1);
            var switched = Assert.IsType<SwitchedInPayload>(Assert.Single(ra2.Turns[0].Events));
            Assert.Equal(switching, switched.PlayerId);

            // 待っていた側がSkipになることは、決着させて結果報告で確かめる
            await (switching == "pA" ? a2 : b2).ForfeitAsync();
            await host.ApiServer.WaitForCountAsync(1);
            Assert.True(host.ApiServer.Received.TryPeek(out var received));
            AssertSkipRecord(received.Request.Turns.Single(
                x => x.TurnNumber == ra2.Turns[0].TurnNumber && x.PlayerId == waiting));
        }

        [Fact]
        public async Task TurnTimeout_ResolvesTurnWithSkipForIdlePlayer()
        {
            await using var host = new BattleServerTestHost(o =>
            {
                o.TurnTimeLimit = TimeSpan.FromMilliseconds(500);
                // 準備を送らないため、準備待ちの上限ですぐに数え始めさせる
                o.TurnReadyTimeout = TimeSpan.FromMilliseconds(50);
            });
            var (a, ra, _, _) = await host.StartBattleAsync("m", ["a1"], ["b1"]);

            await a.SubmitMoveAsync(new MoveRequest("19"));
            await ra.WaitForAsync(r => r.Turns.Count == 1);

            var events = ra.Turns[0].Events;
            Assert.Contains(events, x => x is MoveUsedPayload { PlayerId: "pA" });
            Assert.Contains(events, x => x is CouldNotActPayload { PlayerId: "pB" });
        }

        [Fact]
        public async Task TurnTimer_StartsOnlyAfterBothReady()
        {
            await using var host = new BattleServerTestHost(o =>
            {
                o.TurnTimeLimit = TimeSpan.FromMilliseconds(300);
                o.TurnReadyTimeout = TimeSpan.FromSeconds(30);
            });
            var (a, ra, b, rb) = await host.StartBattleAsync("m", ["a1"], ["b1"]);

            // 片方の準備だけでは数え始めないため、制限時間を過ぎてもターンは進まない
            await a.ReadyForTurnAsync();
            await a.SubmitMoveAsync(new MoveRequest("19"));
            await Task.Delay(600);
            Assert.Empty(ra.TurnStarts);
            Assert.Empty(ra.Turns);

            await b.ReadyForTurnAsync();
            await ra.WaitForAsync(r => r.TurnStarts.Count == 1);
            await rb.WaitForAsync(r => r.TurnStarts.Count == 1);
            Assert.Equal(1, ra.TurnStarts[0]);

            await ra.WaitForAsync(r => r.Turns.Count == 1);
            Assert.Contains(ra.Turns[0].Events, x => x is CouldNotActPayload { PlayerId: "pB" });
        }

        [Fact]
        public async Task TurnTimer_StartsAfterReadyTimeoutEvenIfNotReady()
        {
            await using var host = new BattleServerTestHost(o => o.TurnReadyTimeout = TimeSpan.FromMilliseconds(200));
            var (a, ra, _, rb) = await host.StartBattleAsync("m", ["a1"], ["b1"]);

            await a.ReadyForTurnAsync();
            await ra.WaitForAsync(r => r.TurnStarts.Count == 1);
            await rb.WaitForAsync(r => r.TurnStarts.Count == 1);
        }

        [Fact]
        public async Task TurnTimer_RestartsAfterReconnectedPlayerIsReady()
        {
            await using var host = new BattleServerTestHost(o => o.TurnReadyTimeout = TimeSpan.FromSeconds(30));
            var tokenA = BattleServerTestHost.Token("m", "pA");
            var (a, ra, b, rb) = await host.StartBattleAsync("m", ["a1"], ["b1"]);
            await a.ReadyForTurnAsync();
            await b.ReadyForTurnAsync();
            await rb.WaitForAsync(r => r.TurnStarts.Count == 1);

            await a.DisposeAsync();
            await rb.WaitForAsync(r => r.OpponentDisconnectedCount == 1);
            var (a2, ra2) = await host.ConnectAsync();
            Assert.Equal(JoinResultStatus.Success, (await a2.JoinAsync(tokenA, "m")).Status);
            await ra2.WaitForAsync(r => r.Starts.Count == 1);

            // 待っていた側の準備は切断前のものが残り、戻った側の準備で数え始める
            await Task.Delay(200);
            Assert.Single(rb.TurnStarts);
            await a2.ReadyForTurnAsync();
            await rb.WaitForAsync(r => r.TurnStarts.Count == 2);
            await ra2.WaitForAsync(r => r.TurnStarts.Count == 1);
        }

        [Fact]
        public async Task ForcedSwitchTimeout_PlayerWhoDidNotSwitchLoses()
        {
            await using var host = new BattleServerTestHost(o =>
            {
                o.TurnTimeLimit = TimeSpan.FromSeconds(1);
                // 準備を送らないため、準備待ちの上限ですぐに数え始めさせる
                o.TurnReadyTimeout = TimeSpan.FromMilliseconds(50);
            });
            var (a, ra, b, rb) = await host.StartBattleAsync("m", ["a1", "a2"], ["b1", "b2"]);

            // どちらかが倒れるまで殴り合い、強制交代ターンで交代しないまま時間切れにする
            await HitUntilForcedSwitchAsync(a, ra, b);
            var loser = ra.Turns[^1].PlayersRequiringForcedSwitch.Single();

            await ra.WaitForAsync(r => r.Ends.Count == 1);
            await rb.WaitForAsync(r => r.Ends.Count == 1);
            Assert.Equal(new BattleEndPayload(loser == "pA" ? "pB" : "pA", BattleEndReason.Forfeit), ra.Ends[0]);
            await host.ApiServer.WaitForCountAsync(1);
        }

        [Fact]
        public async Task ForcedSwitchTurn_DoesNotCountAsIdleForWaitingPlayer()
        {
            await using var host = new BattleServerTestHost(o => o.MaxConsecutiveIdleTurns = 1);
            var (a, ra, b, _) = await host.StartBattleAsync("m", ["a1", "a2"], ["b1", "b2"]);

            await HitUntilForcedSwitchAsync(a, ra, b);
            var switching = ra.Turns[^1].PlayersRequiringForcedSwitch.Single();

            int before = ra.Turns.Count;
            await (switching == "pA" ? a : b).SwitchAsync(1);
            await ra.WaitForAsync(r => r.Turns.Count > before);

            // 待っていた側は行動していないが、放置1回で負けになる設定でも対戦は続く
            await Task.Delay(100);
            Assert.Empty(ra.Ends);
        }

        [Fact]
        public async Task Reconnect_AcceptsExpiredTokenOnlyForExistingParticipant()
        {
            await using var host = new BattleServerTestHost();
            var (_, ra, b, _) = await host.StartBattleAsync("m", ["a1"], ["b1"]);

            await b.DisposeAsync();
            await ra.WaitForAsync(r => r.OpponentDisconnectedCount == 1);

            // 有効期限(30秒)は再接続猶予(60秒)より短いため、署名が正しければ期限切れでも再接続できる
            var (b2, rb2) = await host.ConnectAsync();
            Assert.Equal(JoinResultStatus.Success, (await b2.JoinAsync(BattleServerTestHost.Token("m", "pB", expOffsetSeconds: -40), "m")).Status);
            await rb2.WaitForAsync(r => r.Starts.Count == 1);

            // 対戦に参加していないプレイヤーは期限切れトークンでは入れない
            var (c, _) = await host.ConnectAsync();
            Assert.Equal(JoinResultStatus.InvalidToken, (await c.JoinAsync(BattleServerTestHost.Token("m", "pC", expOffsetSeconds: -40), "m")).Status);
        }

        [Fact]
        public async Task DisconnectTimeout_EndsBattleWithRemainingPlayerAsWinner()
        {
            await using var host = new BattleServerTestHost(o => o.ReconnectGracePeriod = TimeSpan.FromMilliseconds(500));
            var (_, ra, b, _) = await host.StartBattleAsync("m", ["a1"], ["b1"]);

            await b.DisposeAsync();

            await ra.WaitForAsync(r => r.Ends.Count == 1);
            Assert.Equal(new BattleEndPayload("pA", BattleEndReason.DisconnectTimeout), ra.Ends[0]);
            await host.ApiServer.WaitForCountAsync(1);
        }

        [Fact]
        public async Task OpponentNeverJoins_JoinedPlayerWinsAfterGracePeriod()
        {
            await using var host = new BattleServerTestHost(o => o.ReconnectGracePeriod = TimeSpan.FromMilliseconds(500));
            var (a, ra) = await host.ConnectAsync();
            await a.JoinAsync(BattleServerTestHost.Token("m", "pA"), "m");
            await a.SubmitSelectionAsync(["a1"]);

            await ra.WaitForAsync(r => r.Ends.Count == 1);
            Assert.Equal(new BattleEndPayload("pA", BattleEndReason.DisconnectTimeout), ra.Ends[0]);

            await host.ApiServer.WaitForCountAsync(1);
            Assert.True(host.ApiServer.Received.TryPeek(out var received));
            Assert.Equal("pA", received.Request.Player1Id);
            Assert.Equal("", received.Request.Player2Id);
            Assert.Empty(received.Request.Player2SelectedPachimon);
        }

        [Fact]
        public async Task SelectionTimeout_PlayerWhoDidNotSelectLoses()
        {
            await using var host = new BattleServerTestHost(o => o.SelectionTimeLimit = TimeSpan.FromMilliseconds(500));
            var (a, ra) = await host.ConnectAsync();
            var (b, rb) = await host.ConnectAsync();
            await a.JoinAsync(BattleServerTestHost.Token("m", "pA"), "m");
            await b.JoinAsync(BattleServerTestHost.Token("m", "pB"), "m");
            await a.SubmitSelectionAsync(["a1"]);

            await rb.WaitForAsync(r => r.Ends.Count == 1);
            Assert.Equal(new BattleEndPayload("pA", BattleEndReason.Forfeit), rb.Ends[0]);
            Assert.Empty(ra.Starts);
            await host.ApiServer.WaitForCountAsync(1);
        }

        [Fact]
        public async Task SelectionTimeout_NeitherSelected_EndsWithoutWinner()
        {
            await using var host = new BattleServerTestHost(o => o.SelectionTimeLimit = TimeSpan.FromMilliseconds(500));
            var (a, ra) = await host.ConnectAsync();
            var (b, rb) = await host.ConnectAsync();
            await a.JoinAsync(BattleServerTestHost.Token("m", "pA"), "m");
            await b.JoinAsync(BattleServerTestHost.Token("m", "pB"), "m");

            await ra.WaitForAsync(r => r.Ends.Count == 1);
            await rb.WaitForAsync(r => r.Ends.Count == 1);
            Assert.Equal(new BattleEndPayload("", BattleEndReason.Forfeit), ra.Ends[0]);
            await AssertReportedWithoutWinnerAsync(host);
        }

        [Fact]
        public async Task IdleForThreeTurns_Loses()
        {
            await using var host = new BattleServerTestHost(o =>
            {
                o.TurnTimeLimit = TimeSpan.FromMilliseconds(300);
                // 準備を送らないため、準備待ちの上限ですぐに数え始めさせる
                o.TurnReadyTimeout = TimeSpan.FromMilliseconds(50);
            });
            var (a, ra, _, _) = await host.StartBattleAsync("m", ["a1"], ["b1"]);

            // Aだけ毎ターン行動し、Bは放置する(ダミーのステータスでは3発では倒れない)
            for (int turn = 1; turn <= 3; turn++)
            {
                await a.SubmitMoveAsync(new MoveRequest("19"));
                await ra.WaitForAsync(r => r.Turns.Count == turn);
            }

            await ra.WaitForAsync(r => r.Ends.Count == 1);
            Assert.Equal(new BattleEndPayload("pA", BattleEndReason.Forfeit), ra.Ends[0]);
            Assert.All(ra.Turns, t => Assert.Contains(t.Events, x => x is CouldNotActPayload { PlayerId: "pB" }));
            await host.ApiServer.WaitForCountAsync(1);
        }

        [Fact]
        public async Task IdleCounter_ResetsWhenPlayerActs()
        {
            await using var host = new BattleServerTestHost(o =>
            {
                o.TurnTimeLimit = TimeSpan.FromMilliseconds(300);
                // 準備を送らないため、準備待ちの上限ですぐに数え始めさせる
                o.TurnReadyTimeout = TimeSpan.FromMilliseconds(50);
            });
            var (a, ra, b, _) = await host.StartBattleAsync("m", ["a1", "a2"], ["b1", "b2"]);

            // Bは2ターン放置→1ターン行動→2ターン放置。連続3ターンには達しないので決着しない。
            // ダメージで決着しないよう、行動は交代のみにする
            int aActive = 0;
            foreach (bool bActs in new[] { false, false, true, false, false })
            {
                int before = ra.Turns.Count;
                aActive = 1 - aActive;
                await a.SwitchAsync(aActive);
                if (bActs)
                {
                    await b.SwitchAsync(1);
                }

                await ra.WaitForAsync(r => r.Turns.Count > before);
            }

            Assert.Empty(ra.Ends);
        }

        [Fact]
        public async Task BothIdle_EndsWithoutWinner()
        {
            await using var host = new BattleServerTestHost(o =>
            {
                o.TurnTimeLimit = TimeSpan.FromMilliseconds(200);
                // 準備を送らないため、準備待ちの上限ですぐに数え始めさせる
                o.TurnReadyTimeout = TimeSpan.FromMilliseconds(50);
            });
            var (_, ra, _, rb) = await host.StartBattleAsync("m", ["a1"], ["b1"]);

            await ra.WaitForAsync(r => r.Ends.Count == 1);
            await rb.WaitForAsync(r => r.Ends.Count == 1);
            Assert.Equal(3, ra.Turns.Count);
            Assert.Equal(new BattleEndPayload("", BattleEndReason.Forfeit), ra.Ends[0]);
            await AssertReportedWithoutWinnerAsync(host);
        }

        [Fact]
        public async Task BotMatch_BotJoinsWithPlayer_AndPlaysUntilEnd()
        {
            await using var host = new BattleServerTestHost();
            var (a, ra) = await host.ConnectAsync();
            var token = BattleServerTestHost.Token("m", "pA", botPlayerId: "pBot");
            Assert.Equal(JoinResultStatus.Success, (await a.JoinAsync(token, "m")).Status);

            // ボットは接続してこないが、人が参加した時点で一緒に参加して選出が始まる
            await ra.WaitForAsync(r => r.SelectionStarts.Count == 1);
            Assert.Equal(DummyParticipantDataSource.PartySize, ra.SelectionStarts[0].OpponentPartyPachimonIds.Length);
            await a.SubmitSelectionAsync(["a1", "a2", "a3"]);
            await ra.WaitForAsync(r => r.Starts.Count == 1);
            Assert.Equal("pBot", ra.Starts[0].Opponent.PlayerId);

            // 人は準備を送ってから技を送り、倒れたら生きている控えに交代するだけ。ボットは人の準備がそろって
            // 制限時間を数え始めてから(OnTurnStart)自分で技・交代を送るので、決着まで進む
            var fainted = new bool[3];
            while (ra.Ends.Count == 0)
            {
                Assert.True(ra.Turns.Count < 200, "battle did not finish");
                // ボットだけが交代するターンは、準備を送った直後に終わることがあるため、先に数えておく
                int before = ra.Turns.Count;
                await a.ReadyForTurnAsync();
                var last = before > 0 ? ra.Turns[^1] : null;
                foreach (var down in last?.Events.OfType<FaintedPayload>().Where(x => x.PlayerId == "pA") ?? [])
                {
                    fainted[down.PartyIndex] = true;
                }

                try
                {
                    if (last is not null && last.PlayersRequiringForcedSwitch.Contains("pA"))
                    {
                        await a.SwitchAsync(Array.FindIndex(fainted, f => !f));
                    }
                    else if (last is null || last.PlayersRequiringForcedSwitch.Length == 0)
                    {
                        await a.SubmitMoveAsync(new MoveRequest("19"));
                    }
                }
                catch (RpcException e) when (e.StatusCode == StatusCode.FailedPrecondition)
                {
                    // 最後のターンの結果の直後(決着を受け取る前)に送った場合
                }

                await ra.WaitForAsync(r => r.Turns.Count > before || r.Ends.Count > 0);
            }

            Assert.Equal(BattleEndReason.AllFainted, ra.Ends[0].Reason);
            await host.ApiServer.WaitForCountAsync(1);
            Assert.True(host.ApiServer.Received.TryPeek(out var received));
            var report = received.Request;
            Assert.Equal(ra.Ends[0].WinnerId, report.WinnerId);
            Assert.Equal("pA", report.Player1Id);
            Assert.Equal("pBot", report.Player2Id);
            // ボットはパーティ("t1"〜"t6")から上限の3体を選ぶ
            Assert.Equal(3, report.Player2SelectedPachimon.Count);
            Assert.All(report.Player2SelectedPachimon, id => Assert.StartsWith("t", id));
        }

        [Fact]
        public async Task BotMatch_PlayerWhoDoesNotReturnLosesToBot()
        {
            await using var host = new BattleServerTestHost(o => o.ReconnectGracePeriod = TimeSpan.FromMilliseconds(300));
            var (a, ra) = await host.ConnectAsync();
            await a.JoinAsync(BattleServerTestHost.Token("m", "pA", botPlayerId: "pBot"), "m");
            await a.SubmitSelectionAsync(["a1"]);
            await ra.WaitForAsync(r => r.Starts.Count == 1);

            await a.DisposeAsync();

            await host.ApiServer.WaitForCountAsync(1);
            Assert.True(host.ApiServer.Received.TryPeek(out var received));
            Assert.Equal("pBot", received.Request.WinnerId);
        }

        // 勝者なしでもRust側でbattle_matchesを片付けられるよう、winnerIdを空文字にして報告する。
        private static async Task AssertReportedWithoutWinnerAsync(BattleServerTestHost host)
        {
            await host.ApiServer.WaitForCountAsync(1);
            Assert.True(host.ApiServer.Received.TryPeek(out var received));
            Assert.Equal("", received.Request.WinnerId);
        }

        private static void AssertSkipRecord(Atlas.Internal.V1.BattleTurn record)
        {
            using var actionData = JsonDocument.Parse(record.ActionDataJson);
            Assert.Equal("Skip", actionData.RootElement.GetProperty("type").GetString());
            using var resultData = JsonDocument.Parse(record.ResultDataJson);
            Assert.Equal(0, resultData.RootElement.GetProperty("events").GetArrayLength());
        }

        private static async Task HitUntilForcedSwitchAsync(IBattleHub a, TestReceiver ra, IBattleHub b)
        {
            while (ra.Turns.Count == 0 || ra.Turns[^1].PlayersRequiringForcedSwitch.Length == 0)
            {
                Assert.True(ra.Turns.Count < 100, "no pachimon fainted");
                int before = ra.Turns.Count;
                await Task.WhenAll(a.SubmitMoveAsync(new MoveRequest("19")), b.SubmitMoveAsync(new MoveRequest("19")));
                await ra.WaitForAsync(r => r.Turns.Count > before);
            }
        }

        private static async Task AssertRpcStatus(StatusCode expected, Func<Task> action)
        {
            var e = await Assert.ThrowsAsync<RpcException>(action);
            Assert.Equal(expected, e.StatusCode);
        }
    }
}
