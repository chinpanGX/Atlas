using Atlas.Domain;
using Atlas.Presentation.Common;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Atlas.Presentation.Battle
{
    // HPゲージの横の状態異常の枠。色は状態異常で決まるため、背景と文字にはPaletteColorを付けない。
    public sealed class StatusBadgeView : MonoBehaviour
    {
        // 枠を出す間だけ、ゲージの右に空ける幅。
        private const float SpaceWidth = 125f;

        // ゲージとHPの数値をまとめた入れ物。親の幅いっぱいに広げてある。
        [SerializeField] private RectTransform hpBar;
        [SerializeField] private Image background;
        [SerializeField] private TextMeshProUGUI labelText;
        [SerializeField] private PachimonTypePalette typePalette;
        [SerializeField] private UiPalette palette;

        public void Show(StatusCondition status)
        {
            var label = BattleMessageBuilder.StatusLabel(status);
            gameObject.SetActive(label is not null);
            // 枠が無いときに幅を空けたままだと、満タンのゲージが減って見える。
            hpBar.sizeDelta = new Vector2(label is null ? 0f : -SpaceWidth, hpBar.sizeDelta.y);
            if (label is null)
            {
                return;
            }

            background.color = typePalette.Get(BattleMessageBuilder.StatusColorType(status));
            labelText.text = label;
            // 黄や水色の地では、白い文字が読めない。
            labelText.color = palette.Get(status is StatusCondition.Paralysis or StatusCondition.Freeze
                ? UiColorRole.TextOnLight
                : UiColorRole.TextOnDark);
        }
    }
}
