using System.Text.Json;
using Atlas.BattleContracts;
using Atlas.BattleCore;
using Atlas.BattleServer.Battle;
using Grpc.Core;
using MessagePack;

namespace Atlas.BattleServer.Tests
{
    // 状態異常・反動・わるあがきの通信と進行。効果は部品を直接入れた技で作り、
    // 確率100・優先度の差・小さいMaxPpで結果を決める。
    public class BattleStatusTests
    {
        private const string Hit = "hit";

        [Fact]
        public void Union_KeepsTagsAndRoundTrips()
        {
            IBattleEventPayload[] payloads =
            [
                new MoveUsedPayload("p", "1", 1),
                new MoveMissedPayload("p"),
                new NoEffectPayload("p", 1),
                new MoveDamagedPayload("p", 1, 50, true, EffectivenessResult.Normal),
                new FaintedPayload("p", 1),
                new SwitchedInPayload("p", 1, 50, 1001),
                new CouldNotActPayload("p"),
                new StatChangedPayload("p", 1, BattleStat.Evasion, 2, 1, 6),
                new StatsResetPayload("p"),
                new StatusInflictedPayload("p", 1, StatusCondition.BadPoison),
                new StatusCuredPayload("p", 1, StatusCondition.Freeze),
                new VolatileChangedPayload("p", VolatileCondition.Bind, VolatilePhase.Ended),
                new ActionPreventedPayload("p", ActionPreventionReason.Recharge),
                new HpChangedPayload("p", 1, 50, HpChangeCause.Heal),
                new MoveFailedPayload("p"),
                new ProtectionPayload("p", true),
                new MultiHitPayload("p", 3),
            ];

            for (int tag = 0; tag < payloads.Length; tag++)
            {
                var bytes = MessagePackSerializer.Serialize(payloads[tag]);
                Assert.Equal(tag, UnionTag(bytes));
                Assert.Equal(payloads[tag], MessagePackSerializer.Deserialize<IBattleEventPayload>(bytes));
            }

            static int UnionTag(byte[] bytes)
            {
                var reader = new MessagePackReader(bytes);
                reader.ReadArrayHeader();
                return reader.ReadInt32();
            }
        }

        [Fact]
        public async Task PpCost_IsOneForMove_ZeroForStruggle_AndNoEventWhileAsleep()
        {
            var sleep = Status("sleep", new InflictConditionEffect(InflictedCondition.Sleep, 100));
            var source = new ScriptedDataSource(id => id[0] == 'a'
                ? Pachimon(100, Attack(Hit, pp: 1))
                : Pachimon(50, sleep));
            await using var host = new BattleServerTestHost(dataSource: source);
            var (a, ra, b, _) = await host.StartBattleAsync("m", ["a1"], ["b1"]);

            // 残っている間は、わるあがきを受け付けない
            await AssertFailedPrecondition(() => a.SubmitMoveAsync(new MoveRequest(BattleMoveIds.Struggle)));

            await PlayTurnAsync(ra, () => a.SubmitMoveAsync(new MoveRequest(Hit)), () => b.SubmitMoveAsync(new MoveRequest("sleep")));
            Assert.Equal(1, ra.Turns[0].Events.OfType<MoveUsedPayload>().Single(x => x.PlayerId == "pA").PpCost);

            // 眠らされた次のターンは必ず動けないため、技を使った通知が出ない
            await AssertFailedPrecondition(() => a.SubmitMoveAsync(new MoveRequest(Hit)));
            await PlayTurnAsync(ra,
                () => a.SubmitMoveAsync(new MoveRequest(BattleMoveIds.Struggle)),
                () => b.SubmitMoveAsync(new MoveRequest("sleep")));
            var asleep = ra.Turns[1].Events;
            Assert.DoesNotContain(asleep, x => x is MoveUsedPayload { PlayerId: "pA" });
            Assert.Contains(asleep, x => x is ActionPreventedPayload { PlayerId: "pA", Reason: ActionPreventionReason.Sleep });
        }

