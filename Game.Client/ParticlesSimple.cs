using Source.Common.Mathematics;

using System.Numerics;

namespace Game.Client;

public abstract class ParticleEffect : IParticleEffect
{
	protected const int FLAG_ALLOCATED = 1 << 1;
	protected const int FLAG_DONT_REMOVE = 1 << 2;

	protected string? DebugName;
	protected readonly ParticleEffectBinding ParticleEffect_ = new();
	protected Vector3 SortOrigin;
	protected int Flags;
	protected bool Simulate = true;

	int RefCount;

	protected ParticleEffect(string? debugName) {
		DebugName = debugName;
		SortOrigin = Vector3.Zero;
		Flags = FLAG_ALLOCATED;
		RefCount = 0;
		Simulate = true;

		ParticleMgr.Instance.AddEffect(ParticleEffect_, this);
	}

	public void SetSortOrigin(in Vector3 sortOrigin) {
		if (GetBinding().GetAutoUpdateBBox() != 0) {
			if (ParticleEffect_.EnlargeBBoxToContain(sortOrigin))
				SortOrigin = sortOrigin;
		}
		else
			SortOrigin = sortOrigin;
	}

	public ParticleSubTexture? GetPMaterial(ReadOnlySpan<char> name) => ParticleEffect_.FindOrAddMaterial(name);

	public T? AddParticle<T>(ParticleSubTexture material, in Vector3 origin) where T : Particle, new() {
		T? particle = ParticleEffect_.AddParticle<T>(material);
		if (particle == null)
			return null;

		particle.Pos = origin;
		return particle;
	}

	public ParticleEffectBinding GetBinding() => ParticleEffect_;

	public string GetEffectName() => DebugName ?? "";

	public void AddFlags(int flags) => Flags |= flags;
	public void RemoveFlags(int flags) => Flags &= ~flags;

	public void SetDontRemove(bool set) {
		if (set)
			AddFlags(FLAG_DONT_REMOVE);
		else
			RemoveFlags(FLAG_DONT_REMOVE);
	}

	public virtual void SetParticleCullRadius(float radius) => ParticleEffect_.SetParticleCullRadius(radius);

	public virtual void NotifyRemove() {
		if ((Flags & FLAG_ALLOCATED) != 0) {
			Assert(IsReleased() != 0);
			Flags = 0;
			ParticleEffect_.Destroy();
		}
	}

	public virtual ref readonly Vector3 GetSortOrigin() => ref SortOrigin;

	public virtual void NotifyDestroyParticle(Particle particle) {
		if (ParticleEffect_.GetNumActiveParticles() == 0 && IsReleased() != 0 && (Flags & FLAG_ALLOCATED) != 0 && (Flags & FLAG_DONT_REMOVE) == 0)
			ParticleEffect_.SetRemoveFlag();
	}

	public virtual void Update(float timeDelta) { }
	public virtual void StartRender(ref Matrix4x4 effectMatrix) { }

	public void SetDynamicallyAllocated(bool dynamic = true) {
		if (dynamic)
			Flags |= FLAG_ALLOCATED;
		else
			Flags &= ~FLAG_ALLOCATED;
	}

	public virtual bool ShouldSimulate() => Simulate;
	public virtual void SetShouldSimulate(bool sim) => Simulate = sim;

	public abstract void SimulateParticles(ParticleSimulateIterator iterator);
	public abstract void RenderParticles(ParticleRenderIterator iterator);

	protected int IsReleased() => RefCount == 0 ? 1 : 0;

	public void AddRef() => ++RefCount;

	public void Release() {
		Assert(RefCount > 0);
		--RefCount;

		if (RefCount == 0) {
			if ((Flags & FLAG_ALLOCATED) != 0) {
				if (ParticleEffect_.GetNumActiveParticles() == 0)
					ParticleEffect_.SetRemoveFlag();
			}
		}
	}
}

public enum SimpleParticleFlag : byte
{
	WindBlown = 0x1,
	NoVelDecay = 0x2
}

public class SimpleParticle : Particle
{
	public Vector3 Velocity;
	public float Roll;
	public float DieTime;
	public float Lifetime;
	public byte Color0;
	public byte Color1;
	public byte Color2;
	public byte StartAlpha;
	public byte EndAlpha;
	public byte StartSize;
	public byte EndSize;
	public SimpleParticleFlag ParticleFlags;
	public float RollDelta;
}

public class SimpleEmitter : ParticleEffect
{
	const float WIND_ACCEL = 50;

