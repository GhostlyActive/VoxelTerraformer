using System.Numerics;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>What a driver makes of something in the road ahead</summary>
internal enum InTheWay : byte
{
    Nothing,

    /// <summary>Somebody who will move on: a car in traffic, a car rolling past, the player</summary>
    Traffic,

    /// <summary>A car of the traffic that is out of its lane to get round something, and needs room to get back into it</summary>
    GoingRound,

    /// <summary>Something that stays where it is: a wall, a wreck, a hole</summary>
    Obstacle,
}

/// <summary>
/// Getting round things. A car in traffic that finds something in its lane that will not go
/// away pulls out into the lane beside it, if that is free for long enough, drives past and
/// pulls back in. A car on its own, off the streets, has only its eyes: it turns away from
/// what it is heading for. And whatever a car in traffic touches after all ends its time on
/// rails, so that nothing ever drives through anything.
/// </summary>
internal sealed partial class Cars
{
    /// <summary>Metres per second while out of the lane</summary>
    private const float PassingSpeed = 6f;

    /// <summary>Metres aside per metre driven when pulling back into the lane</summary>
    private const float ReturnSlope = 0.45f;

    /// <summary>Metres a car keeps to one that comes towards it in its lane, going round something: room for that one to pull back in</summary>
    private const float RoomForGoingRound = 18f;

    /// <summary>Nothing longer than this is driven round, and the lane of the oncoming traffic has to be free this far beyond it</summary>
    private const float LongestWayRound = 14f;
    private const float OncomingClear = 60f;

    /// <summary>Metres a car on its own looks ahead for something to steer clear of</summary>
    private const float FeelFor = 9f;

    /// <summary>Backing out of where it is stuck: how fast, and for how long at a time</summary>
    private const float ReverseSpeed = 2.5f;
    private const float BackingSeconds = 2.5f;
    private const int BackOutTries = 3;

    /// <summary>
    /// What is in the road at a point, if anything: something solid at the height of a car's
    /// floor, which every car has from end to end, or at the height of its windows, or no road
    /// to drive on. With <paramref name="sides"/> also to either side, where the car's flanks go.
    /// </summary>
    private InTheWay WhatIsAt(Vector2 point, Vector2 facing, bool sides, float sideReach = 0.8f)
    {
        if (_space.IsSolid(new Vector3(point.X, Roads.Level + 0.38f, point.Y), out VoxelBody? body)) return KindOf(body, facing);
        if (_space.IsSolid(new Vector3(point.X, Roads.Level + 0.53f, point.Y), out body)) return KindOf(body, facing);
        if (_space.IsSolid(new Vector3(point.X, Roads.Level + 1.3f, point.Y), out body)) return KindOf(body, facing);
        if (!Carries(point, facing, 0.3f)) return InTheWay.Obstacle;

        if (!sides) return InTheWay.Nothing;

        var right = new Vector2(-facing.Y, facing.X) * sideReach;
        if (_space.IsSolid(new Vector3(point.X + right.X, Roads.Level + 0.53f, point.Y + right.Y), out body)) return KindOf(body, facing);
        if (_space.IsSolid(new Vector3(point.X - right.X, Roads.Level + 0.53f, point.Y - right.Y), out body)) return KindOf(body, facing);

        return InTheWay.Nothing;
    }

    /// <summary>Will it move on, or is it there to stay? Seen by somebody driving along <paramref name="facing"/>.</summary>
    private InTheWay KindOf(VoxelBody? body, Vector2 facing)
    {
        // The world itself, a piece of it put down, anything that is not a car
        if (body == null || !_byBody.TryGetValue(body, out Car? car)) return InTheWay.Obstacle;

        if (car.Route is { } route) return MathF.Abs(route.Aside) > 1f ? InTheWay.GoingRound : InTheWay.Traffic;

        // On its own. One that still moves will be gone in a moment, and so will one that only
        // waits for something, unless it stands facing this way: then its way on is where the
        // one who asks is coming from, and waiting for each other would take for ever.
        CarPhysics physics = car.Physics!;
        if (physics.Velocity.LengthSquared() >= 0.5f * 0.5f) return InTheWay.Traffic;

        Vector3 forward = physics.Forward;
        bool headOn = forward.X * facing.X + forward.Z * facing.Y < -0.3f;
        bool staying = car.GaveUp || !physics.Anatomy.Drives || (physics.Asleep && !car.Holding) || headOn;

        return staying ? InTheWay.Obstacle : InTheWay.Traffic;
    }

