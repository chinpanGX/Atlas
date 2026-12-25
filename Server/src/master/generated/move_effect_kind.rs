// DO NOT EDIT: このファイルは master-data-pipeline によって自動生成されています。
// 直接編集せず、スプレッドシートまたは schema/ 配下の定義を変更してください。

use serde::{Deserialize, Deserializer, Serialize, Serializer};

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum MoveEffectKind {
    RaiseCriticalStage = 1,
    InflictCondition = 2,
    InflictRandomStatus = 3,
    InflictConditionIfRaised = 4,
    ChangeTargetStat = 5,
    ChangeSelfStat = 6,
    RaiseAllSelfStats = 7,
    ResetTargetStats = 8,
    HealSelf = 9,
    Drain = 10,
    Recoil = 11,
    CrashOnMiss = 12,
    PaySelfHp = 13,
    FaintSelf = 14,
    Recharge = 15,
    MultiHit = 16,
    Protect = 17,
    AlwaysHit = 18,
    IgnoreTargetStages = 19,
    UseTargetAttack = 20,
    UsePhysicalDefense = 21,
    SuperEffectiveOnWater = 22,
    ThawBoth = 23,
    ReleaseSelf = 24,
    FirstActionOnly = 25,
    FailIfDamaged = 26,
    BlockedByTypeImmunity = 27,
    DoublePowerIfTargetStatus = 28,
    DoublePowerIfTargetPoisoned = 29,
    DoublePowerIfSelfStatus = 30,
    DoublePowerIfMovingLast = 31,
    DoublePowerIfDamaged = 32,
    DoublePowerIfStatLowered = 33,
    DoublePowerIfLastFailed = 34,
    DoublePowerByChance = 35,
    PowerPerFaintedAlly = 36,
    PowerByTargetHp = 37,
    PowerBySlowness = 38,
    PowerBySpeed = 39,
}

impl Serialize for MoveEffectKind {
    fn serialize<S>(&self, serializer: S) -> Result<S::Ok, S::Error>
    where
        S: Serializer,
    {
        serializer.serialize_i32(*self as i32)
    }
}

impl<'de> Deserialize<'de> for MoveEffectKind {
    fn deserialize<D>(deserializer: D) -> Result<Self, D::Error>
    where
        D: Deserializer<'de>,
    {
        let value = i32::deserialize(deserializer)?;
        match value {
            1 => Ok(MoveEffectKind::RaiseCriticalStage),
            2 => Ok(MoveEffectKind::InflictCondition),
            3 => Ok(MoveEffectKind::InflictRandomStatus),
            4 => Ok(MoveEffectKind::InflictConditionIfRaised),
            5 => Ok(MoveEffectKind::ChangeTargetStat),
            6 => Ok(MoveEffectKind::ChangeSelfStat),
            7 => Ok(MoveEffectKind::RaiseAllSelfStats),
            8 => Ok(MoveEffectKind::ResetTargetStats),
            9 => Ok(MoveEffectKind::HealSelf),
            10 => Ok(MoveEffectKind::Drain),
            11 => Ok(MoveEffectKind::Recoil),
            12 => Ok(MoveEffectKind::CrashOnMiss),
            13 => Ok(MoveEffectKind::PaySelfHp),
            14 => Ok(MoveEffectKind::FaintSelf),
            15 => Ok(MoveEffectKind::Recharge),
            16 => Ok(MoveEffectKind::MultiHit),
            17 => Ok(MoveEffectKind::Protect),
            18 => Ok(MoveEffectKind::AlwaysHit),
            19 => Ok(MoveEffectKind::IgnoreTargetStages),
            20 => Ok(MoveEffectKind::UseTargetAttack),
            21 => Ok(MoveEffectKind::UsePhysicalDefense),
            22 => Ok(MoveEffectKind::SuperEffectiveOnWater),
            23 => Ok(MoveEffectKind::ThawBoth),
            24 => Ok(MoveEffectKind::ReleaseSelf),
            25 => Ok(MoveEffectKind::FirstActionOnly),
            26 => Ok(MoveEffectKind::FailIfDamaged),
            27 => Ok(MoveEffectKind::BlockedByTypeImmunity),
            28 => Ok(MoveEffectKind::DoublePowerIfTargetStatus),
            29 => Ok(MoveEffectKind::DoublePowerIfTargetPoisoned),
            30 => Ok(MoveEffectKind::DoublePowerIfSelfStatus),
            31 => Ok(MoveEffectKind::DoublePowerIfMovingLast),
            32 => Ok(MoveEffectKind::DoublePowerIfDamaged),
            33 => Ok(MoveEffectKind::DoublePowerIfStatLowered),
            34 => Ok(MoveEffectKind::DoublePowerIfLastFailed),
            35 => Ok(MoveEffectKind::DoublePowerByChance),
            36 => Ok(MoveEffectKind::PowerPerFaintedAlly),
            37 => Ok(MoveEffectKind::PowerByTargetHp),
            38 => Ok(MoveEffectKind::PowerBySlowness),
            39 => Ok(MoveEffectKind::PowerBySpeed),
            other => Err(serde::de::Error::custom(format!(
                "unknown MoveEffectKind id: {other}"
            ))),
        }
    }
}
