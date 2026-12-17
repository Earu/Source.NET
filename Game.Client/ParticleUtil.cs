using Source.Common.MaterialSystem;
using Source.Common.Mathematics;

using System.Numerics;

namespace Game.Client;

public static class ParticleUtil
{
	public static void TransformParticle(in Matrix4x4 mat, in Vector3 vIn, out Vector3 vOut) => MathLib.Vector3DMultiplyPosition(in mat, in vIn, out vOut);

	public static float FLerp(float minVal, float maxVal, float t) => minVal + (maxVal - minVal) * t;

	public static Vector3 VecLerp(in Vector3 minVal, in Vector3 maxVal, float t) => minVal + (maxVal - minVal) * t;

	public static void PhysicallySimulate(ref Vector3 pos, ref Vector3 velocity, in Vector3 acceleration, float timeDelta) {
		pos += (velocity + (acceleration * timeDelta * 0.5f)) * timeDelta;
		velocity += acceleration * timeDelta;
	}

	public static Vector3 GetGravityVector() => new(0, 0, -150);

	static void Color255(in Vector3 color, float alpha, out byte r, out byte g, out byte b, out byte a) {
		r = (byte)MathLib.RoundFloatToInt(color.X);
		g = (byte)MathLib.RoundFloatToInt(color.Y);
		b = (byte)MathLib.RoundFloatToInt(color.Z);
		a = (byte)MathLib.RoundFloatToInt(alpha);
	}

	static void ColorUnit(in Vector3 color, float alpha, out byte r, out byte g, out byte b, out byte a) {
		r = (byte)MathLib.RoundFloatToInt(color.X * 254.9f);
		g = (byte)MathLib.RoundFloatToInt(color.Y * 254.9f);
		b = (byte)MathLib.RoundFloatToInt(color.Z * 254.9f);
		a = (byte)MathLib.RoundFloatToInt(alpha * 254.9f);
	}