        [Fact]
        public async Task Struggle_IsAcceptedWhenAllPpIsUsedUp()
        {
            var source = new ScriptedDataSource(_ => Pachimon(100, Attack(Hit, pp: 1)));
            await using var host = new BattleServerTestHost(dataSource: source);
            var (a, ra, b, _) = await host.StartBattleAsync("m", ["a1"], ["b1"]);

            await AssertFailedPrecondition(() => a.SubmitMoveAsync(new MoveRequest(BattleMoveIds.Struggle)));
            await PlayTurnAsync(ra, () => a.SubmitMoveAsync(new MoveRequest(Hit)), () => b.SubmitMoveAsync(new MoveRequest(Hit)));
            await PlayTurnAsync(ra,
                () => a.SubmitMoveAsync(new MoveRequest(BattleMoveIds.Struggle)),
                () => b.SubmitMoveAsync(new MoveRequest(BattleMoveIds.Struggle)));

            var events = ra.Turns[1].Events;
            Assert.Contains(events, x => x is MoveUsedPayload { PlayerId: "pA", MoveId: BattleMoveIds.Struggle, PpCost: 0 });
            Assert.Contains(events, x => x is HpChangedPayload { PlayerId: "pA", Cause: HpChangeCause.Struggle });
        }

        [Theory]
        [InlineData(ElementType.Normal, false)]
        [InlineData(ElementType.Ghost, true)]
        public async Task Bind_BlocksSwitchExceptForGhost(ElementType type, bool canSwitch)
        {
            var bind = Status("bind", new InflictConditionEffect(InflictedCondition.Bind, 100));
            var source = new ScriptedDataSource(id => id[0] == 'a' ? Pachimon(100, bind) : Pachimon(50, type, 1000, Attack(Hit)));
            await using var host = new BattleServerTestHost(dataSource: source);
            var (a, ra, b, _) = await host.StartBattleAsync("m", ["a1"], ["b1", "b2"]);

            await PlayTurnAsync(ra, () => a.SubmitMoveAsync(new MoveRequest("bind")), () => b.SubmitMoveAsync(new MoveRequest(Hit)));

            Assert.Equal(canSwitch ? [] : ["pB"], ra.Turns[0].PlayersUnableToSwitch);
            if (canSwitch)
            {
                await b.SwitchAsync(1);
            }
            else
            {
                await AssertFailedPrecondition(() => b.SwitchAsync(1));
            }
        }

        [Fact]
        public async Task Recharge_RejectsMoveAndSwitch()
        {
            var source = new ScriptedDataSource(id => Pachimon(id[0] == 'a' ? 100 : 50,
                id[0] == 'a' ? Attack("beam", effects: new RechargeEffect()) : Attack(Hit)));
            await using var host = new BattleServerTestHost(dataSource: source);
            var (a, ra, b, _) = await host.StartBattleAsync("m", ["a1", "a2"], ["b1"]);

            await PlayTurnAsync(ra, () => a.SubmitMoveAsync(new MoveRequest("beam")), () => b.SubmitMoveAsync(new MoveRequest(Hit)));
            Assert.Equal(["pA"], ra.Turns[0].PlayersUnableToAct);

            var move = await AssertFailedPrecondition(() => a.SubmitMoveAsync(new MoveRequest("beam")));
            Assert.Contains("recharge", move.Status.Detail);
            await AssertFailedPrecondition(() => a.SwitchAsync(1));
        }

