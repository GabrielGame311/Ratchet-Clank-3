using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>En menyknapp som ska göra något eget när handkontrollen pekar på den eller trycker kryss.</summary>
public interface IPadMenuItem
{
    void OnPadFocus();
    void OnPadPress();
}

/// <summary>
/// Styr alla menyer med handkontrollen: huvudmenyn, paus, butiken, skeppet och uppdragen. Startar av sig själv, inget behöver läggas i scenen.
/// Vänster spak eller styrkorset flyttar, kryss väljer, cirkel backar och höger spak scrollar. Musen fungerar som förut.
/// Vapenhjulet styrs av QuickSelect.cs.
/// </summary>
[DefaultExecutionOrder(1100)] // Efter spelarens skript, så att trycket som stänger menyn inte blir ett hopp
public class MenuPad : MonoBehaviour
{
    const float FirstRepeat = 0.4f;
    const float NextRepeat = 0.12f;
    const float RefreshTime = 0.25f;
    const float ScrollSpeed = 1.2f;     // Skärmhöjder per sekund
    const float SliderStep = 0.05f;
    const float MouseMoved = 3f;
    static readonly Color FrameColor = new Color(1f, 0.75f, 0.15f, 1f);

    static MenuPad instance;

    /// <summary>Det som är markerat med handkontrollen, annars null.</summary>
    public static Transform Focused { get { return instance != null && instance.current != null ? instance.current.transform : null; } }

    /// <summary>Handkontrollen användes senast, inte mus eller tangentbord.</summary>
    public static bool UsingPad { get; private set; }

    readonly List<Selectable> items = new List<Selectable>();
    readonly List<RaycastResult> hits = new List<RaycastResult>();
    readonly List<Selectable> opened = new List<Selectable>(); // Knappar som öppnat en ny sida, för att komma tillbaka till dem
    readonly Vector3[] corners = new Vector3[4];
    Selectable[] found = new Selectable[64];