    /// <summary>
    /// Is a car in traffic in something solid, nose or flank? Looking ahead keeps that from
    /// happening as a rule; this is for what looking ahead does not see, something narrow
    /// between the spots it looks at. Across the nose it feels every forty centimetres.
    /// </summary>
    private bool Touches(Car car)
    {
        VoxelBody body = car.Body;
        Vector3 forward = Vector3.Transform(Vector3.UnitX, body.Rotation);
        Vector3 right = Vector3.Transform(Vector3.UnitZ, body.Rotation);
        var onTheRoad = new Vector3(body.Position.X, Roads.Level, body.Position.Z);
        float nose = car.HalfLength - 0.15f;

        foreach ((float along, float aside) in stackalloc[]
                 {
                     (nose, 0f), (nose, 0.4f), (nose, -0.4f), (nose, 0.8f), (nose, -0.8f), (0f, 0.85f), (0f, -0.85f),
                 })
        {
            Vector3 point = onTheRoad + forward * along + right * aside;

            if (_space.IsSolid(point + Vector3.UnitY * 0.55f, out _) || _space.IsSolid(point + Vector3.UnitY * 1.1f, out _)) return true;
        }

        return false;
    }

    /// <summary>
    /// Something that will not go away is <paramref name="toIt"/> metres ahead of the bumper.
    /// If it ends soon enough, a lane beside it is free all the way past it, and the car is
    /// back in its own lane before the next crossing, the car sets out to go round it.
    /// </summary>
    private void TryGoRound(Car car, float toIt)
    {
        Route route = car.Route!;
        Leg leg = route.Leg;
        Vector2 direction = Roads.Along(leg.Heading);
        Vector2 right = Roads.RightOf(leg.Heading);
        Vector2 at = route.Lane.At(route.Along, out _);
        float bumper = car.HalfLength;

        _space.Focus(new Vector3(at.X, Roads.Level, at.Y), LookSpots * LookStep + LongestWayRound + OncomingClear + 30f, car.Body);

        // Where it ends: where the car's own lane is free again for a car's length
        float end = -1f;
        int free = 0;
        for (float ahead = toIt + LookStep; ahead <= toIt + LongestWayRound + 3f * LookStep; ahead += LookStep)
        {
            free = WhatIsAt(at + direction * (bumper + ahead), direction, sides: true) == InTheWay.Nothing ? free + 1 : 0;
            if (free < 3) continue;

            end = ahead - 2f * LookStep;
            break;
        }

        // Past it with the tail, where it has an end in sight
        float past = bumper + end + 2f * car.HalfLength + 2f;
        float toLine = route.Lane.Length - route.Along - Roads.LineBefore(leg) - car.HalfLength;

        // With two lanes going its way, the car moves over into the other one and stays there.
        // That takes no more room than moving over does, so it works right up to a crossing,
        // and however long the thing in its lane is.
        if (Roads.LaneCount(leg.From, leg.Heading) == 2)
        {
            float over = leg.Lane == 0 ? 4f : -4f;
            float room = MathF.Min(toIt, toLine) - 1f;
            float alongside = end < 0f ? toIt + LongestWayRound : past + 6f;

            if (room >= MathF.Abs(over) && FreeBeside(car, at, direction, right, over, MathF.Min(alongside, toLine + car.HalfLength)))
            {
                route.Swerve = over;
                route.SwerveUntil = float.MaxValue;
                route.SwerveSlope = Math.Clamp(MathF.Abs(over) / room, 0.4f, 1f);
                route.ChangingTo = 1 - leg.Lane;
                return;
            }
        }

        if (end < 0f) return;

        // Otherwise through the lane of the oncoming traffic, from next to the centre line, and
        // back into its own before the line of the next crossing: nobody drives into a crossing
        // on the wrong side of the road
        if (leg.Lane != 0) return;

        float aside = -2f * Roads.LaneOffset(leg);
        float back = past + MathF.Abs(aside) / ReturnSlope;

        if (back > toLine - 2f) return;
        if (!FreeBeside(car, at, direction, right, aside, back + OncomingClear)) return;

        route.Swerve = aside;
        route.SwerveUntil = route.Along + past;
        route.SwerveSlope = Math.Clamp(MathF.Abs(aside) / MathF.Max(1f, toIt - 1f), 0.4f, 1f);
        route.ChangingTo = null;
    }

    /// <summary>
    /// Is the lane <paramref name="aside"/> metres to the right free, from a little behind the
    /// car to <paramref name="until"/> metres ahead of it? Looked at closely, every half metre:
    /// this is decided once, and a wall a block thick must not slip between two looks.
    /// </summary>
    private bool FreeBeside(Car car, Vector2 at, Vector2 direction, Vector2 right, float aside, float until)
    {
        for (float ahead = -(car.HalfLength + 6f); ahead <= until; ahead += 0.5f)
            if (WhatIsAt(at + direction * ahead + right * aside, direction, sides: true, sideReach: 1f) != InTheWay.Nothing)
                return false;

        return true;
    }