        // 準備の通知と、準備待ちの上限の、どちらから始まっても進む。
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task BothRecharging_AdvancesWithoutInput(bool sendReady)
        {
            var source = new ScriptedDataSource(id => Pachimon(id[0] == 'a' ? 100 : 50,
                Attack("beam", effects: new RechargeEffect())));
            await using var host = new BattleServerTestHost(o =>
            {
                o.MaxConsecutiveIdleTurns = 1;
                if (!sendReady)
                {
                    o.TurnReadyTimeout = TimeSpan.FromMilliseconds(200);
                }
            }, dataSource: source);
            var (a, ra, b, _) = await host.StartBattleAsync("m", ["a1"], ["b1"]);

            await PlayTurnAsync(ra, () => a.SubmitMoveAsync(new MoveRequest("beam")), () => b.SubmitMoveAsync(new MoveRequest("beam")));
            Assert.Equal(["pA", "pB"], ra.Turns[0].PlayersUnableToAct);
            int turnStarts = ra.TurnStarts.Count;

            if (sendReady)
            {
                await a.ReadyForTurnAsync();
                await b.ReadyForTurnAsync();
            }

            await ra.WaitForAsync(r => r.Turns.Count == 2);
            Assert.Equal(2, ra.Turns[1].Events.OfType<ActionPreventedPayload>().Count(x => x.Reason == ActionPreventionReason.Recharge));
            Assert.Empty(ra.Turns[1].PlayersUnableToAct);
            Assert.Equal(turnStarts, ra.TurnStarts.Count);
            Assert.Empty(ra.Ends);
        }

        [Fact]
        public async Task RechargeKnockout_IsCountedAfterForcedSwitchTurn()
        {
            var source = new ScriptedDataSource(id => id switch
            {
                "a1" => Pachimon(100, Attack("beam", effects: new RechargeEffect())),
                "b1" => Pachimon(50, ElementType.Normal, 1, Attack(Hit)),
                _ => Pachimon(50, Attack(Hit)),
            });
            await using var host = new BattleServerTestHost(dataSource: source);
            var (a, ra, b, rb) = await host.StartBattleAsync("m", ["a1"], ["b1", "b2"]);

            await a.SubmitMoveAsync(new MoveRequest("beam"));
            await b.SubmitMoveAsync(new MoveRequest(Hit));
            await ra.WaitForAsync(r => r.Turns.Count == 1);
            Assert.Equal(["pB"], ra.Turns[0].PlayersRequiringForcedSwitch);
            Assert.Empty(ra.Turns[0].PlayersUnableToAct);

            // 強制交代のターンにつなぎ直しても、動けない側は空
            await a.DisposeAsync();
            await rb.WaitForAsync(r => r.OpponentDisconnectedCount == 1);
            var (a2, ra2) = await host.ConnectAsync();
            await a2.JoinAsync(BattleServerTestHost.Token("m", "pA"), "m");
            await ra2.WaitForAsync(r => r.Starts.Count == 1);
            Assert.Equal(["pB"], ra2.Starts[0].PlayersRequiringForcedSwitch);
            Assert.Empty(ra2.Starts[0].PlayersUnableToAct);

            await b.SwitchAsync(1);
            await ra2.WaitForAsync(r => r.Turns.Count == 1);
            Assert.Equal(["pA"], ra2.Turns[0].PlayersUnableToAct);
        }

        [Fact]
        public async Task Reconnect_ResendsConditions()
        {
            var afflict = Status("afflict",
                new InflictConditionEffect(InflictedCondition.Poison, 100),
                new InflictConditionEffect(InflictedCondition.Confusion, 100),
                new InflictConditionEffect(InflictedCondition.Bind, 100),
                new ChangeTargetStatEffect(BattleStat.Attack, -2, 100));
            // こんらんする前に技を使わせるため、相手の技の優先度を上げる
            var source = new ScriptedDataSource(id => id[0] == 'a'
                ? Pachimon(100, afflict)
                : Pachimon(50, Attack("beam", priority: 1, effects: new RechargeEffect())));
            await using var host = new BattleServerTestHost(dataSource: source);
            var (a, ra, b, rb) = await host.StartBattleAsync("m", ["a1"], ["b1"]);
            await PlayTurnAsync(ra, () => a.SubmitMoveAsync(new MoveRequest("afflict")), () => b.SubmitMoveAsync(new MoveRequest("beam")));

            await a.DisposeAsync();
            await rb.WaitForAsync(r => r.OpponentDisconnectedCount == 1);
            var (a2, ra2) = await host.ConnectAsync();
            await a2.JoinAsync(BattleServerTestHost.Token("m", "pA"), "m");
            await ra2.WaitForAsync(r => r.Starts.Count == 1);

            var start = ra2.Starts[0];
            Assert.Equal(StatusCondition.Poison, start.Opponent.SelectedPachimon[0].State!.Status);
            Assert.Equal([-2, 0, 0, 0, 0, 0, 0], start.Opponent.StatStages);
            Assert.Equal([VolatileCondition.Confusion, VolatileCondition.Bind], start.Opponent.Volatiles);
            Assert.Equal(["pB"], start.PlayersUnableToAct);
            Assert.Equal(["pB"], start.PlayersUnableToSwitch);
            Assert.Empty(start.Self.Volatiles);
        }

