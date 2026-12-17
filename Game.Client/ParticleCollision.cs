using Game.Shared;

using Source;
using Source.Common;
using Source.Common.Formats.BSP;
using Source.Common.Mathematics;

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Game.Client;

public class BaseSimpleCollision
{
	protected const int MAX_COLLISION_PLANES = 6;
	protected const float NUM_DISCREET_STEPS = 8.0f;
	protected const float NUM_SIMULATION_SECONDS = 2.0f;
	protected const float COLLISION_EPSILON = 0.01f;

	protected readonly VPlane[] CollisionPlanes = new VPlane[MAX_COLLISION_PLANES];
	protected int ActivePlanes;

	public BaseSimpleCollision() => ClearActivePlanes();

	public static BaseSimpleCollision Create() => new();

	public virtual void Setup(in Vector3 origin, float speed, float gravity) {
		TestForPlane(origin, new(1, 0, 0), speed, gravity);
		TestForPlane(origin, new(-1, 0, 0), speed, gravity);
		TestForPlane(origin, new(0, 1, 0), speed, gravity);
		TestForPlane(origin, new(0, -1, 0), speed, gravity);
		TestForPlane(origin, new(0, 0, 1), speed, gravity);
		TestForPlane(origin, new(0, 0, -1), speed, gravity);
	}

	public virtual void TraceLine(in Vector3 start, in Vector3 end, ref Trace trace, bool coarse = true) {
		for (int i = 0; i < ActivePlanes; i++) {
			if (CollisionPlanes[i].Dist == -1.0f)
				continue;

			float dot1 = CollisionPlanes[i].DistTo(start);
			float dot2 = CollisionPlanes[i].DistTo(end);

			if (dot1 < -COLLISION_EPSILON)
				continue;

			if ((dot1 > COLLISION_EPSILON) == (dot2 > COLLISION_EPSILON))
				continue;

			float t = dot1 / (dot1 - dot2);
			Vector3 intersection = start + (end - start) * t;

			trace.EndPos = intersection;
			trace.Fraction = t - COLLISION_EPSILON;
			trace.Plane.Normal = CollisionPlanes[i].Normal;
			trace.Plane.Dist = CollisionPlanes[i].Dist;

			if (!coarse && trace.Fraction < 1.0f)
				Util.TraceLine(start, end, Mask.SolidBrushOnly, null, CollisionGroup.None, out trace);

			return;
		}

		trace.Plane.Normal = Vector3.Zero;
		trace.Plane.Dist = 0.0f;
		trace.Fraction = 1.0f;
		trace.AllSolid = false;
		trace.StartSolid = false;
		trace.EntHandle = null;
	}

	public void ClearActivePlanes() {
		for (int i = 0; i < MAX_COLLISION_PLANES; i++) {
			CollisionPlanes[i].Dist = -1.0f;
			CollisionPlanes[i].Normal = Vector3.Zero;
		}

		ActivePlanes = 0;
	}

	protected virtual void TestForPlane(in Vector3 start, in Vector3 dir, float speed, float gravity) {
		Vector3 testStart = start;

		float stepTime = NUM_SIMULATION_SECONDS / NUM_DISCREET_STEPS;
		Vector3 stepIncr = dir * (speed * stepTime);
		float gravIncr = gravity * stepTime;

		for (int i = 1; i <= NUM_DISCREET_STEPS; i++) {
			Vector3 testEnd = testStart + stepIncr;
			testEnd.Z -= gravIncr * (0.5f * (stepTime * i) * (stepTime * i));

			Util.TraceLine(testStart, testEnd, Mask.SolidBrushOnly, null, CollisionGroup.None, out Trace tr);

			if (tr.Fraction != 1.0f) {
				ConsiderPlane(in tr.Plane);
				return;
			}

			testStart = testEnd;
		}
	}

