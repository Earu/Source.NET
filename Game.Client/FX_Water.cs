using Game.Shared;

using Source;
using Source.Common;
using Source.Common.Audio;
using Source.Common.Commands;
using Source.Common.Formats.BSP;
using Source.Common.Mathematics;

using System.Numerics;

namespace Game.Client;

public class SplashParticle : SimpleEmitter
{
	float ClipHeight;
	bool UseClipHeight;

	static float DTime;
	static float Decay;

	public SplashParticle(string? debugName) : base(debugName) => UseClipHeight = false;

	public static new SplashParticle Create(string? debugName) => new(debugName);

	protected override float UpdateRoll(SimpleParticle particle, float timeDelta) {
		particle.Roll += particle.RollDelta * timeDelta;

		particle.RollDelta += particle.RollDelta * (timeDelta * -4.0f);

		if (MathF.Abs(particle.RollDelta) < 0.5f)
			particle.RollDelta = (particle.RollDelta > 0.0f) ? 0.5f : -0.5f;

		return particle.Roll;
	}

	protected override void UpdateVelocity(SimpleParticle particle, float timeDelta) {
		if (DTime != timeDelta) {
			DTime = timeDelta;
			float expected = 3.0f;
			Decay = MathF.Exp(MathF.Log(0.0001f) * DTime / expected);
		}

		particle.Velocity *= Decay;
		particle.Velocity.Z -= 800.0f * timeDelta;
	}

	protected override float UpdateAlpha(SimpleParticle particle) {
		if (UseClipHeight) {
			float alpha = particle.StartAlpha / 255.0f;
			return alpha * (float)MathLib.RemapValClamped(particle.Pos.Z, ClipHeight, ClipHeight - (UpdateScale(particle) * 0.5f), 1.0f, 0.0f);
		}

		return (particle.StartAlpha / 255.0f) + ((particle.EndAlpha / 255.0f) - (particle.StartAlpha / 255.0f)) * (particle.Lifetime / particle.DieTime);
	}

	public void SetClipHeight(float clipHeight) {
		UseClipHeight = true;
		ClipHeight = clipHeight;
	}

	public override void SimulateParticles(ParticleSimulateIterator iterator) {
		float timeDelta = iterator.GetTimeDelta();

		SimpleParticle? particle = (SimpleParticle?)iterator.GetFirst();
		while (particle != null) {
			UpdateVelocity(particle, timeDelta);
			particle.Pos += particle.Velocity * timeDelta;

			if (UseClipHeight) {
				if (particle.Pos.Z + UpdateScale(particle) < ClipHeight) {
					iterator.RemoveParticle(particle);
					particle = (SimpleParticle?)iterator.GetNext();
					continue;
				}
			}

			particle.Lifetime += timeDelta;
			UpdateRoll(particle, timeDelta);

			if (particle.Lifetime >= particle.DieTime)
				iterator.RemoveParticle(particle);

			particle = (SimpleParticle?)iterator.GetNext();
		}
	}
}

public class WaterDebrisEffect : SimpleEmitter
{
	public WaterDebrisEffect(string? debugName) : base(debugName) { }

	public static new WaterDebrisEffect Create(string? debugName) => new(debugName);

	protected override float UpdateAlpha(SimpleParticle particle)
		=> (particle.StartAlpha / 255.0f) * MathF.Sin(MathF.PI * (particle.Lifetime / particle.DieTime));
}

public static class FX_Water
{
	const float SPLASH_MIN_SPEED = 50.0f;
	const float SPLASH_MAX_SPEED = 100.0f;

	const float RED_CHANNEL_CONTRIBUTION = 0.30f;
	const float GREEN_CHANNEL_CONTRIBUTION = 0.59f;
	const float BLUE_CHANNEL_CONTRIBUTION = 0.11f;

	static readonly ConVar cl_show_splashes = new("cl_show_splashes", "1");

	static readonly ClientEffectRegistration SplashCallbackReg = new("watersplash", SplashCallback);
	static readonly ClientEffectRegistration GunshotSplashCallbackReg = new("gunshotsplash", GunshotSplashCallback);
	static readonly ClientEffectRegistration RippleCallbackReg = new("waterripple", RippleCallback);

