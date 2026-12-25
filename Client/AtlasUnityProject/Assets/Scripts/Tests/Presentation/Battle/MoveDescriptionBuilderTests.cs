using System.IO;
using System.Linq;
using Atlas.MasterData;
using Atlas.MasterData.Enums;
using Atlas.MasterData.Models;
using Atlas.Presentation.Battle;
using MasterMemory;
using NUnit.Framework;

namespace Atlas.Tests.Presentation.Battle
{
    public sealed class MoveDescriptionBuilderTests
    {
        private static MemoryDatabase LoadDatabase() =>
            MasterDataLoader.Load(File.ReadAllBytes("Assets/Addressables/MasterData/masterdata.bytes"));

        [Test]
        public void Build_EveryMoveWithEffects_HasOneSentencePerRow()
        {
            var database = LoadDatabase();
            var rows = database.MoveEffectsDataTable.All.ToLookup(e => e.MoveId);
            Assert.That(rows.Count, Is.GreaterThan(0));

            foreach (var group in rows)
            {
                var move = database.MovesDataTable.FindByMoveId(group.Key);
                var effects = group.OrderBy(e => e.MoveEffectId).ToArray();
                var lines = MoveDescriptionBuilder.Build(move, effects).Split('\n');

                Assert.That(lines.Length, Is.EqualTo(effects.Length + (move.Priority != 0 ? 1 : 0)), move.Name);
                Assert.That(lines, Has.None.Empty, move.Name);
            }
        }

        [TestCase(MoveEffectKind.RaiseCriticalStage, 1, "急所に 当たりやすい。")]
        [TestCase(MoveEffectKind.RaiseCriticalStage, 3, "必ず 急所に 当たる。")]
        [TestCase(MoveEffectKind.HealSelf, 50, "最大HPの50%を 回復する。")]
        [TestCase(MoveEffectKind.Drain, 50, "与えたダメージの50%を 回復する。")]
        [TestCase(MoveEffectKind.Recoil, 33, "与えたダメージの33%を 自分も 受ける。")]
        [TestCase(MoveEffectKind.CrashOnMiss, 50, "外れると 最大HPの50%の ダメージを 受ける。")]
        [TestCase(MoveEffectKind.PaySelfHp, 50, "使うと 最大HPの50%の ダメージを 受ける。")]
        [TestCase(MoveEffectKind.MultiHit, 0, "2〜5回 続けて 当たる。")]
        [TestCase(MoveEffectKind.MultiHit, 2, "2回 続けて 当たる。")]
        [TestCase(MoveEffectKind.DoublePowerIfTargetStatus, 0, "相手が 状態異常だと 威力が 2倍になる。")]
        public void Build_Effect(MoveEffectKind kind, int param, string expected)
        {
            Assert.That(Build(new MoveEffectsData { Effect = kind, Param = param, Chance = 100 }), Is.EqualTo(expected));
        }

        [Test]
        public void Build_ConditionStatAndChance()
        {
            Assert.That(
                Build(new MoveEffectsData
                {
                    Effect = MoveEffectKind.InflictCondition, Chance = 30, Condition = MoveConditionKind.Burn,
                }),
                Is.EqualTo("30%で 相手を やけどにする。"));
            Assert.That(
                Build(new MoveEffectsData
                {
                    Effect = MoveEffectKind.ChangeTargetStat, Param = -1, Chance = 100, Stat = BattleStatKind.Attack,
                }),
                Is.EqualTo("相手の こうげきを 1段階 下げる。"));
            Assert.That(
                Build(new MoveEffectsData
                {
                    Effect = MoveEffectKind.ChangeSelfStat, Param = 2, Chance = 100, Stat = BattleStatKind.SpAttack,
                }),
                Is.EqualTo("自分の とくこうを 2段階 上げる。"));
        }

        [Test]
        public void Build_Priority_ComesFirst()
        {
            var row = new MoveEffectsData { Effect = MoveEffectKind.Protect, Chance = 100 };
            Assert.That(
                MoveDescriptionBuilder.Build(new MovesData { Priority = 4 }, new[] { row }),
                Does.StartWith("優先度 +4\n"));
            Assert.That(
                MoveDescriptionBuilder.Build(new MovesData { Priority = -3 }, new[] { row }),
                Does.StartWith("優先度 -3\n"));
        }

        [Test]
        public void PowerAndAccuracy_ShowDashForZeroPowerAndSureHit()
        {
            var move = new MovesData { BasePower = 0, Accuracy = 100 };
            var sureHit = new MoveEffectsData { Effect = MoveEffectKind.AlwaysHit, Chance = 100 };

            Assert.That(MoveDescriptionBuilder.Power(move), Is.EqualTo("―"));
            Assert.That(MoveDescriptionBuilder.Accuracy(move, new[] { sureHit }), Is.EqualTo("―"));
            Assert.That(MoveDescriptionBuilder.Accuracy(move, new MoveEffectsData[0]), Is.EqualTo("100"));
        }

        private static string Build(MoveEffectsData row) => MoveDescriptionBuilder.Build(new MovesData(), new[] { row });
    }
}
