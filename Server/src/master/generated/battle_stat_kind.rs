// DO NOT EDIT: このファイルは master-data-pipeline によって自動生成されています。
// 直接編集せず、スプレッドシートまたは schema/ 配下の定義を変更してください。

use serde::{Deserialize, Deserializer, Serialize, Serializer};

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum BattleStatKind {
    None = 0,
    Attack = 1,
    Defense = 2,
    SpAttack = 3,
    SpDefense = 4,
    Speed = 5,
    Accuracy = 6,
    Evasion = 7,
}

impl Serialize for BattleStatKind {
    fn serialize<S>(&self, serializer: S) -> Result<S::Ok, S::Error>
    where
        S: Serializer,
    {
        serializer.serialize_i32(*self as i32)
    }
}

impl<'de> Deserialize<'de> for BattleStatKind {
    fn deserialize<D>(deserializer: D) -> Result<Self, D::Error>
    where
        D: Deserializer<'de>,
    {
        let value = i32::deserialize(deserializer)?;
        match value {
            0 => Ok(BattleStatKind::None),
            1 => Ok(BattleStatKind::Attack),
            2 => Ok(BattleStatKind::Defense),
            3 => Ok(BattleStatKind::SpAttack),
            4 => Ok(BattleStatKind::SpDefense),
            5 => Ok(BattleStatKind::Speed),
            6 => Ok(BattleStatKind::Accuracy),
            7 => Ok(BattleStatKind::Evasion),
            other => Err(serde::de::Error::custom(format!(
                "unknown BattleStatKind id: {other}"
            ))),
        }
    }
}
