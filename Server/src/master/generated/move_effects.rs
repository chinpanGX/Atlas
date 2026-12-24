// DO NOT EDIT: このファイルは master-data-pipeline によって自動生成されています。
// 直接編集せず、スプレッドシートまたは schema/ 配下の定義を変更してください。

use serde::{Deserialize, Serialize};

use super::move_effect_kind::MoveEffectKind;

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct MoveEffects {
    pub move_effect_id: i32,
    pub move_id: i32,
    pub effect: MoveEffectKind,
    pub param: i32,
}