	public static void UTIL_GetNormalizedColorTintAndLuminosity(in Vector3 color, out Vector3 tint, out float luminosity) {
		luminosity = (color.X * RED_CHANNEL_CONTRIBUTION) + (color.Y * GREEN_CHANNEL_CONTRIBUTION) + (color.Z * BLUE_CHANNEL_CONTRIBUTION);

		if (color == Vector3.Zero)
			tint = Vector3.Zero;
		else {
			float maxComponent = MathF.Max(color.X, MathF.Max(color.Y, color.Z));
			tint = color / maxComponent;
		}
	}

	public static void FX_GetSplashLighting(Vector3 position, out Vector3 color, out float luminosity) {
		Vector3 totalColor = engine.GetLightForPoint(position, true);

		UTIL_GetNormalizedColorTintAndLuminosity(totalColor, out color, out luminosity);

		luminosity = MathF.Min(1.0f, luminosity * 4.0f);
		if (luminosity < 0.25f)
			luminosity = 0.25f;

		color = (color * 0.25f) + new Vector3(0.75f, 0.75f, 0.75f);
	}

	public static void FX_WaterRipple(in Vector3 origin, float scale, Vector3? color = null, float lifetime = 1.5f, float alpha = 1) {
		Vector3 rippleColor = color ?? new Vector3(0.8f, 0.8f, 0.75f);

		Vector3 startPos = origin + new Vector3(0, 0, 8);
		Vector3 endPos = origin + new Vector3(0, 0, -64);

		Util.TraceLine(startPos, endPos, Mask.Water, null, CollisionGroup.None, out Trace tr);

		if (tr.Fraction < 1.0f) {
			ClientSideEffectsGlobals.FX_AddQuad(
				tr.EndPos + (tr.Plane.Normal * 0.5f),
				tr.Plane.Normal,
				16.0f * scale,
				128.0f * scale,
				0.7f,
				alpha,
				0.0f,
				0.25f,
				random.RandomFloat(0, 360),
				random.RandomFloat(-16.0f, 16.0f),
				rippleColor,
				lifetime,
				"effects/splashwake1",
				FXQuadFlags.BiasScale | FXQuadFlags.BiasAlpha
			);
		}
	}

	static void EmitSplashSound(in Vector3 origin) {
		LocalPlayerFilter filter = new();

		EmitSound_t ep = new() {
			Channel = (int)SoundEntityChannel.Voice,
			SoundName = "Physics.WaterSplash",
			Volume = 1.0f,
			SoundLevel = SoundLevel.LvlNorm,
			Origin = ref origin
		};

		C_BaseEntity.EmitSound(filter, SOUND_FROM_WORLD, in ep);
	}