	protected virtual void ConsiderPlane(in CollisionPlane plane) {
		for (int i = 0; i < ActivePlanes; i++) {
			if (CollisionPlanes[i].Dist != -1.0f) {
				if (CollisionPlanes[i].Normal == plane.Normal && CollisionPlanes[i].Dist == plane.Dist)
					return;
			}
		}

		if (ActivePlanes >= MAX_COLLISION_PLANES)
			return;

		CollisionPlanes[ActivePlanes].Dist = plane.Dist;
		CollisionPlanes[ActivePlanes].Normal = plane.Normal;
		ActivePlanes++;
	}
}

public class ParticleCollision : BaseSimpleCollision
{
	protected float Gravity;
	protected float CollisionDampen;
	protected float AngularCollisionDampen;

	public ParticleCollision() {
		Gravity = 800.0f;
		CollisionDampen = 0.5f;
		AngularCollisionDampen = 0.25f;

		ClearActivePlanes();
	}

	public static new ParticleCollision Create() => new();

	public virtual void Setup(in Vector3 origin, Vector3? dir, float angularSpread, float minSpeed, float maxSpeed, float gravity, float dampen) {
		Gravity = gravity;
		CollisionDampen = dampen;
		ActivePlanes = 0;

		float speedAvg = (minSpeed + maxSpeed) * 0.5f;

		if (dir == null) {
			TestForPlane(origin, new(1, 0, 0), speedAvg, gravity);
			TestForPlane(origin, new(-1, 0, 0), speedAvg, gravity);
			TestForPlane(origin, new(0, 1, 0), speedAvg, gravity);
			TestForPlane(origin, new(0, -1, 0), speedAvg, gravity);
			TestForPlane(origin, new(0, 0, 1), speedAvg, gravity);
			TestForPlane(origin, new(0, 0, -1), speedAvg, gravity);
			return;
		}

		Vector3 direction = dir.Value;
		MathLib.VectorAngles(direction, out QAngle angles);
		MathLib.AngleVectors(angles, out _, out Vector3 right, out _);

		TestForPlane(origin, direction, speedAvg, gravity);

		Vector3 skewDir = right;
		TestForPlane(origin, skewDir, speedAvg, gravity);

		skewDir *= -1.0f;
		TestForPlane(origin, skewDir, speedAvg, gravity);
	}

	public virtual bool MoveParticle(ref Vector3 origin, ref Vector3 velocity, ref float rollDelta, float timeDelta, ref Trace trace) {
		if (velocity == Vector3.Zero)
			return false;

		velocity.Z -= Gravity * timeDelta;

		Vector3 testPosition = origin + (velocity * timeDelta);

		if (ActivePlanes > 0) {
			TraceLine(origin, testPosition, ref trace);

			if (trace.Fraction != 1.0f) {
				Util.TraceLine(origin, testPosition, Mask.SolidBrushOnly, null, CollisionGroup.None, out trace);

				if (trace.Fraction != 1.0f) {
					if (trace.Plane.Normal.Z >= 0.5f && MathF.Abs(velocity.Z) <= 48.0f) {
						origin += velocity * ((trace.Fraction - COLLISION_EPSILON) * timeDelta);
						velocity = Vector3.Zero;

						if (!Unsafe.IsNullRef(ref rollDelta))
							rollDelta = 0.0f;

						return false;
					}

					origin += velocity * ((trace.Fraction - COLLISION_EPSILON) * timeDelta);

					float proj = Vector3.Dot(velocity, trace.Plane.Normal);
					velocity += trace.Plane.Normal * (-proj * 2.0f);

					velocity *= random.RandomFloat(CollisionDampen - 0.1f, CollisionDampen + 0.1f);

					if (!Unsafe.IsNullRef(ref rollDelta))
						rollDelta *= -0.25f;

					return true;
				}
			}
		}

		origin = testPosition;
		return false;
	}

	public void SetGravity(float gravity) => Gravity = gravity;
	public void SetCollisionDampen(float dampen) => CollisionDampen = dampen;
	public void SetAngularCollisionDampen(float dampen) => AngularCollisionDampen = dampen;
}
