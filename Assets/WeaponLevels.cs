using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Vapnens utseende per nivå, från spelets gadgets.ps3: V2, V3 och V4 lägger till delar, V5 är en egen modell.
/// Ligger i Resources/WeaponLevels.asset. WeaponsUI och uppgraderingsscenen anropar Show.
/// </summary>
public class WeaponLevels : ScriptableObject
{
    [System.Serializable]
    public class Weapon
    {
        public string[] Names;
        [Tooltip("Delarna för V2, V3 och V4")] public Mesh[] Parts;
        [Tooltip("Modellen för V5")] public Mesh Final;
        public Material[] FinalMaterials;
    }

    public List<Weapon> Weapons = new List<Weapon>();

    const string PartName = "Nivå V";
    static WeaponLevels loaded;

    public static WeaponLevels Asset => loaded != null ? loaded : loaded = Resources.Load<WeaponLevels>("WeaponLevels");

    static Weapon Find(string name)
    {
        if (Asset == null) return null;
        name = name.Replace("(Clone)", "").Trim();
        foreach (Weapon one in Asset.Weapons)
            if (System.Array.IndexOf(one.Names, name) >= 0) return one;
        return null;
    }

    /// <summary>Visar vapnet som det ser ut på nivån. Vapen som inte finns i listan lämnas som de är.</summary>
    public static void Show(GameObject weapon, int level)
    {
        Weapon look = weapon != null ? Find(weapon.name) : null;
        if (look == null) return;

        // Infector har redan sina delar som egna modeller: Mesh2 är V2, Mesh1 är V3 och Mesh3 är V4
        Transform body = weapon.transform, own = Child(weapon.transform, "Mesh0");
        bool final = level > look.Parts.Length + 1 && level >= 5 && look.Final != null;
        if (own != null)
        {
            string[] parts = { "Mesh2", "Mesh1", "Mesh3" };
            for (int i = 0; i < parts.Length; i++)
            {
                Transform part = Child(weapon.transform, parts[i]);
                if (part != null && part.TryGetComponent(out Renderer drawn)) drawn.enabled = !final && level >= i + 2;
            }

            body = own;
        }

        if (!body.TryGetComponent(out Renderer main)) return;
        Transform holder = Holder(body, main);
        if (own == null)
            for (int i = 0; i < look.Parts.Length; i++) Part(holder, main, i + 2, look.Parts[i], null, !final && level >= i + 2);
        Part(holder, main, 5, look.Final, look.FinalMaterials, final);

        // enabled styrs av annat, t.ex. när vapnet göms i en cutscene. forceRenderingOff rör inte det
        main.forceRenderingOff = final;
    }

    static Transform Child(Transform parent, string name)
    {
        foreach (Transform one in parent.GetComponentsInChildren<Transform>(true))
            if (one.name == name) return one;
        return null;
    }

    static Transform Holder(Transform body, Renderer main)
    {
        if (!(main is SkinnedMeshRenderer skin) || skin.bones.Length == 0 || skin.bones[0] == null || skin.sharedMesh == null) return body;
        Transform bone = skin.bones[0], holder = bone.Find("Nivåer");
        if (holder != null) return holder;
        Matrix4x4 bind = skin.sharedMesh.bindposes[0];
        holder = new GameObject("Nivåer") { layer = body.gameObject.layer }.transform;
        holder.SetParent(bone, false);
        holder.SetLocalPositionAndRotation(bind.GetColumn(3), bind.rotation);
        holder.localScale = bind.lossyScale;
        return holder;
    }

    static void Part(Transform holder, Renderer main, int level, Mesh mesh, Material[] materials, bool on)
    {
        Transform part = holder.Find(PartName + level);
        if (part == null)
        {
            if (!on || mesh == null) return;
            part = new GameObject(PartName + level) { layer = main.gameObject.layer }.transform;
            part.SetParent(holder, false);
            part.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var drawn = part.gameObject.AddComponent<MeshRenderer>();
            drawn.sharedMaterials = materials != null && materials.Length > 0 ? materials : new[] { main.sharedMaterial };
            drawn.shadowCastingMode = main.shadowCastingMode;
        }

        part.gameObject.SetActive(on);
    }
}