	public static void FX_GunshotSplash(in Vector3 origin, in Vector3 normal, float scale) {
		if (!cl_show_splashes.GetBool())
			return;

		FX_GetSplashLighting(origin + (normal * scale), out Vector3 color, out float luminosity);

		float flScale = scale / 8.0f;

		if (flScale > 4.0f)
			flScale = 4.0f;

		TrailParticles sparkEmitter = TrailParticles.Create("splash");
		sparkEmitter.AddRef();

		sparkEmitter.SetSortOrigin(origin);
		sparkEmitter.ParticleCollision.SetGravity(800.0f);
		sparkEmitter.SetFlag(TrailParticles.bitsPARTICLE_TRAIL_VELOCITY_DAMPEN);
		sparkEmitter.SetVelocityDampen(2.0f);
		sparkEmitter.GetBinding().SetBBox(origin - new Vector3(32, 32, 32), origin + new Vector3(32, 32, 32));

		ParticleSubTexture? material = ParticleMgr.Instance.GetPMaterial("effects/splash2");

		float colorRamp;

		for (int i = 0; i < 16 && material != null; i++) {
			Vector3 offset = origin;
			offset.X += random.RandomFloat(-8.0f, 8.0f) * flScale;
			offset.Y += random.RandomFloat(-8.0f, 8.0f) * flScale;

			TrailParticle? tParticle = sparkEmitter.AddParticle<TrailParticle>(material, offset);
			if (tParticle == null)
				break;

			tParticle.Lifetime = 0.0f;
			tParticle.DieTime = random.RandomFloat(0.25f, 0.5f);

			Vector3 offDir = normal + MathLib.RandomVector(-0.8f, 0.8f);

			tParticle.Velocity = offDir * random.RandomFloat(SPLASH_MIN_SPEED * flScale * 3.0f, SPLASH_MAX_SPEED * flScale * 3.0f);
			tParticle.Velocity.Z += random.RandomFloat(32.0f, 64.0f) * flScale;

			tParticle.Width = random.RandomFloat(1.0f, 3.0f);
			tParticle.Length = random.RandomFloat(0.025f, 0.05f);

			colorRamp = random.RandomFloat(0.75f, 1.25f);

			tParticle.Color.R = (byte)(MathF.Min(1.0f, color.X * colorRamp) * 255);
			tParticle.Color.G = (byte)(MathF.Min(1.0f, color.Y * colorRamp) * 255);
			tParticle.Color.B = (byte)(MathF.Min(1.0f, color.Z * colorRamp) * 255);
			tParticle.Color.A = (byte)(luminosity * 255);
		}

		SplashParticle simple = SplashParticle.Create("splish");
		simple.AddRef();

		simple.SetSortOrigin(origin);
		simple.SetClipHeight(origin.Z);
		simple.SetParticleCullRadius(scale * 2.0f);
		simple.GetBinding().SetBBox(origin - new Vector3(32, 32, 32), origin + new Vector3(32, 32, 32));

		for (int i = 0; i < 8 && material != null; i++) {
			SimpleParticle? particle = simple.AddParticle<SimpleParticle>(material, origin);
			if (particle == null)
				break;

			particle.Lifetime = 0.0f;
			particle.DieTime = 2.0f;

			particle.Velocity = MathLib.RandomVector(-0.2f, 0.2f);
			particle.Velocity += normal * random.RandomFloat(4.0f, 6.0f);

			MathLib.VectorNormalize(ref particle.Velocity);

			particle.Velocity *= 50 * flScale * (8 - i);

			colorRamp = random.RandomFloat(0.75f, 1.25f);

			particle.Color0 = (byte)(MathF.Min(1.0f, color.X * colorRamp) * 255.0f);
			particle.Color1 = (byte)(MathF.Min(1.0f, color.Y * colorRamp) * 255.0f);
			particle.Color2 = (byte)(MathF.Min(1.0f, color.Z * colorRamp) * 255.0f);

			particle.StartSize = (byte)(24 * flScale * MathLib.RemapValClamped(i, 7, 0, 1, 0.5f));
			particle.EndSize = (byte)Math.Min(255, particle.StartSize * 2);

			particle.StartAlpha = (byte)(MathLib.RemapValClamped(i, 7, 0, 255, 32) * luminosity);
			particle.EndAlpha = 0;

			particle.Roll = random.RandomInt(0, 360);
			particle.RollDelta = random.RandomFloat(-4.0f, 4.0f);
		}

		FX_WaterRipple(origin, flScale, color, 1.5f, luminosity);

		EmitSplashSound(origin);

		simple.Release();
		sparkEmitter.Release();
	}

	public static void FX_GunshotSlimeSplash(in Vector3 origin, in Vector3 normal, float scale) {
		if (!cl_show_splashes.GetBool())
			return;

		MathLib.VectorAngles(normal, out QAngle angles);

		if (scale < 2.0f)
			ParticleParse.DispatchParticleEffect("slime_splash_01", origin, angles);
		else if (scale < 4.0f)
			ParticleParse.DispatchParticleEffect("slime_splash_02", origin, angles);
		else
			ParticleParse.DispatchParticleEffect("slime_splash_03", origin, angles);

		EmitSplashSound(origin);
	}

	static void SplashCallback(EffectData data) {
		if ((data.Flags & (int)WaterSplashFlags.InSlime) != 0)
			FX_GunshotSlimeSplash(data.Origin, new(0, 0, 1), data.Scale);
		else
			FX_GunshotSplash(data.Origin, new(0, 0, 1), data.Scale);
	}

	static void GunshotSplashCallback(EffectData data) {
		if ((data.Flags & (int)WaterSplashFlags.InSlime) != 0)
			FX_GunshotSlimeSplash(data.Origin, new(0, 0, 1), data.Scale);
		else
			FX_GunshotSplash(data.Origin, new(0, 0, 1), data.Scale);
	}

	static void RippleCallback(EffectData data) {
		float flScale = data.Scale / 8.0f;

		FX_GetSplashLighting(data.Origin + (new Vector3(0, 0, 1) * 4.0f), out Vector3 color, out float luminosity);

		FX_WaterRipple(data.Origin, flScale, color, 1.5f, luminosity);
	}
}