        [Fact]
        public async Task EndOfTurn_IsSentInOrder_AndRecordedPerSide()
        {
            var source = new ScriptedDataSource(id => id[0] == 'a'
                ? Pachimon(100, Status("poison", new InflictConditionEffect(InflictedCondition.Poison, 100)))
                : Pachimon(50, Status("burn", new InflictConditionEffect(InflictedCondition.Burn, 100))));
            await using var host = new BattleServerTestHost(dataSource: source);
            var (a, ra, b, _) = await host.StartBattleAsync("m", ["a1"], ["b1"]);

            await PlayTurnAsync(ra, () => a.SubmitMoveAsync(new MoveRequest("poison")), () => b.SubmitMoveAsync(new MoveRequest("burn")));

            var sent = ra.Turns[0].Events.OfType<HpChangedPayload>().ToArray();
            Assert.Equal([("pB", HpChangeCause.Poison), ("pA", HpChangeCause.Burn)], sent.Select(x => (x.PlayerId, x.Cause)));

            await a.ForfeitAsync();
            await host.ApiServer.WaitForCountAsync(1);
            Assert.True(host.ApiServer.Received.TryPeek(out var received));
            var rows = received.Request.Turns.Where(x => x.ActionDataJson.Contains("\"EndOfTurn\"")).ToArray();
            Assert.Equal(["pB", "pA"], rows.Select(x => x.PlayerId));
            Assert.All(rows, row =>
            {
                using var result = JsonDocument.Parse(row.ResultDataJson);
                var record = Assert.Single(result.RootElement.GetProperty("events").EnumerateArray());
                Assert.True(record.GetProperty("remainingHp").GetInt32() > 0);
            });
        }

        [Fact]
        public async Task BotMatch_BotSendsNothingWhileRecharging()
        {
            var source = new ScriptedDataSource(id => id[0] == 'a'
                ? Pachimon(100, Attack(Hit))
                : Pachimon(50, Attack("beam", effects: new RechargeEffect())));
            await using var host = new BattleServerTestHost(dataSource: source);
            var (a, ra) = await host.ConnectAsync();
            await a.JoinAsync(BattleServerTestHost.Token("m", "pA", botPlayerId: "pBot"), "m");
            await a.SubmitSelectionAsync(["a1"]);
            await ra.WaitForAsync(r => r.Starts.Count == 1);

            for (int turn = 1; turn <= 3; turn++)
            {
                await a.ReadyForTurnAsync();
                await a.SubmitMoveAsync(new MoveRequest(Hit));
                await ra.WaitForAsync(r => r.Turns.Count == turn);
            }

            Assert.Contains(ra.Turns[1].Events, x => x is ActionPreventedPayload { PlayerId: "pBot" });
            Assert.DoesNotContain(ra.Turns[1].Events, x => x is MoveUsedPayload { PlayerId: "pBot" });
            Assert.Contains(ra.Turns[2].Events, x => x is MoveUsedPayload { PlayerId: "pBot" });
        }

