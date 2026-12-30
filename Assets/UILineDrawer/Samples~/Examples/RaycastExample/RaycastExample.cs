using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Maro.UILineDrawer.Samples.RaycastExample
{
    public class RaycastExample : MonoBehaviour, IPointerEnterHandler, IPointerMoveHandler, IPointerExitHandler
    {
        [SerializeField]
        private UILineDrawer uiLineDrawer;

        [SerializeField]
        private Color colorIdle;

        [SerializeField]
        private Color colorHovered;

        [SerializeField]
        private Text fieldText;

        private void Start()
        {
            uiLineDrawer.color = colorIdle;
        }

        /// <summary>Applies the hover color when the pointer enters the line.</summary>
        public void OnPointerEnter(PointerEventData eventData)
        {
            uiLineDrawer.color = colorHovered;
        }

        /// <summary>Restores the idle color and clears the position readout.</summary>
        public void OnPointerExit(PointerEventData eventData)
        {
            uiLineDrawer.color = colorIdle;
            fieldText.text = "Normalized position: —";
        }

        /// <summary>Displays the spline parameter closest to the pointer.</summary>
        public void OnPointerMove(PointerEventData eventData)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                uiLineDrawer.rectTransform,
                eventData.position,
                eventData.enterEventCamera,
                out var worldPoint
            );
            var t = uiLineDrawer.GetNormalizedPosition(worldPoint);
            fieldText.text = $"Normalized position: {t:F2}";
        }
    }
}