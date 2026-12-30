using UnityEngine;

/// <summary>Spelets animationer till Thyrra-robotarna, omräknade till robotens skelett. Ligger i Resources/ThyrraRobot.asset.</summary>
public class ThyrraRobot : ScriptableObject
{
    public AnimationClip Walk;
    public AnimationClip Run;
    public AnimationClip Shoot;
    [Tooltip("Meter per sekund då fötterna inte glider, vid skalan 1")] public float WalkSpeed = 2f;
    public float RunSpeed = 5f;
    [Tooltip("När i skjutanimationen varje arm börjar ladda")] public float[] Shots = { 0.05f, 1.02f };
    [Tooltip("När fötterna slår i marken i Walk och Run")] public float[] WalkSteps = { 0.42f, 1.51f };
    public float[] RunSteps = { 0.21f, 0.58f };

    static ThyrraRobot loaded;
    public static ThyrraRobot Asset => loaded != null ? loaded : loaded = Resources.Load<ThyrraRobot>("ThyrraRobot");
}
