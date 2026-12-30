using UnityEngine;

/// <summary>
/// Tung inbromsning: skeppet bromsar jämnt, glider lite för långt och kommer mjukt tillbaka.
/// Ger sträckan från platsen där bromsningen började, utan hopp i farten.
/// </summary>
public struct DropshipBrake
{
    float speed, stopLength, overshoot, brakeTime, settleTime, time;

    public bool Done => time >= brakeTime + settleTime;

    /// <summary>Så långt före stoppet bromsningen ska börja.</summary>
    public static float Distance(float speed) { return speed * 0.8f; }

    public static DropshipBrake Begin(float speed, float distanceToStop, float overshoot, float settleSpeed)
    {
        DropshipBrake brake = new DropshipBrake();
        brake.speed = Mathf.Max(speed, 1f);
        brake.overshoot = Mathf.Max(overshoot, 0f);
        brake.stopLength = Mathf.Max(distanceToStop, 0f) + brake.overshoot;
        brake.brakeTime = 2f * brake.stopLength / brake.speed;
        brake.settleTime = brake.overshoot > 0f ? 4f / Mathf.Max(settleSpeed, 0.5f) : 0f;
        return brake;
    }

    public float Step(float dt)
    {
        time += dt;
        if (time < brakeTime) return speed * time - speed * time * time / (2f * brakeTime);
        if (settleTime <= 0f) return stopLength;
        return stopLength - overshoot * Mathf.SmoothStep(0f, 1f, (time - brakeTime) / settleTime);
    }
}
