using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using TMPro;

public class UpgradeInfo : MonoBehaviour
{
    public GameObject UpgradeObj;
    public TMP_Text UpgradeText;
    public static UpgradeInfo UpgradeInfo_;

    // Start is called before the first frame update
    void Start()
    {
        UpgradeInfo_ = GetComponent<UpgradeInfo>();
    }

    private Coroutine hiding;

    /// <summary>Visar texten i fem sekunder.</summary>
    public void Show(string text)
    {
        if (UpgradeText != null) UpgradeText.text = text;
        if (UpgradeObj == null) return;
        UpgradeObj.SetActive(true);
        if (hiding != null) StopCoroutine(hiding);
        hiding = StartCoroutine(Wait());
    }

    IEnumerator Wait()
    {
        yield return new WaitForSeconds(5);

        UpgradeObj.SetActive(false);
        hiding = null;
    }
}
