using System;
using System.Collections.Generic;
using Atlas.Domain;

namespace Atlas.Presentation.Battle
{
    // 両者の状態異常(選出枠ごと)と、場の1体の段階・重ねてかかるもの。
    public sealed class BattleConditions
    {
        private readonly Dictionary<string, Side> sides = new();

        public BattleConditions(BattleStartPayload payload)
        {
            Add(payload.Self);
            Add(payload.Opponent);
        }

        public StatusCondition Status(string playerId, int partyIndex) => sides[playerId].Statuses[partyIndex];

        public int Stage(string playerId, BattleStat stat) => sides[playerId].Stages[(int)stat];

        public bool Has(string playerId, VolatileCondition condition) => sides[playerId].Volatiles.Contains(condition);

        public void Apply(BattleEvent battleEvent)
        {
            var side = sides[battleEvent.PlayerId];
            switch (battleEvent)
            {
                case StatChangedEvent e:
                    side.Stages[(int)e.Stat] = e.Stage;
                    break;
                case StatsResetEvent:
                    Array.Clear(side.Stages, 0, side.Stages.Length);
                    break;
                case StatusInflictedEvent e:
                    side.Statuses[e.PartyIndex] = e.Status;
                    break;
                case StatusCuredEvent e:
                    side.Statuses[e.PartyIndex] = StatusCondition.None;
                    break;
                case VolatileChangedEvent e when e.Phase == VolatilePhase.Ended:
                    side.Volatiles.Remove(e.Condition);
                    break;
                case VolatileChangedEvent e:
                    side.Volatiles.Add(e.Condition);
                    break;
                // 段階と重ねてかかるものは場の1体のものなので、場を離れたら消す。状態異常は枠に残る。
                case SwitchedInEvent:
                case FaintedEvent:
                    Array.Clear(side.Stages, 0, side.Stages.Length);
                    side.Volatiles.Clear();
                    break;
            }
        }

        private void Add(ParticipantSnapshot snapshot)
        {
            var side = new Side(snapshot.SelectedPachimon.Length);
            for (var i = 0; i < side.Statuses.Length; i++)
            {
                // 未公開の枠は状態が届かない。
                side.Statuses[i] = snapshot.SelectedPachimon[i].State?.Status ?? StatusCondition.None;
            }

            Array.Copy(snapshot.StatStages, side.Stages, snapshot.StatStages.Length);
            side.Volatiles.UnionWith(snapshot.Volatiles);
            sides.Add(snapshot.PlayerId, side);
        }

        private sealed class Side
        {
            public readonly StatusCondition[] Statuses;
            public readonly int[] Stages = new int[Enum.GetValues(typeof(BattleStat)).Length];
            public readonly HashSet<VolatileCondition> Volatiles = new();

            public Side(int slotCount)
            {
                Statuses = new StatusCondition[slotCount];
            }
        }
    }
}