    /// <summary>
    /// The driver of a car on its own that is on no lane: straight on while the way is free, and
    /// otherwise towards the side on which it is free for longer, slowing down. With the nose
    /// against something they back out and turn. Hemmed in on all sides the car stops, and the
    /// driver gives up before long.
    /// </summary>
    private void SteerClear(Car car)
    {
        CarPhysics physics = car.Physics!;
        Vector3 forward = physics.Forward;
        Vector3 up = physics.Up;

        // Bumper height: the middle of a car's grid is 0.9 m above its wheels
        Vector3 eye = car.Body.Position - up * 0.2f;

        // A car that stands on its wheels looks along the ground it stands on, which may slope.
        // One that leans on a cut end or lies on its side looks level, or it would take the
        // ground it points at for a wall.
        if (physics.WheelsDown < 3)
        {
            forward = new Vector3(forward.X, 0f, forward.Z);
            forward = forward.LengthSquared() > 1e-6f ? Vector3.Normalize(forward) : Vector3.UnitX;
            up = Vector3.UnitY;
            eye = physics.Position + up * 0.2f;
        }

        Vector3 right = Vector3.Cross(forward, up);
        _space.Focus(physics.Position, FeelFor + car.HalfLength + 3f, car.Body);

        if (car.Holding) physics.Wake();
        car.Holding = false;

        // Backing out of where it was stuck, for as long as there is room behind
        if (car.Backing > 0f)
        {
            if (FreeAhead(eye, -forward, up, car.HalfLength) > 1.5f)
            {
                physics.Steer = car.BackingSteer;
                physics.TargetSpeed = -ReverseSpeed;
                return;
            }

            car.Backing = 0f;
        }

        // Asleep with the nose against something and room to go: forwards again, to see whether it goes now
        if (physics.Asleep && car.Stuck == 0f) physics.Wake();

        float straight = FreeAhead(eye, forward, up, car.HalfLength);
        if (straight >= FeelFor)
        {
            physics.Steer = 0f;
            physics.TargetSpeed = FreeSpeed;
            return;
        }

        const float spread = 0.52f;
        (float sin, float cos) = MathF.SinCos(spread);
        float toRight = FreeAhead(eye, forward * cos + right * sin, up, car.HalfLength);
        float toLeft = FreeAhead(eye, forward * cos - right * sin, up, car.HalfLength);

        // Once turning one way it keeps to it unless the other is clearly better, or it would weave
        bool goRight = toRight > toLeft + (physics.Steer < 0f ? 1.5f : -1.5f);

        // No way forwards, or the nose is against something and the car has not moved for a
        // second: back out, wheels turned so that the nose comes round to the side that is freer
        bool hemmedIn = MathF.Max(straight, MathF.Max(toRight, toLeft)) < 2.5f;
        if ((hemmedIn || car.Stuck > 1f) && physics.WheelsDown >= 2 && FreeAhead(eye, -forward, up, car.HalfLength) > 3f)
        {
            // The same spot again and again: after a few goes there is no point
            car.BackedOut = Vector3.Distance(car.BackedOutAt, physics.Position) < 3f ? car.BackedOut + 1 : 1;
            car.BackedOutAt = physics.Position;

            if (car.BackedOut > BackOutTries)
            {
                car.GaveUp = true;
                return;
            }

            car.Backing = BackingSeconds;
            car.BackingSteer = goRight ? -0.5f : 0.5f;
            car.Stuck = 0f;
            physics.Steer = car.BackingSteer;
            physics.TargetSpeed = -ReverseSpeed;
            physics.Wake();
            return;
        }

        if (hemmedIn)
        {
            physics.Steer = 0f;
            physics.TargetSpeed = 0f;
            return;
        }

        physics.Steer = goRight ? 0.5f : -0.5f;
        physics.TargetSpeed = Math.Clamp(SpeedToReach(0f, straight - 1.5f), 2f, FreeSpeed);
    }

    /// <summary>Metres from the bumper in a direction until something solid, at the height of the bumper or of the windows</summary>
    private float FreeAhead(Vector3 eye, Vector3 direction, Vector3 up, float halfLength)
    {
        for (float ahead = 1f; ahead < FeelFor; ahead += 1.2f)
        {
            Vector3 point = eye + direction * (halfLength + ahead);
            if (_space.IsSolid(point, out _) || _space.IsSolid(point + up * 0.55f, out _)) return ahead;
        }

        return FeelFor;
    }

    private static float MoveTowards(float value, float target, float step)
        => MathF.Abs(target - value) <= step ? target : value + MathF.Sign(target - value) * step;
}