        [Fact]
        public async Task BotMatch_UsesStruggleAfterPpRunsOut_AndPlaysUntilEnd()
        {
            var source = new ScriptedDataSource(id => Pachimon(id[0] == 'a' ? 100 : 50, ElementType.Normal, 140,
                Attack(Hit, pp: 1, effects: new InflictConditionEffect(InflictedCondition.Burn, 100))));
            await using var host = new BattleServerTestHost(dataSource: source);
            var (a, ra) = await host.ConnectAsync();
            await a.JoinAsync(BattleServerTestHost.Token("m", "pA", botPlayerId: "pBot"), "m");
            await a.SubmitSelectionAsync(["a1", "a2"]);
            await ra.WaitForAsync(r => r.Starts.Count == 1);

            var fainted = new bool[2];
            while (ra.Ends.Count == 0)
            {
                Assert.True(ra.Turns.Count < 100, "battle did not finish");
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
                        try
                        {
                            await a.SubmitMoveAsync(new MoveRequest(Hit));
                        }
                        catch (RpcException e) when (e.StatusCode == StatusCode.FailedPrecondition)
                        {
                            await a.SubmitMoveAsync(new MoveRequest(BattleMoveIds.Struggle));
                        }
                    }
                }
                catch (RpcException e) when (e.StatusCode == StatusCode.FailedPrecondition)
                {
                    // 最後のターンの結果の直後(決着を受け取る前)に送った場合
                }

                await ra.WaitForAsync(r => r.Turns.Count > before || r.Ends.Count > 0);
            }

            Assert.Equal(BattleEndReason.AllFainted, ra.Ends[0].Reason);
            Assert.Contains(ra.Turns.SelectMany(t => t.Events),
                x => x is MoveUsedPayload { PlayerId: "pBot", MoveId: BattleMoveIds.Struggle });
            Assert.Empty(host.Errors);
        }

        private static LoadoutMove Attack(string id, int pp = 10, int priority = 0, params IBattleEffect[] effects) =>
            new(id, new MoveData(ElementType.Normal, MoveCategory.Physical, BasePower: 10, Accuracy: 100, MaxPp: pp)
            {
                Priority = priority,
                Effects = effects,
            });

        private static LoadoutMove Status(string id, params IBattleEffect[] effects) =>
            new(id, new MoveData(ElementType.Normal, MoveCategory.Status, BasePower: 0, Accuracy: 100, MaxPp: 10)
            {
                Effects = effects,
            });

        // 同じ速さは行動順が乱数になるため、両者で速さを変えて作る。
        private static ParticipantLoadout Pachimon(int speed, LoadoutMove move) =>
            Pachimon(speed, ElementType.Normal, 1000, move);

        private static ParticipantLoadout Pachimon(int speed, ElementType type, int hp, LoadoutMove move) =>
            new(1001, new ParticipantStats(50, hp, 100, 100, 100, 100, speed, type, null), [move]);

        private static async Task PlayTurnAsync(TestReceiver receiver, Func<Task> first, Func<Task> second)
        {
            int before = receiver.Turns.Count;
            await first();
            await second();
            await receiver.WaitForAsync(r => r.Turns.Count > before);
        }

        private static async Task<RpcException> AssertFailedPrecondition(Func<Task> action)
        {
            var e = await Assert.ThrowsAsync<RpcException>(action);
            Assert.Equal(StatusCode.FailedPrecondition, e.StatusCode);
            return e;
        }

        // パーティはDummyParticipantDataSourceと同じ形で、選んだ個体の中身だけをテストが決める。
        private sealed class ScriptedDataSource(Func<string, ParticipantLoadout> load) : IParticipantDataSource
        {
            private readonly DummyParticipantDataSource party = new();

            public ITypeChart TypeChart => party.TypeChart;

            public ParticipantStats GetSpeciesStats(int pachimonId) => party.GetSpeciesStats(pachimonId);

            public Task<IReadOnlyList<PartyPachimon>> GetPartyAsync(string playerId) => party.GetPartyAsync(playerId);

            public Task<IReadOnlyList<ParticipantLoadout>?> ResolveAsync(string playerId, IReadOnlyList<string> playerPachimonIds) =>
                Task.FromResult<IReadOnlyList<ParticipantLoadout>?>(playerPachimonIds.Select(load).ToList());
        }
    }
}
