// DO NOT EDIT: このファイルは master-data-pipeline によって自動生成されています。
// 直接編集せず、スプレッドシートまたは schema/ 配下の定義を変更してください。

use serde::{Deserialize, Deserializer, Serialize, Serializer};

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum MoveConditionKind {
    None = 0,
    Burn = 1,
    Paralysis = 2,
    Poison = 3,
    BadPoison = 4,
    Sleep = 5,
    Freeze = 6,
    Confusion = 7,
    Flinch = 8,
    LeechSeed = 9,
    Bind = 10,
}

impl Serialize for MoveConditionKind {
    fn serialize<S>(&self, serializer: S) -> Result<S::Ok, S::Error>
    where
        S: Serializer,
    {
        serializer.serialize_i32(*self as i32)
    }
}

impl<'de> Deserialize<'de> for MoveConditionKind {
    fn deserialize<D>(deserializer: D) -> Result<Self, D::Error>
    where
        D: Deserializer<'de>,
    {
        let value = i32::deserialize(deserializer)?;
        match value {
            0 => Ok(MoveConditionKind::None),
            1 => Ok(MoveConditionKind::Burn),
            2 => Ok(MoveConditionKind::Paralysis),
            3 => Ok(MoveConditionKind::Poison),
            4 => Ok(MoveConditionKind::BadPoison),
            5 => Ok(MoveConditionKind::Sleep),
            6 => Ok(MoveConditionKind::Freeze),
            7 => Ok(MoveConditionKind::Confusion),
            8 => Ok(MoveConditionKind::Flinch),
            9 => Ok(MoveConditionKind::LeechSeed),
            10 => Ok(MoveConditionKind::Bind),
            other => Err(serde::de::Error::custom(format!(
                "unknown MoveConditionKind id: {other}"
            ))),
        }
    }
}
