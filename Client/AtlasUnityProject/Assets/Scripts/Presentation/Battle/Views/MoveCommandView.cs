using R3;
using TMPro;
using UIPackages.Runtime;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Atlas.Presentation.Battle
{
    // 技パネルの技ボタン1つ分。技名・タイプ・PP(残り/最大)と、場の相手への相性を表示する。
    // 長押しの間は説明を出させる。
    public sealed class MoveCommandView : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        private const float LongPressSeconds = 0.5f;

        [SerializeField] private CommonButton button;
        [SerializeField] private TextMeshProUGUI nameText;
        [SerializeField] private TextMeshProUGUI typeText;
        [SerializeField] private TextMeshProUGUI ppText;
        [SerializeField] private TextMeshProUGUI matchupText;

        private readonly Subject<MoveDetailDto> detailRequested = new();
        private bool hasPp;
        private bool longPressed;
        private MoveDetailDto detail;

        // 説明を出すために押し続けた指を離しても、技は選ばない。
        public Observable<Unit> OnClicked => button.OnClickAsObservable().Where(_ => !longPressed);
        // 出す説明を流す。nullは閉じる。
        public Observable<MoveDetailDto> OnDetailRequested => detailRequested;

        public void OnPointerDown(PointerEventData eventData)
        {
            longPressed = false;
            if (detail is not null)
            {
                Invoke(nameof(ShowDetail), LongPressSeconds);
            }
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            Release();
        }

        // ターンが進んで技の欄が隠れたときは、指を離していなくても閉じる。
        private void OnDisable()
        {
            Release();
        }

        private void ShowDetail()
        {
            longPressed = true;
            detailRequested.OnNext(detail);
        }

        // longPressedは、直後に届くClickを捨てるために次に押すまで残す。
        private void Release()
        {
            CancelInvoke(nameof(ShowDetail));
            if (longPressed)
            {
                detailRequested.OnNext(null);
            }
        }

        public void Refresh(CommandDto command)
        {
            detail = command.Detail;
            nameText.text = command.Name;
            typeText.text = command.TypeName;
            ppText.text = command.IsStruggle ? string.Empty : $"{command.CurrentPp}/{command.MaxPp}";
            matchupText.text = command.MatchupText;
            hasPp = command.IsStruggle || command.CurrentPp > 0;
        }

        // PPが0の技は、入力を受け付ける状態でも押せないままにする(BattleServerはPP0の技を拒否する)。
        public void SetInteractable(bool interactable)
        {
            button.interactable = interactable && hasPp;
        }
    }
}