	protected float NearClipMin;
	protected float NearClipMax;

	protected SimpleEmitter(string? debugName = null) : base(debugName) {
		NearClipMin = 16.0f;
		NearClipMax = 64.0f;
	}

	public static SimpleEmitter Create(string? debugName) {
		SimpleEmitter ret = new(debugName);
		ret.SetDynamicallyAllocated(true);
		return ret;
	}

	public void SetNearClip(float nearClipMin, float nearClipMax) {
		NearClipMin = nearClipMin;
		NearClipMax = nearClipMax;
	}

	public void SetDrawBeforeViewModel(bool state = true) => ParticleEffect_.SetDrawBeforeViewModel(state);

	public SimpleParticle? AddSimpleParticle(ParticleSubTexture material, in Vector3 origin, float dieTime = 3, byte size = 10) {
		SimpleParticle? ret = AddParticle<SimpleParticle>(material, origin);
		if (ret != null) {
			ret.Pos = origin;
			ret.Velocity = Vector3.Zero;
			ret.Roll = 0;
			ret.RollDelta = 0;
			ret.Lifetime = 0;
			ret.DieTime = dieTime;
			ret.Color0 = ret.Color1 = ret.Color2 = 0;
			ret.StartAlpha = ret.EndAlpha = 255;
			ret.StartSize = ret.EndSize = size;
			ret.ParticleFlags = 0;
		}

		return ret;
	}

	protected virtual float UpdateAlpha(SimpleParticle particle)
		=> (particle.StartAlpha / 255.0f) + ((particle.EndAlpha / 255.0f) - (particle.StartAlpha / 255.0f)) * (particle.Lifetime / particle.DieTime);

	protected virtual float UpdateScale(SimpleParticle particle)
		=> particle.StartSize + ((float)particle.EndSize - particle.StartSize) * (particle.Lifetime / particle.DieTime);

	protected virtual void UpdateVelocity(SimpleParticle particle, float timeDelta) {
		if ((particle.ParticleFlags & SimpleParticleFlag.WindBlown) == 0)
			return;

		Game.Shared.EnvWindShared.GetWindspeedAtTime((float)gpGlobals.CurTime, out Vector3 wind);

		for (int i = 0; i < 2; i++) {
			if (particle.Velocity[i] < wind[i]) {
				particle.Velocity[i] += timeDelta * WIND_ACCEL;
				if (particle.Velocity[i] > wind[i])
					particle.Velocity[i] = wind[i];
			}
			else if (particle.Velocity[i] > wind[i]) {
				particle.Velocity[i] -= timeDelta * WIND_ACCEL;
				if (particle.Velocity[i] < wind[i])
					particle.Velocity[i] = wind[i];
			}
		}
	}

	protected virtual float UpdateRoll(SimpleParticle particle, float timeDelta) {
		particle.Roll += particle.RollDelta * timeDelta;
		return particle.Roll;
	}

	protected virtual Vector3 UpdateColor(SimpleParticle particle)
		=> new(particle.Color0 / 255.0f, particle.Color1 / 255.0f, particle.Color2 / 255.0f);

	public override void SimulateParticles(ParticleSimulateIterator iterator) {
		float timeDelta = iterator.GetTimeDelta();

		SimpleParticle? particle = (SimpleParticle?)iterator.GetFirst();
		while (particle != null) {
			UpdateVelocity(particle, timeDelta);
			particle.Pos += particle.Velocity * timeDelta;

			particle.Lifetime += timeDelta;
			UpdateRoll(particle, timeDelta);

			if (particle.Lifetime >= particle.DieTime)
				iterator.RemoveParticle(particle);

			particle = (SimpleParticle?)iterator.GetNext();
		}
	}

	public override void RenderParticles(ParticleRenderIterator iterator) {
		SimpleParticle? particle = (SimpleParticle?)iterator.GetFirst();
		while (particle != null) {
			ParticleUtil.TransformParticle(in ParticleMgr.Instance.GetModelView(), in particle.Pos, out Vector3 tPos);
			float sortKey = (int)tPos.Z;

			ParticleUtil.RenderParticle_ColorSizeAngle(
				iterator.GetParticleDraw(),
				tPos,
				UpdateColor(particle),
				UpdateAlpha(particle) * ParticleUtil.GetAlphaDistanceFade(tPos, NearClipMin, NearClipMax),
				UpdateScale(particle),
				particle.Roll
			);

			particle = (SimpleParticle?)iterator.GetNext(sortKey);
		}
	}
}
