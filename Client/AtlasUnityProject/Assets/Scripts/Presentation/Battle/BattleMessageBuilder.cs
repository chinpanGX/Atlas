using System;
using System.Collections.Generic;
using Atlas.Domain;
using Atlas.MasterData.Enums;

namespace Atlas.Presentation.Battle
{
    // BattleMessageViewに流す文言。相手側のパチモンには「相手の」を付ける。
    public static class BattleMessageBuilder
    {
        public const string WaitingForOpponent = "相手の 行動を 待っています…";
        public const string WaitingForOpponentSelection = "相手の 選出を 待っています…";
        public const string Missed = "しかし 攻撃は はずれた!";
        public const string Critical = "急所に 当たった!";
        public const string MoveFailed = "しかし うまく 決まらなかった!";
        public const string StruggleName = "わるあがき";
        // 接続の状態(メッセージ枠ではなく画面上部の帯に出す)。
        public const string OpponentDisconnected = "相手の 接続を 待っています…";
        public const string Reconnecting = "再接続しています…";

        public static string MoveUsed(bool isSelf, string pachimonName, string moveName)
        {
            return $"{Owner(isSelf)}{pachimonName}の {moveName}!";
        }

        // 効果が普通の場合は出す文が無いためnull。
        public static string Effectiveness(EffectivenessResult effectiveness, bool targetIsSelf, string targetName)
        {
            return effectiveness switch
            {
                EffectivenessResult.DoubleSuperEffective => "効果は 超バツグンだ!",
                EffectivenessResult.SuperEffective => "効果は バツグンだ!",
                EffectivenessResult.NotVeryEffective => "効果は いまひとつのようだ…",
                EffectivenessResult.DoubleNotVeryEffective => "効果は 超いまひとつのようだ…",
                EffectivenessResult.Immune => $"{Owner(targetIsSelf)}{targetName}には 効果が ないようだ…",
                _ => null,
            };
        }

        public static string Fainted(bool isSelf, string pachimonName)
        {
            return $"{Owner(isSelf)}{pachimonName}は たおれた!";
        }

        public static string SentOut(bool isSelf, string pachimonName)
        {
            return isSelf ? $"ゆけっ! {pachimonName}!" : $"相手は {pachimonName}を くりだした!";
        }

        public static string CouldNotAct(bool isSelf, string pachimonName)
        {
            return $"{Owner(isSelf)}{pachimonName}は 行動できなかった!";
        }

        public static string StatChanged(bool isSelf, string pachimonName, BattleStat stat, int requested, int applied)
        {
            var subject = $"{Owner(isSelf)}{pachimonName}の {StatName(stat)}";
            if (applied == 0)
            {
                return $"{subject}は これ以上 {(requested > 0 ? "上がらない" : "下がらない")}!";
            }

            var change = applied switch
            {
                1 => "上がった",
                2 => "ぐーんと 上がった",
                > 2 => "ぐぐーんと 上がった",
                -1 => "下がった",
                -2 => "がくっと 下がった",
                _ => "がくーんと 下がった",
            };
            return $"{subject}が {change}!";
        }

        public static string StatsReset(bool isSelf, string pachimonName)
        {
            return $"{Owner(isSelf)}{pachimonName}の 能力変化が 消えた!";
        }

        public static string StatusInflicted(bool isSelf, string pachimonName, StatusCondition status)
        {
            var subject = $"{Owner(isSelf)}{pachimonName}は ";
            return status switch
            {
                StatusCondition.Burn => subject + "やけどを 負った!",
                StatusCondition.Paralysis => subject + "まひした!",
                StatusCondition.Poison => subject + "どくを 浴びた!",
                StatusCondition.BadPoison => subject + "もうどくを 浴びた!",
                StatusCondition.Sleep => subject + "眠ってしまった!",
                StatusCondition.Freeze => subject + "凍りついた!",
                _ => null,
            };
        }

        public static string StatusCured(bool isSelf, string pachimonName, StatusCondition status)
        {
            var owner = $"{Owner(isSelf)}{pachimonName}";
            return status switch
            {
                StatusCondition.Sleep => $"{owner}は 目を 覚ました!",
                StatusCondition.Freeze => $"{owner}の 氷が 溶けた!",
                StatusCondition.None => null,
                _ => $"{owner}の 状態異常が 治った!",
            };
        }

        // 効いている間の文があるのは、こんらんだけ。
        public static string VolatileChanged(
            bool isSelf, string pachimonName, VolatileCondition condition, VolatilePhase phase)
        {
            var owner = $"{Owner(isSelf)}{pachimonName}";
            return (condition, phase) switch
            {
                (VolatileCondition.Confusion, VolatilePhase.Started) => $"{owner}は こんらんした!",
                (VolatileCondition.Confusion, VolatilePhase.Active) => $"{owner}は こんらんしている!",
                (VolatileCondition.Confusion, VolatilePhase.Ended) => $"{owner}の こんらんが 解けた!",
                (VolatileCondition.LeechSeed, VolatilePhase.Started) => $"{owner}に 種が 植えつけられた!",
                (VolatileCondition.LeechSeed, VolatilePhase.Ended) => $"{owner}から 種が 外れた!",
                (VolatileCondition.Bind, VolatilePhase.Started) => $"{owner}は しめつけられた!",
                (VolatileCondition.Bind, VolatilePhase.Ended) => $"{owner}は しめつけから 抜け出した!",
                _ => null,
            };
        }

