using System.Numerics;

namespace Games.InstantCamera;

/// <summary>
/// What the player does at the wheel of a car: the pedals from -1, the foot on the brake, to
/// 1, the foot down on the throttle; the wheel from -1, hard left, to 1; and the handbrake.
///
/// How that reaches the car is here too. The engine pulls towards a speed, so the throttle
/// sets that speed. The brake pedal is the brake while the car rolls forwards and reverse
/// once it stands, as the throttle is the brake while it rolls backwards. And the faster the
/// car goes, the less the front wheels turn: at full lock a tap on the key at speed would
/// throw it off the road.
/// </summary>
internal readonly record struct CarControls(float Pedal, float Wheel, bool Handbrake)
{
    /// <summary>Metres per second with the foot down, forwards and in reverse</summary>
    public const float TopSpeed = 30f;
    public const float ReverseSpeed = 6f;

    /// <summary>Radians the front wheels turn at most, at walking pace</summary>
    private const float FullLock = 0.55f;

    /// <summary>
    /// Metres per second squared the wheel asks of the tyres at most, across the car. They
    /// hold nearly twice that, so a car at the limit of the wheel is not at the limit of its grip.
    /// </summary>
    private const float Cornering = 9f;

    /// <summary>Metres between the axles, near enough for every kind of car</summary>
    private const float Wheelbase = 2.8f;

    /// <summary>Radians per second the front wheels follow the wheel with</summary>
    private const float WheelRate = 2.4f;

    /// <summary>Metres per second below which a car counts as standing, for the pedal that brakes it to turn into the one that drives it</summary>
    private const float Standing = 0.5f;

    public static CarControls None => default;

    /// <summary>Nobody touches anything: the car rolls out against its engine</summary>
    public bool Idle => Pedal == 0f && Wheel == 0f && !Handbrake;

    /// <summary>The player's hands and feet on the car, for one frame</summary>
    public void Apply(CarPhysics physics, float dt)
    {
        float speed = Vector3.Dot(physics.Velocity, physics.Forward);

        float lock_ = MathF.Min(FullLock, MathF.Atan(Wheelbase * Cornering / MathF.Max(speed * speed, 1f)));
        float turned = Math.Clamp(Wheel, -1f, 1f) * lock_;
        float step = WheelRate * dt;

        physics.Steer = MathF.Abs(turned - physics.Steer) <= step ? turned : physics.Steer + MathF.Sign(turned - physics.Steer) * step;

        float pedal = Math.Clamp(Pedal, -1f, 1f);
        bool against = pedal > 0f ? speed < -Standing : pedal < 0f && speed > Standing;

        if (Handbrake || against)
        {
            physics.Powered = false;
            physics.TargetSpeed = 0f;
            physics.Brake = Handbrake ? 1f : MathF.Abs(pedal);
        }
        else
        {
            // With no foot on anything the engine holds the car back, gently: it rolls out on the flat, and on down a hill
            physics.Powered = true;
            physics.TargetSpeed = pedal > 0f ? pedal * TopSpeed : pedal * ReverseSpeed;
            physics.Brake = 0f;
        }

        // A car that has come to rest is woken by whoever wants it to move, not by a hand on the wheel
        if (physics.Asleep && pedal != 0f && !Handbrake) physics.Wake();
    }

    /// <summary>Left standing by the player: engine off, wheels straight, handbrake on</summary>
    public static void Park(CarPhysics physics)
    {
        physics.Powered = false;
        physics.TargetSpeed = 0f;
        physics.Steer = 0f;
        physics.Brake = 1f;
    }
}
