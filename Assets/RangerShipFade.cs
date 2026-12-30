using UnityEngine;

/// <summary>
/// Svart bild över hela spelet mellan två scener. Den skapas av sig självt när den behövs
/// och försvinner när bilden är tillbaka, så skriptet behöver inte läggas på något.
/// </summary>
public class RangerShipFade : MonoBehaviour
{
    static RangerShipFade screen;

    float black;
    float clearing; // hur mycket svart som försvinner per sekund

    /// <summary>0 = spelet syns som vanligt, 1 = helt svart. Stannar där tills Clear anropas.</summary>
    public static float Black
    {
        get => screen != null ? screen.black : 0f;
        set
        {
            if (screen == null)
            {
                if (value <= 0f) return;
                screen = new GameObject("Ranger ship fade").AddComponent<RangerShipFade>();
            }

            screen.black = Mathf.Clamp01(value);
            screen.clearing = 0f;
        }
    }

    /// <summary>Tonar in bilden igen.</summary>
    public static void Clear(float seconds)
    {
        if (screen != null) screen.clearing = screen.black / Mathf.Max(0.01f, seconds);
    }

    void Update()
    {
        if (clearing <= 0f) return;
        black -= clearing * Time.deltaTime;
        if (black <= 0f) Destroy(gameObject);
    }

    void OnGUI()
    {
        if (black <= 0f || Event.current.type != EventType.Repaint) return;
        GUI.depth = -1000;
        GUI.color = new Color(0f, 0f, 0f, black);
        GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
    }
}
