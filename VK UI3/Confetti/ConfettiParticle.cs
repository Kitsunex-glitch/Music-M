using System.Numerics;
using Windows.Foundation;
using Windows.UI;

namespace VK_UI3.Confetti;

/// <summary>
/// Частица конфетти/снега. Перенесено из DevWinUI (ConfettiParticle).
/// value type — живёт в плотном списке движка без аллокаций на GC.
/// </summary>
internal struct ConfettiParticle
{
    public Vector2 Position;

    public double Wobble;
    public double WobbleSpeed;

    public float Velocity;
    public float Angle2D;

    public float TiltAngle;
    public float TiltSin;
    public float TiltCos;

    public float WobbleX;
    public float WobbleY;

    public Color Color;
    public string Shape;

    public float Tick;
    public int TotalTicks;

    public float Decay;
    public float Drift;
    public float RandomValue;
    public float Gravity;
    public float Scalar;
    public float OvalScalar;

    public float Opacity;

    public bool Flat;
    public bool Initialized;

    public Point Origin;

    /// <summary>Частица отжила свой срок (затухание завершено).</summary>
    public bool IsCompleted => Tick >= TotalTicks;
}