    Selectable current;
    Vector2 currentPoint;
    bool hadCurrent;             // Knappen kan ha byggts om, t.ex. efter ett köp
    float refreshTimer, repeatTimer;
    Vector2 lastDirection;
    bool followCurrent;          // Listan scrollar till det valda tills man scrollar själv
    RectTransform frame;
    readonly Image[] edges = new Image[4];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        UsingPad = false;
        Menu.IsMenu = false; // Lever kvar i editorn om man stoppar spelet med menyn öppen
        if (instance != null) return;
        GameObject holder = new GameObject("MenuPad");
        DontDestroyOnLoad(holder);
        instance = holder.AddComponent<MenuPad>();
    }

    /// <summary>En meny är öppen när spelet är pausat, eller när muspekaren är fri och Ratchet inte går att styra.</summary>
    static bool MenuOpen
    {
        get
        {
            if (QuickSelect.IsOpen || IOSController.IosController_ != null) return false;
            if (Menu.IsMenu || Time.timeScale <= 0f) return true;

            RatchetController ratchet = RatchetController.RatchetController_;
            if (ratchet != null && ratchet.isActiveAndEnabled && ratchet.CanMove) return false;
            return Cursor.lockState != CursorLockMode.Locked;
        }
    }

    void Update()
    {
        UpdateDevice();
        if (!UsingPad || !MenuOpen)
        {
            Select(null);
            hadCurrent = false;
            refreshTimer = 0f;
            lastDirection = Vector2.zero;
            return;
        }

        refreshTimer -= Time.unscaledDeltaTime;
        bool valid = IsUsable(current);
        if (!valid || refreshTimer <= 0f)
        {
            Refresh();
            valid = valid && items.Contains(current);
        }
        if (!valid) Select(PickStart());

        // Annars trycker Unitys eget menystöd på samma knapp en gång till
        EventSystem events = EventSystem.current;
        if (events != null && events.currentSelectedGameObject != null) events.SetSelectedGameObject(null);

        PlayerControlls.PlaystationControllsActions pad = GameInput.Pad;
        if (!valid) lastDirection = Direction(pad.Movment.ReadValue<Vector2>()); // Spaken kan ha hållits när menyn öppnades
        if (!valid) repeatTimer = FirstRepeat;
        Navigate(pad.Movment.ReadValue<Vector2>());
        Scroll(GameInput.Look);

        // Första trycket i en ny meny visar bara markeringen, om det finns något att välja mellan
        if ((valid || items.Count == 1) && pad.Jump.WasPressedThisFrame()) Press(current);
        else if (pad.Shoot.WasPressedThisFrame()) Back();
    }

    void LateUpdate()
    {
        if (IsUsable(current))
        {
            currentPoint = ScreenRect((RectTransform)current.transform).center;
            if (followCurrent) ScrollTo(current);
        }
        DrawFrame();
    }

    // --- SENAST ANVÄNDA STYRNING ---

    static void UpdateDevice()
    {
        PlayerControlls.PlaystationControllsActions pad = GameInput.Pad;
        if (pad.Movment.ReadValue<Vector2>().sqrMagnitude > 0.1f || pad.Look.ReadValue<Vector2>().sqrMagnitude > 0.1f
            || pad.Jump.WasPressedThisFrame() || pad.Shoot.WasPressedThisFrame() || pad.Wrench.WasPressedThisFrame()
            || pad.QuickSelect.WasPressedThisFrame() || pad.Menu.WasPressedThisFrame()
            || pad.Crouch.WasPressedThisFrame() || pad.FlipJump.WasPressedThisFrame())
        {
            UsingPad = true;
            return;
        }

        Mouse mouse = Mouse.current;
        Keyboard keyboard = Keyboard.current;
        if ((mouse != null && (mouse.delta.ReadValue().magnitude > MouseMoved || mouse.leftButton.wasPressedThisFrame || mouse.scroll.ReadValue().y != 0f))
            || (keyboard != null && keyboard.anyKey.wasPressedThisFrame))
            UsingPad = false;
    }

    // --- VAD GÅR ATT VÄLJA ---

    static bool IsUsable(Selectable item) { return item != null && item.IsActive() && item.IsInteractable(); }

    void Refresh()
    {
        refreshTimer = RefreshTime;
        items.Clear();

        while (Selectable.allSelectableCount > found.Length) found = new Selectable[found.Length * 2];
        int count = Selectable.AllSelectablesNoAlloc(found);
        for (int i = 0; i < count; i++)
        {
            Selectable item = found[i];
            if (!IsUsable(item) || item is Scrollbar) continue;

            // Livmätare och laddningsmätare är också sliders, men de styr ingenting
            Slider slider = item as Slider;
            if (slider != null && slider.onValueChanged.GetPersistentEventCount() == 0) continue;
            if (IsReachable(item)) items.Add(item);
        }
    }

    /// <summary>Samma sak som musen kan klicka på. Knappar bakom en öppen panel räknas inte.</summary>
    bool IsReachable(Selectable item)
    {
        if (EventSystem.current == null) return true;

        Rect rect = ScreenRect((RectTransform)item.transform);
        ScrollRect scroll = item.GetComponentInParent<ScrollRect>();
        if (scroll != null)
        {
            // Utanför listans kant går den att scrolla fram
            Rect view = ScreenRect(ViewOf(scroll));
            if (!view.Contains(rect.center))
            {
                GameObject inList = TopAt(view.center);
                return inList == null || inList.transform.IsChildOf(scroll.transform);
            }
        }

        if (Hits(item, rect.center)) return true;
        Vector2 step = rect.size * 0.3f;
        return Hits(item, rect.center + new Vector2(-step.x, 0f)) || Hits(item, rect.center + new Vector2(step.x, 0f))
            || Hits(item, rect.center + new Vector2(0f, -step.y)) || Hits(item, rect.center + new Vector2(0f, step.y));
    }

    bool Hits(Selectable item, Vector2 point)
    {
        GameObject top = TopAt(point);
        return top != null && top.transform.IsChildOf(item.transform);
    }

    GameObject TopAt(Vector2 point)
    {
        hits.Clear();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
        return hits.Count > 0 ? hits[0].gameObject : null;
    }

    static RectTransform ViewOf(ScrollRect scroll) { return scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform; }

    Rect ScreenRect(RectTransform rect)
    {
        Canvas canvas = rect.GetComponentInParent<Canvas>();
        if (canvas != null) canvas = canvas.rootCanvas;
        Camera view = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera != null ? canvas.worldCamera : Camera.main;

        rect.GetWorldCorners(corners);
        Vector2 min = RectTransformUtility.WorldToScreenPoint(view, corners[0]);
        Vector2 max = min;
        for (int i = 1; i < 4; i++)
        {
            Vector2 point = RectTransformUtility.WorldToScreenPoint(view, corners[i]);
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    // --- MARKERING ---

    /// <summary>Överst i en ny meny, eller där man var när man backar. Har den valda knappen byggts om tas den som ligger på samma plats.</summary>
    Selectable PickStart()
    {
        bool rebuilt = hadCurrent && !ReferenceEquals(current, null) && current == null;
        opened.RemoveAll(item => item == null);
        for (int i = opened.Count - 1; i >= 0 && !rebuilt; i--)
            if (items.Contains(opened[i])) return opened[i];

        Selectable best = null;
        float lowest = float.MaxValue;
        foreach (Selectable item in items)
        {
            Vector2 center = ScreenRect((RectTransform)item.transform).center;
            float cost = rebuilt ? (center - currentPoint).sqrMagnitude : center.x * 0.3f - center.y;
            if (!rebuilt && item.GetComponentInParent<ScrollRect>() != null) cost -= 100000f; // Listan före Back och Exit
            if (cost >= lowest) continue;
            lowest = cost;
            best = item;
        }
        return best;
    }

    void Select(Selectable item)
    {
        if (ReferenceEquals(item, current)) return;

        // Knappen får samma färg som när musen ligger över den
        PointerEventData data = new PointerEventData(EventSystem.current);
        if (current != null) ExecuteEvents.Execute(current.gameObject, data, ExecuteEvents.pointerExitHandler);
        current = item;
        hadCurrent = item != null;
        followCurrent = item != null;
        if (item == null) return;

        currentPoint = ScreenRect((RectTransform)item.transform).center;
        ExecuteEvents.Execute(item.gameObject, data, ExecuteEvents.pointerEnterHandler);
        IPadMenuItem custom = item.GetComponent<IPadMenuItem>();
        if (custom != null) custom.OnPadFocus();
    }

    static Vector2 Direction(Vector2 stick)
    {
        if (stick.magnitude < 0.5f) return Vector2.zero;
        return Mathf.Abs(stick.x) > Mathf.Abs(stick.y) ? new Vector2(Mathf.Sign(stick.x), 0f) : new Vector2(0f, Mathf.Sign(stick.y));
    }

    void Navigate(Vector2 stick)
    {
        Vector2 direction = Direction(stick);
        if (direction == Vector2.zero || current == null)
        {
            lastDirection = direction;
            return;
        }

        repeatTimer -= Time.unscaledDeltaTime;
        if (direction != lastDirection) repeatTimer = FirstRepeat;
        else if (repeatTimer > 0f) return;
        else repeatTimer = NextRepeat;
        lastDirection = direction;

        Slider slider = current as Slider;
        if (slider != null && direction.x != 0f)
        {
            slider.value += direction.x * (slider.wholeNumbers ? 1f : (slider.maxValue - slider.minValue) * SliderStep);
            return;
        }

        Selectable next = FindNext(direction);
        if (next != null) Select(next);
    }

    Selectable FindNext(Vector2 direction)
    {
        // Hela listan före knapparna runt om den
        ScrollRect scroll = current.GetComponentInParent<ScrollRect>();
        Selectable next = scroll != null ? FindNext(direction, scroll, false) : null;
        if (next == null) next = FindNext(direction, null, false);
        if (next == null && direction.y != 0f) next = FindNext(direction, scroll, true); // Runt från sista till första
        return next;
    }

    Selectable FindNext(Vector2 direction, ScrollRect onlyIn, bool wrap)
    {
        Vector2 from = ScreenRect((RectTransform)current.transform).center;
        Selectable best = null;
        float lowest = float.MaxValue;
        foreach (Selectable item in items)
        {
            if (item == current || !IsUsable(item)) continue;
            if (onlyIn != null && item.GetComponentInParent<ScrollRect>() != onlyIn) continue;

            Vector2 to = ScreenRect((RectTransform)item.transform).center - from;
            float along = Vector2.Dot(to, direction);
            float across = Mathf.Abs(to.x * direction.y) + Mathf.Abs(to.y * direction.x);
            if (wrap ? along >= 0f : along < 2f || along < across * 0.2f) continue;

            float cost = along + across * 2f;
            if (cost >= lowest) continue;
            lowest = cost;
            best = item;
        }
        return best;
    }

    // --- TRYCK ---

    void Press(Selectable item)
    {
        if (!IsUsable(item) || !IsReachable(item)) return;
        refreshTimer = 0f;

        IPadMenuItem custom = item.GetComponent<IPadMenuItem>();
        if (custom != null) custom.OnPadPress();
        else ExecuteEvents.Execute(item.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);

        // Knappen försvann, alltså öppnade den något annat
        opened.Remove(item);
        if (item != null && !item.IsActive() && !IsBack(item, "resume") && !IsBack(item, "back") && !IsBack(item, "exit")) opened.Add(item);
    }

    // SaveExit_Button går till huvudmenyn, den ska man välja själv
    static bool IsBack(Selectable item, string word)
    {
        string label = item.name.ToLowerInvariant();
        return item is Button && (word == "exit" ? label.StartsWith(word) : label.Contains(word));
    }

    void Back()
    {
        GameInput.BlockShoot(); // Cirkel ska inte skjuta när menyn stängts
        refreshTimer = 0f;

        foreach (string name in new[] { "resume", "back", "exit" })
        {
            foreach (Selectable item in items)
            {
                if (item == null || !IsBack(item, name)) continue;
                Press(item);
                return;
            }
        }

        if (VendingMenu.Instance != null && VendingMenu.Instance.isVendingOpen) VendingMenu.Instance.ExitVending();
        else if (Menu.IsMenu)
        {
            Menu menu = FindFirstObjectByType<Menu>();
            if (menu != null) menu.Resume();
        }
    }

    // --- SCROLLA ---

    void Scroll(Vector2 stick)
    {
        if (stick.magnitude < 0.2f) return;

        ScrollRect scroll = current != null ? current.GetComponentInParent<ScrollRect>() : null;
        for (int i = 0; scroll == null && i < items.Count; i++)
            if (items[i] != null) scroll = items[i].GetComponentInParent<ScrollRect>();
        if (scroll == null || scroll.content == null) return;

        RectTransform view = ViewOf(scroll);
        Vector2 hidden = scroll.content.rect.size - view.rect.size;
        Vector2 step = stick * (ScrollSpeed * view.rect.height * Time.unscaledDeltaTime);
        scroll.velocity = Vector2.zero;
        if (scroll.vertical && hidden.y > 1f) scroll.verticalNormalizedPosition = Mathf.Clamp01(scroll.verticalNormalizedPosition + step.y / hidden.y);
        if (scroll.horizontal && hidden.x > 1f) scroll.horizontalNormalizedPosition = Mathf.Clamp01(scroll.horizontalNormalizedPosition + step.x / hidden.x);

        // Markeringen följer med när den valda knappen åker ut ur listan
        Rect seen = ScreenRect(view);
        if (current != null && current.GetComponentInParent<ScrollRect>() == scroll && !seen.Contains(ScreenRect((RectTransform)current.transform).center))
        {
            Selectable nearest = null;
            float lowest = float.MaxValue;
            foreach (Selectable item in items)
            {
                if (!IsUsable(item) || item.GetComponentInParent<ScrollRect>() != scroll) continue;
                Vector2 center = ScreenRect((RectTransform)item.transform).center;
                float distance = (center - currentPoint).sqrMagnitude;
                if (!seen.Contains(center) || distance >= lowest) continue;
                lowest = distance;
                nearest = item;
            }
            if (nearest != null) Select(nearest);
        }
        followCurrent = false;
    }

    /// <summary>Lägger det valda mitt i listan, så långt listan räcker.</summary>
    void ScrollTo(Selectable item)
    {
        ScrollRect scroll = item.GetComponentInParent<ScrollRect>();
        if (scroll == null || scroll.content == null) return;

        RectTransform view = ViewOf(scroll);
        RectTransform rect = (RectTransform)item.transform;
        Vector2 hidden = scroll.content.rect.size - view.rect.size;
        Vector2 offset = (Vector2)view.InverseTransformPoint(rect.TransformPoint(rect.rect.center)) - view.rect.center;
        float blend = 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime);

        if (scroll.vertical && hidden.y > 1f)
        {
            float target = Mathf.Clamp01(scroll.verticalNormalizedPosition + offset.y / hidden.y);
            scroll.verticalNormalizedPosition = Mathf.Lerp(scroll.verticalNormalizedPosition, target, blend);
        }
        if (scroll.horizontal && hidden.x > 1f)
        {
            float target = Mathf.Clamp01(scroll.horizontalNormalizedPosition + offset.x / hidden.x);
            scroll.horizontalNormalizedPosition = Mathf.Lerp(scroll.horizontalNormalizedPosition, target, blend);
        }
    }

    // --- RAMEN RUNT DET VALDA ---

    void DrawFrame()
    {
        bool show = IsUsable(current);
        if (frame == null)
        {
            if (!show) return;
            CreateFrame();
        }
        if (frame.gameObject.activeSelf != show) frame.gameObject.SetActive(show);
        if (!show) return;

        float width = Mathf.Max(2f, Screen.height / 270f);
        Rect rect = ScreenRect((RectTransform)current.transform);
        rect = Rect.MinMaxRect(rect.xMin - width, rect.yMin - width, rect.xMax + width, rect.yMax + width);
        Color color = FrameColor;
        color.a = 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 6f);

        Place(edges[0], new Rect(rect.xMin, rect.yMax - width, rect.width, width), color);
        Place(edges[1], new Rect(rect.xMin, rect.yMin, rect.width, width), color);
        Place(edges[2], new Rect(rect.xMin, rect.yMin, width, rect.height), color);
        Place(edges[3], new Rect(rect.xMax - width, rect.yMin, width, rect.height), color);
    }

    static void Place(Image edge, Rect rect, Color color)
    {
        edge.rectTransform.anchoredPosition = rect.position;
        edge.rectTransform.sizeDelta = rect.size;
        edge.color = color;
    }

    void CreateFrame()
    {
        GameObject holder = new GameObject("Markering", typeof(Canvas));
        holder.transform.SetParent(transform, false);
        Canvas canvas = holder.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;
        frame = (RectTransform)holder.transform;

        for (int i = 0; i < edges.Length; i++)
        {
            GameObject line = new GameObject("Kant", typeof(Image));
            line.transform.SetParent(frame, false);
            edges[i] = line.GetComponent<Image>();
            edges[i].raycastTarget = false;
            edges[i].rectTransform.anchorMin = edges[i].rectTransform.anchorMax = edges[i].rectTransform.pivot = Vector2.zero;
        }
    }
}
