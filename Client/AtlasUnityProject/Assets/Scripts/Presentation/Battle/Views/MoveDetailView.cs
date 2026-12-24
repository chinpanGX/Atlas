using TMPro;
using UnityEngine;

namespace Atlas.Presentation.Battle
{
    // 技のボタンを長押ししている間だけ出す、技の説明。
    public sealed class MoveDetailView : MonoBehaviour
    {
        [SerializeField] private TextMeshProUGUI nameText;
        [SerializeField] private TextMeshProUGUI powerText;
        [SerializeField] private TextMeshProUGUI accuracyText;
        [SerializeField] private TextMeshProUGUI descriptionText;

        // nullなら隠す。
        public void Show(MoveDetailDto dto)
        {
            gameObject.SetActive(dto is not null);
            if (dto is null)
            {
                return;
            }

            nameText.text = dto.Name;
            powerText.text = $"威力 {dto.PowerText}";
            accuracyText.text = $"命中 {dto.AccuracyText}";
            descriptionText.text = dto.Description;
        }
    }
}