	public static void RenderParticle_Color255SizeSpecularTCoord3(ParticleDraw draw, in Vector3 pos, in Vector3 color, float alpha, float size, ReadOnlySpan<byte> specular, float tCoord) {
		if (alpha < 0.5f)
			return;

		ref MeshBuilder builder = ref draw.GetMeshBuilder();
		Color255(color, alpha, out byte r, out byte g, out byte b, out byte a);
		ParticleSubTexture sub = draw.SubTexture!;

		builder.Position3f(pos.X - size, pos.Y - size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord3f(0, sub.TCoordMins.X, sub.TCoordMaxs.Y, tCoord);
		builder.Specular3ubv(specular);
		builder.AdvanceVertex();

		builder.Position3f(pos.X - size, pos.Y + size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord3f(0, sub.TCoordMins.X, sub.TCoordMins.Y, tCoord);
		builder.Specular3ubv(specular);
		builder.AdvanceVertex();

		builder.Position3f(pos.X + size, pos.Y + size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord3f(0, sub.TCoordMaxs.X, sub.TCoordMins.Y, tCoord);
		builder.Specular3ubv(specular);
		builder.AdvanceVertex();

		builder.Position3f(pos.X + size, pos.Y - size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord3f(0, sub.TCoordMaxs.X, sub.TCoordMaxs.Y, tCoord);
		builder.Specular3ubv(specular);
		builder.AdvanceVertex();
	}

	public static void RenderParticle_Color255Size(ParticleDraw draw, in Vector3 pos, in Vector3 color, float alpha, float size) {
		if (alpha < 0.5f)
			return;

		ref MeshBuilder builder = ref draw.GetMeshBuilder();
		Color255(color, alpha, out byte r, out byte g, out byte b, out byte a);
		ParticleSubTexture sub = draw.SubTexture!;

		builder.Position3f(pos.X - size, pos.Y - size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMins.X, sub.TCoordMaxs.Y);
		builder.AdvanceVertex();

		builder.Position3f(pos.X - size, pos.Y + size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMins.X, sub.TCoordMins.Y);
		builder.AdvanceVertex();

		builder.Position3f(pos.X + size, pos.Y + size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMaxs.X, sub.TCoordMins.Y);
		builder.AdvanceVertex();

		builder.Position3f(pos.X + size, pos.Y - size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMaxs.X, sub.TCoordMaxs.Y);
		builder.AdvanceVertex();
	}

	public static void RenderParticle_Color255SizeNormal(ParticleDraw draw, in Vector3 pos, in Vector3 color, float alpha, float size, in Vector3 normal) {
		if (alpha < 0.5f)
			return;

		ref MeshBuilder builder = ref draw.GetMeshBuilder();
		Color255(color, alpha, out byte r, out byte g, out byte b, out byte a);
		ParticleSubTexture sub = draw.SubTexture!;

		builder.Position3f(pos.X - size, pos.Y - size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMins.X, sub.TCoordMaxs.Y);
		builder.Normal3fv(in normal);
		builder.AdvanceVertex();

		builder.Position3f(pos.X - size, pos.Y + size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMins.X, sub.TCoordMins.Y);
		builder.Normal3fv(in normal);
		builder.AdvanceVertex();

		builder.Position3f(pos.X + size, pos.Y + size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMaxs.X, sub.TCoordMins.Y);
		builder.Normal3fv(in normal);
		builder.AdvanceVertex();

		builder.Position3f(pos.X + size, pos.Y - size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMaxs.X, sub.TCoordMaxs.Y);
		builder.Normal3fv(in normal);
		builder.AdvanceVertex();
	}

	public static void RenderParticle_Color255SizeNormalAngle(ParticleDraw draw, in Vector3 pos, in Vector3 color, float alpha, float size, in Vector3 normal, float angle) {
		if (alpha < 0.5f)
			return;

		ref MeshBuilder builder = ref draw.GetMeshBuilder();
		Color255(color, alpha, out byte r, out byte g, out byte b, out byte a);
		ParticleSubTexture sub = draw.SubTexture!;

		float ca = MathF.Cos(angle);
		float sa = MathF.Sin(angle);

		builder.Position3f(pos.X + (-ca + sa) * size, pos.Y + (-sa - ca) * size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMins.X, sub.TCoordMaxs.Y);
		builder.Normal3fv(in normal);
		builder.AdvanceVertex();

		builder.Position3f(pos.X + (-ca - sa) * size, pos.Y + (-sa + ca) * size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMins.X, sub.TCoordMins.Y);
		builder.Normal3fv(in normal);
		builder.AdvanceVertex();

		builder.Position3f(pos.X + (ca - sa) * size, pos.Y + (sa + ca) * size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMaxs.X, sub.TCoordMins.Y);
		builder.Normal3fv(in normal);
		builder.AdvanceVertex();

		builder.Position3f(pos.X + (ca + sa) * size, pos.Y + (sa - ca) * size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMaxs.X, sub.TCoordMaxs.Y);
		builder.Normal3fv(in normal);
		builder.AdvanceVertex();
	}

	public static void RenderParticle_ColorSize(ParticleDraw draw, in Vector3 pos, in Vector3 color, float alpha, float size) {
		if (alpha < 0.001f)
			return;

		ref MeshBuilder builder = ref draw.GetMeshBuilder();
		ColorUnit(color, alpha, out byte r, out byte g, out byte b, out byte a);
		ParticleSubTexture sub = draw.SubTexture!;

		builder.Position3f(pos.X - size, pos.Y - size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMins.X, sub.TCoordMaxs.Y);
		builder.AdvanceVertex();

		builder.Position3f(pos.X - size, pos.Y + size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMins.X, sub.TCoordMins.Y);
		builder.AdvanceVertex();

		builder.Position3f(pos.X + size, pos.Y + size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMaxs.X, sub.TCoordMins.Y);
		builder.AdvanceVertex();

		builder.Position3f(pos.X + size, pos.Y - size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMaxs.X, sub.TCoordMaxs.Y);
		builder.AdvanceVertex();
	}

	public static void RenderParticle_ColorSizeAngle(ParticleDraw draw, in Vector3 pos, in Vector3 color, float alpha, float size, float angle) {
		if (alpha < 0.001f)
			return;

		ref MeshBuilder builder = ref draw.GetMeshBuilder();
		ColorUnit(color, alpha, out byte r, out byte g, out byte b, out byte a);
		ParticleSubTexture sub = draw.SubTexture!;

		MathLib.SinCos(angle, out float sa, out float ca);

		builder.Position3f(pos.X + (-ca + sa) * size, pos.Y + (-sa - ca) * size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMins.X, sub.TCoordMaxs.Y);
		builder.AdvanceVertex();

		builder.Position3f(pos.X + (-ca - sa) * size, pos.Y + (-sa + ca) * size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMins.X, sub.TCoordMins.Y);
		builder.AdvanceVertex();

		builder.Position3f(pos.X + (ca - sa) * size, pos.Y + (sa + ca) * size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMaxs.X, sub.TCoordMins.Y);
		builder.AdvanceVertex();

		builder.Position3f(pos.X + (ca + sa) * size, pos.Y + (sa - ca) * size, pos.Z);
		builder.Color4ub(r, g, b, a);
		builder.TexCoord2f(0, sub.TCoordMaxs.X, sub.TCoordMaxs.Y);
		builder.AdvanceVertex();
	}

	public static void RenderParticle_ColorSizeAngles(ParticleDraw draw, in Vector3 pos, in Vector3 color, float alpha, float size, in QAngle angles) {
		if (alpha < 0.001f)
			return;

		ref MeshBuilder builder = ref draw.GetMeshBuilder();
		ColorUnit(color, alpha, out byte r, out byte g, out byte b, out byte a);
		ParticleSubTexture sub = draw.SubTexture!;

		MathLib.AngleVectors(angles, out Vector3 norm, out Vector3 width, out Vector3 height);

		Vector3 vertex = pos;
		builder.Position3f(vertex.X, vertex.Y, vertex.Z);
		builder.Color4ub(r, g, b, a);
		builder.Normal3f(norm.X, norm.Y, norm.Z);
		builder.TexCoord2f(0, sub.TCoordMins.X, sub.TCoordMaxs.Y);
		builder.AdvanceVertex();

		vertex += width * size;
		builder.Position3f(vertex.X, vertex.Y, vertex.Z);
		builder.Color4ub(r, g, b, a);
		builder.Normal3f(norm.X, norm.Y, norm.Z);
		builder.TexCoord2f(0, sub.TCoordMins.X, sub.TCoordMins.Y);
		builder.AdvanceVertex();

		vertex += height * size;
		builder.Position3f(vertex.X, vertex.Y, vertex.Z);
		builder.Color4ub(r, g, b, a);
		builder.Normal3f(norm.X, norm.Y, norm.Z);
		builder.TexCoord2f(0, sub.TCoordMaxs.X, sub.TCoordMins.Y);
		builder.AdvanceVertex();

		vertex -= width * size;
		builder.Position3f(vertex.X, vertex.Y, vertex.Z);
		builder.Color4ub(r, g, b, a);
		builder.Normal3f(norm.X, norm.Y, norm.Z);
		builder.TexCoord2f(0, sub.TCoordMaxs.X, sub.TCoordMaxs.Y);
		builder.AdvanceVertex();
	}

	public static float GetAlphaDistanceFade(in Vector3 pos, float fadeNearDist, float fadeFarDist) {
		if (-pos.Z > fadeFarDist)
			return 1;
		else if (-pos.Z > fadeNearDist)
			return (-pos.Z - fadeNearDist) / (fadeFarDist - fadeNearDist);
		else
			return 0;
	}

	public static Vector3 WorldGetLightForPoint(in Vector3 pos, bool clamp) => engine.GetLightForPoint(pos, clamp);
}
