using UnityEngine;
using UnityEngine.UI;

/*
 * Затемнение фона вокруг подсвеченной кнопки.
 * Четыре непрозрачные для взгляда полосы закрывают всё, кроме
 * прямоугольника целевой кнопки, поэтому фон затемнён, а сама
 * кнопка остаётся яркой и доступной для нажатия.
 */
public class TutorialDimHole3D : MonoBehaviour
{
    private RectTransform canvasRect;
    private RectTransform top;
    private RectTransform bottom;
    private RectTransform left;
    private RectTransform right;
    private RectTransform target;
    private float padding;
    private Vector2 offset;

    public static TutorialDimHole3D Create(
        RectTransform canvas,
        Color color,
        string objectName = "DimAroundTarget")
    {
        if (canvas == null)
            return null;

        GameObject root = new GameObject(
            objectName,
            typeof(RectTransform));

        root.transform.SetParent(canvas, false);

        RectTransform rootRect =
            root.GetComponent<RectTransform>();

        rootRect.anchorMin = Vector2.zero;
        rootRect.anchorMax = Vector2.one;
        rootRect.offsetMin = Vector2.zero;
        rootRect.offsetMax = Vector2.zero;

        TutorialDimHole3D hole =
            root.AddComponent<TutorialDimHole3D>();

        hole.canvasRect = canvas;
        hole.top = CreateStrip(root.transform, "Top", color);
        hole.bottom = CreateStrip(root.transform, "Bottom", color);
        hole.left = CreateStrip(root.transform, "Left", color);
        hole.right = CreateStrip(root.transform, "Right", color);

        root.SetActive(false);

        return hole;
    }

    private static RectTransform CreateStrip(
        Transform parent,
        string name,
        Color color)
    {
        GameObject go = new GameObject(
            name,
            typeof(RectTransform),
            typeof(Image));

        go.transform.SetParent(parent, false);

        Image image = go.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;

        RectTransform rect =
            go.GetComponent<RectTransform>();

        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.zero;
        rect.pivot = Vector2.zero;

        return rect;
    }

    public void SetVisible(bool visible)
    {
        if (gameObject.activeSelf != visible)
            gameObject.SetActive(visible);
    }

    public void SetHole(
        RectTransform targetRect,
        float holePadding = 8f)
    {
        target = targetRect;
        padding = holePadding;
        offset = Vector2.zero;
        Refresh();
    }

    public void MoveOffset(Vector2 delta)
    {
        offset = delta;
        Refresh();
    }

    private void Refresh()
    {
        if (target == null || canvasRect == null)
            return;

        Vector3[] corners = new Vector3[4];
        target.GetWorldCorners(corners);

        Camera targetCamera = GetTargetCamera(target);

        Vector2 min;
        Vector2 max;

        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            canvasRect,
            RectTransformUtility.WorldToScreenPoint(
                targetCamera,
                corners[0]),
            null,
            out min);

        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            canvasRect,
            RectTransformUtility.WorldToScreenPoint(
                targetCamera,
                corners[2]),
            null,
            out max);

        Rect canvas = canvasRect.rect;

        float xMin = Mathf.Clamp(
            Mathf.Min(min.x, max.x) - padding + offset.x,
            canvas.xMin,
            canvas.xMax);

        float xMax = Mathf.Clamp(
            Mathf.Max(min.x, max.x) + padding + offset.x,
            canvas.xMin,
            canvas.xMax);

        float yMin = Mathf.Clamp(
            Mathf.Min(min.y, max.y) - padding + offset.y,
            canvas.yMin,
            canvas.yMax);

        float yMax = Mathf.Clamp(
            Mathf.Max(min.y, max.y) + padding + offset.y,
            canvas.yMin,
            canvas.yMax);

        SetStrip(top, canvas.xMin, yMax, canvas.xMax, canvas.yMax);
        SetStrip(bottom, canvas.xMin, canvas.yMin, canvas.xMax, yMin);
        SetStrip(left, canvas.xMin, yMin, xMin, yMax);
        SetStrip(right, xMax, yMin, canvas.xMax, yMax);
    }

    private void SetStrip(
        RectTransform strip,
        float xMin,
        float yMin,
        float xMax,
        float yMax)
    {
        if (strip == null)
            return;

        Rect canvas = canvasRect.rect;

        strip.anchoredPosition = new Vector2(
            xMin - canvas.xMin,
            yMin - canvas.yMin);

        strip.sizeDelta = new Vector2(
            Mathf.Max(0f, xMax - xMin),
            Mathf.Max(0f, yMax - yMin));
    }

    private static Camera GetTargetCamera(RectTransform targetRect)
    {
        Canvas canvas =
            targetRect.GetComponentInParent<Canvas>();

        if (canvas == null ||
            canvas.renderMode == RenderMode.ScreenSpaceOverlay)
            return null;

        if (canvas.worldCamera != null)
            return canvas.worldCamera;

        return Camera.main;
    }
}