        public static string ActionPrevented(bool isSelf, string pachimonName, ActionPreventionReason reason)
        {
            var subject = $"{Owner(isSelf)}{pachimonName}は ";
            return reason switch
            {
                ActionPreventionReason.Sleep => subject + "眠っている…",
                ActionPreventionReason.Freeze => subject + "凍っていて 動けない!",
                ActionPreventionReason.Flinch => subject + "ひるんで 動けない!",
                ActionPreventionReason.Paralysis => subject + "体が しびれて 動けない!",
                ActionPreventionReason.Recharge => subject + "反動で 動けない!",
                _ => null,
            };
        }

        // 回復する側のやどりぎと、自分が倒れる技などの代償は、HPゲージを動かすだけなのでnull。
        public static string HpChanged(bool isSelf, string pachimonName, HpChangeCause cause)
        {
            var subject = $"{Owner(isSelf)}{pachimonName}は ";
            return cause switch
            {
                HpChangeCause.Burn => subject + "やけどの ダメージを 受けた!",
                HpChangeCause.Poison => subject + "どくの ダメージを 受けた!",
                HpChangeCause.LeechSeed => subject + "種に 体力を 吸われた!",
                HpChangeCause.Bind => subject + "しめつけられて ダメージを 受けた!",
                HpChangeCause.Confusion => subject + "自分を 攻撃してしまった!",
                HpChangeCause.Recoil or HpChangeCause.Struggle => subject + "反動を 受けた!",
                HpChangeCause.Crash => subject + "勢い余って 地面に ぶつかった!",
                HpChangeCause.Drain => subject + "体力を 吸い取った!",
                HpChangeCause.Heal => subject + "体力を 回復した!",
                _ => null,
            };
        }

        public static string Protection(bool isSelf, string pachimonName, bool blocked)
        {
            return $"{Owner(isSelf)}{pachimonName}は {(blocked ? "攻撃を 防いだ" : "身構えた")}!";
        }

        public static string MultiHit(int count)
        {
            return $"{count}回 当たった!";
        }

        // 状態異常の枠に出す短い文字。状態異常が無ければnull。
        public static string StatusLabel(StatusCondition status) => status switch
        {
            StatusCondition.Burn => "やけど",
            StatusCondition.Paralysis => "まひ",
            StatusCondition.Poison => "どく",
            StatusCondition.BadPoison => "もうどく",
            StatusCondition.Sleep => "ねむり",
            StatusCondition.Freeze => "こおり",
            _ => null,
        };

        // 状態異常の枠は、この種類のタイプの色で塗る。
        public static PachimonType StatusColorType(StatusCondition status) => status switch
        {
            StatusCondition.Burn => PachimonType.Fire,
            StatusCondition.Paralysis => PachimonType.Electric,
            StatusCondition.Poison or StatusCondition.BadPoison => PachimonType.Poison,
            StatusCondition.Sleep => PachimonType.Ghost,
            StatusCondition.Freeze => PachimonType.Ice,
            _ => PachimonType.None,
        };

        // 名前の下に出す、場の1体の能力変化と重ねてかかっているもの。何も無ければ空文字。
        public static string ConditionLine(BattleConditions conditions, string playerId)
        {
            var items = new List<string>();
            foreach (BattleStat stat in Enum.GetValues(typeof(BattleStat)))
            {
                var stage = conditions.Stage(playerId, stat);
                if (stage != 0)
                {
                    items.Add($"{StatName(stat)}{stage:+0;-0}");
                }
            }

            if (conditions.Has(playerId, VolatileCondition.Confusion))
            {
                items.Add("こんらん");
            }

            if (conditions.Has(playerId, VolatileCondition.LeechSeed))
            {
                items.Add("やどりぎ");
            }

            if (conditions.Has(playerId, VolatileCondition.Bind))
            {
                items.Add("しめつけ");
            }

            return string.Join(" ", items);
        }

        public static string StatName(BattleStat stat) => stat switch
        {
            BattleStat.Attack => "こうげき",
            BattleStat.Defense => "ぼうぎょ",
            BattleStat.SpAttack => "とくこう",
            BattleStat.SpDefense => "とくぼう",
            BattleStat.Speed => "すばやさ",
            BattleStat.Accuracy => "命中",
            BattleStat.Evasion => "回避",
            _ => throw new ArgumentOutOfRangeException(nameof(stat), stat, null),
        };

        private static string Owner(bool isSelf) => isSelf ? string.Empty : "相手の ";
    }
}
