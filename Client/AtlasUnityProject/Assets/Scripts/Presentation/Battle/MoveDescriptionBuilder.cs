using System;
using System.Collections.Generic;
using Atlas.Domain;
using Atlas.MasterData.Enums;
using Atlas.MasterData.Models;

namespace Atlas.Presentation.Battle
{
    // 技の効果の行と優先度から、説明の文を作る。
    public static class MoveDescriptionBuilder
    {
        private const int CertainChance = 100;
        private const string None = "―";

        public static string Power(MovesData move) => move.BasePower == 0 ? None : move.BasePower.ToString();

        public static string Accuracy(MovesData move, IReadOnlyList<MoveEffectsData> effects)
        {
            foreach (var effect in effects)
            {
                if (effect.Effect == MoveEffectKind.AlwaysHit)
                {
                    return None;
                }
            }

            return move.Accuracy.ToString();
        }

        // effectsは、この技の行をmove_effect_idの順に並べたもの。1行が1文になる。
        public static string Build(MovesData move, IReadOnlyList<MoveEffectsData> effects)
        {
            var lines = new List<string>();
            if (move.Priority != 0)
            {
                lines.Add($"優先度 {move.Priority:+0;-0}");
            }

            foreach (var effect in effects)
            {
                var chance = effect.Chance == CertainChance ? string.Empty : $"{effect.Chance}%で ";
                lines.Add(chance + Sentence(effect));
            }

            return string.Join("\n", lines);
        }

        private static string Sentence(MoveEffectsData row) => row.Effect switch
        {
            MoveEffectKind.RaiseCriticalStage => row.Param >= 3 ? "必ず 急所に 当たる。" : "急所に 当たりやすい。",
            MoveEffectKind.InflictCondition => $"相手を {ConditionName(row.Condition)}にする。",
            MoveEffectKind.InflictRandomStatus => "相手を やけど、まひ、こおりの どれかにする。",
            MoveEffectKind.InflictConditionIfRaised =>
                $"このターンに 能力が 上がった 相手を {ConditionName(row.Condition)}にする。",
            MoveEffectKind.ChangeTargetStat => $"相手の {StatName(row.Stat)}を {StageChange(row.Param)}。",
            MoveEffectKind.ChangeSelfStat => $"自分の {StatName(row.Stat)}を {StageChange(row.Param)}。",
            MoveEffectKind.RaiseAllSelfStats => $"自分の 命中と回避を除く 能力を {StageChange(row.Param)}。",
            MoveEffectKind.ResetTargetStats => "相手の 能力変化を すべて 消す。",
            MoveEffectKind.HealSelf => $"最大HPの{row.Param}%を 回復する。",
            MoveEffectKind.Drain => $"与えたダメージの{row.Param}%を 回復する。",
            MoveEffectKind.Recoil => $"与えたダメージの{row.Param}%を 自分も 受ける。",
            MoveEffectKind.CrashOnMiss => $"外れると 最大HPの{row.Param}%の ダメージを 受ける。",
            MoveEffectKind.PaySelfHp => $"使うと 最大HPの{row.Param}%の ダメージを 受ける。",
            MoveEffectKind.FaintSelf => "使うと 自分は たおれる。",
            MoveEffectKind.Recharge => "当たると 次のターンは 動けない。",
            MoveEffectKind.MultiHit => row.Param == 0 ? "2〜5回 続けて 当たる。" : $"{row.Param}回 続けて 当たる。",
            MoveEffectKind.Protect => "そのターンに 受ける技を 防ぐ。",
            MoveEffectKind.AlwaysHit => "必ず 当たる。",
            MoveEffectKind.IgnoreTargetStages => "相手の ぼうぎょ、とくぼう、回避の 能力変化を 無視する。",
            MoveEffectKind.UseTargetAttack => "相手の こうげきで ダメージを 決める。",
            MoveEffectKind.UsePhysicalDefense => "相手の ぼうぎょで ダメージを 決める。",
            MoveEffectKind.SuperEffectiveOnWater => "みずタイプに 2倍で 当たる。",
            MoveEffectKind.ThawBoth => "こおりでも 使え、自分と 当てた相手の こおりを 治す。",
            MoveEffectKind.ReleaseSelf => "自分の やどりぎと しめつけを 消す。",
            MoveEffectKind.FirstActionOnly => "場に出て 最初の ターンしか 成功しない。",
            MoveEffectKind.FailIfDamaged => "このターンに ダメージを 受けていると 失敗する。",
            MoveEffectKind.BlockedByTypeImmunity => "相性で 効果がない 相手には 効かない。",
            MoveEffectKind.DoublePowerIfTargetStatus => DoublePower("相手が 状態異常だ"),
            MoveEffectKind.DoublePowerIfTargetPoisoned => DoublePower("相手が どくか もうどくだ"),
            MoveEffectKind.DoublePowerIfSelfStatus => DoublePower("自分が やけど、まひ、どく、もうどくだ"),
            MoveEffectKind.DoublePowerIfMovingLast => DoublePower("相手より 後に 行動する"),
            MoveEffectKind.DoublePowerIfDamaged => DoublePower("このターンに ダメージを 受けている"),
            MoveEffectKind.DoublePowerIfStatLowered => DoublePower("このターンに 能力が 下がっている"),
            MoveEffectKind.DoublePowerIfLastFailed => DoublePower("前の技が 失敗している"),
            // 確率は文の前に付く。
            MoveEffectKind.DoublePowerByChance => "威力が 2倍になる。",
            MoveEffectKind.PowerPerFaintedAlly => $"たおれた味方 1体ごとに 威力が {row.Param}上がる。",
            MoveEffectKind.PowerByTargetHp => "相手の 残りHPが 多いほど 威力が 上がる。",
            MoveEffectKind.PowerBySlowness => "自分が 相手より 遅いほど 威力が 上がる。",
            MoveEffectKind.PowerBySpeed => "自分が 相手より 速いほど 威力が 上がる。",
            _ => throw new ArgumentOutOfRangeException(nameof(row), row.Effect, null),
        };

        private static string DoublePower(string condition) => $"{condition}と 威力が 2倍になる。";

        private static string StageChange(int stages) => $"{Math.Abs(stages)}段階 {(stages > 0 ? "上げる" : "下げる")}";

        private static string StatName(BattleStatKind stat) =>
            BattleMessageBuilder.StatName((BattleStat)Enum.Parse(typeof(BattleStat), stat.ToString()));

        private static string ConditionName(MoveConditionKind condition) => condition switch
        {
            MoveConditionKind.Burn => BattleMessageBuilder.StatusLabel(StatusCondition.Burn),
            MoveConditionKind.Paralysis => BattleMessageBuilder.StatusLabel(StatusCondition.Paralysis),
            MoveConditionKind.Poison => BattleMessageBuilder.StatusLabel(StatusCondition.Poison),
            MoveConditionKind.BadPoison => BattleMessageBuilder.StatusLabel(StatusCondition.BadPoison),
            MoveConditionKind.Sleep => BattleMessageBuilder.StatusLabel(StatusCondition.Sleep),
            MoveConditionKind.Freeze => BattleMessageBuilder.StatusLabel(StatusCondition.Freeze),
            MoveConditionKind.Confusion => "こんらん",
            MoveConditionKind.Flinch => "ひるみ",
            MoveConditionKind.LeechSeed => "やどりぎ",
            MoveConditionKind.Bind => "しめつけ",
            _ => throw new ArgumentOutOfRangeException(nameof(condition), condition, null),
        };
    }
}
