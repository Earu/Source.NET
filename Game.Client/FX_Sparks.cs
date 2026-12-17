using Source;
using Source.Common.Mathematics;

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Game.Client;

public class TrailParticle : Particle
{
	public Vector3 Velocity;
	public Color Color;
	public float DieTime;
	public float Lifetime;
	public float Length;
	public float Width;
}

public class TrailParticles : SimpleEmitter
{
	public const int bitsPARTICLE_TRAIL_VELOCITY_DAMPEN = 0x00000001;
	public const int bitsPARTICLE_TRAIL_COLLIDE = 0x00000002;
	public const int bitsPARTICLE_TRAIL_FADE = 0x00000004;
	public const int bitsPARTICLE_TRAIL_FADE_IN = 0x00000008;

	public readonly ParticleCollision ParticleCollision = new();

	protected int TrailFlags;
	protected float VelocityDampen;

	public TrailParticles(string? debugName) : base(debugName) {
		TrailFlags = 0;
		VelocityDampen = 0.0f;
	}

	public static new TrailParticles Create(string? debugName) => new(debugName);

	public virtual void Setup(in Vector3 origin, Vector3? direction, float angularSpread, float minSpeed, float maxSpeed, float gravity, float dampen, int flags, bool notCollideable = false) {
		if (!notCollideable)
			SetFlag(flags | bitsPARTICLE_TRAIL_COLLIDE);
		else
			SetFlag(flags);

		ParticleCollision.Setup(origin, direction, angularSpread, minSpeed, maxSpeed, gravity, dampen);
	}

	public void SetFlag(int flags) => TrailFlags |= flags;
	public void SetVelocityDampen(float dampen) => VelocityDampen = dampen;
	public void SetGravity(float gravity) => ParticleCollision.SetGravity(gravity);
	public void SetCollisionDamped(float dampen) => ParticleCollision.SetCollisionDampen(dampen);
	public void SetAngularCollisionDampen(float dampen) => ParticleCollision.SetAngularCollisionDampen(dampen);

	public override void RenderParticles(ParticleRenderIterator iterator) {
		Span<float> color = stackalloc float[4];
		ref Matrix4x4 modelView = ref ParticleMgr.Instance.GetModelView();

		TrailParticle? particle = (TrailParticle?)iterator.GetFirst();
		while (particle != null) {
			float lifePerc = 1.0f - (particle.Lifetime / particle.DieTime);
			float scale = particle.Length * lifePerc;

			if (scale < 0.01f)
				scale = 0.01f;

			ParticleUtil.TransformParticle(in modelView, in particle.Pos, out Vector3 start);
			float sortKey = start.Z;

			MathLib.Vector3DMultiply(in modelView, in particle.Velocity, out Vector3 delta);

			float ramp = 1.0f;

			if (particle.Lifetime <= 0.3 && (TrailFlags & bitsPARTICLE_TRAIL_FADE_IN) != 0)
				ramp = particle.Lifetime;
			else if ((TrailFlags & bitsPARTICLE_TRAIL_FADE) != 0)
				ramp = 1.0f - (particle.Lifetime / particle.DieTime);

			color[0] = particle.Color.R * ramp * (1.0f / 255.0f);
			color[1] = particle.Color.G * ramp * (1.0f / 255.0f);
			color[2] = particle.Color.B * ramp * (1.0f / 255.0f);
			color[3] = particle.Color.A * ramp * (1.0f / 255.0f);

			float length = (particle.Velocity * scale).Length();
			float width = length < particle.Width ? length : particle.Width;

			Vector3 scaledDelta = delta * scale;

			C_Tracer.Tracer_Draw(iterator.GetParticleDraw(), start, scaledDelta, width, color);

			particle = (TrailParticle?)iterator.GetNext(sortKey);
		}
	}

	public override void SimulateParticles(ParticleSimulateIterator iterator) {
		if ((TrailFlags & bitsPARTICLE_TRAIL_COLLIDE) == 0)
			ParticleCollision.ClearActivePlanes();

		TrailParticle? particle = (TrailParticle?)iterator.GetFirst();
		while (particle != null) {
			float timeDelta = iterator.GetTimeDelta();

			Trace trace = default;
			ParticleCollision.MoveParticle(ref particle.Pos, ref particle.Velocity, ref Unsafe.NullRef<float>(), timeDelta, ref trace);

			if ((TrailFlags & bitsPARTICLE_TRAIL_VELOCITY_DAMPEN) != 0) {
				float attenuation = 1.0f - (timeDelta * VelocityDampen);

				if (attenuation < 0.0f)
					attenuation = 0.0f;

				particle.Velocity *= attenuation;
			}

			particle.Lifetime += timeDelta;

			if (particle.Lifetime >= particle.DieTime)
				iterator.RemoveParticle(particle);

			particle = (TrailParticle?)iterator.GetNext();
		}
	}
}
