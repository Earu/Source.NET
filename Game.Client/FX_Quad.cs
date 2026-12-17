using Source;
using Source.Common.MaterialSystem;
using Source.Common.Mathematics;

using System.Numerics;

namespace Game.Client;

[Flags]
public enum FXQuadFlags : uint
{
	BiasScale = 0x0001,
	BiasAlpha = 0x0002,
	ColorFade = 0x0004
}

public struct FXQuadData
{
	public FXQuadFlags Flags;
	public IMaterial? Material;
	public Vector3 Origin;
	public Vector3 Normal;
	public float StartScale;
	public float EndScale;
	public float DieTime;
	public float LifeTime;
	public float StartAlpha;
	public float EndAlpha;
	public Vector3 Color;
	public float Yaw;
	public float DeltaYaw;
	public float ScaleBias;
	public float AlphaBias;

	public FXQuadData() {
		LifeTime = 0.0f;
		DieTime = 0.0f;
		Flags = 0;
	}

	public void SetFlags(FXQuadFlags flags) => Flags |= flags;
	public void SetOrigin(in Vector3 origin) => Origin = origin;
	public void SetNormal(in Vector3 normal) => Normal = normal;
	public void SetScale(float start, float end) { StartScale = start; EndScale = end; }
	public void SetAlpha(float start, float end) { StartAlpha = start; EndAlpha = end; }
	public void SetLifeTime(float lifetime) => DieTime = lifetime;
	public void SetColor(float r, float g, float b) => Color = new(r, g, b);
	public void SetAlphaBias(float bias) => AlphaBias = bias;
	public void SetScaleBias(float bias) => ScaleBias = bias;
	public void SetYaw(float yaw, float delta = 0.0f) { Yaw = yaw; DeltaYaw = delta; }

	public void SetMaterial(ReadOnlySpan<char> shader) {
		Material = materials.FindMaterial(shader, MaterialDefines.TEXTURE_GROUP_CLIENT_EFFECTS);
		Material?.IncrementReferenceCount();
	}
}

public class FXQuad : ClientSideEffect
{
	const string EffectName = "Quad";

	public FXQuadData FXData;

	public FXQuad(in FXQuadData data) : base(EffectName) {
		FXData = data;

		if (data.Material != null) {
			ReadOnlySpan<char> materialName = data.Material.GetName();
			if (!materialName.IsEmpty)
				SetEffectName(new string(materialName));
		}
	}

	public override void Draw(double frametime) {
		Update(frametime);

		float scaleTimePerc, alphaTimePerc;

		if ((FXData.Flags & FXQuadFlags.BiasScale) != 0)
			scaleTimePerc = (float)MathLib.Bias(FXData.LifeTime / FXData.DieTime, FXData.ScaleBias);
		else
			scaleTimePerc = FXData.LifeTime / FXData.DieTime;

		float scale = FXData.StartScale + ((FXData.EndScale - FXData.StartScale) * scaleTimePerc);

		if ((FXData.Flags & FXQuadFlags.BiasAlpha) != 0)
			alphaTimePerc = (float)MathLib.Bias(FXData.LifeTime / FXData.DieTime, FXData.AlphaBias);
		else
			alphaTimePerc = FXData.LifeTime / FXData.DieTime;

		float alpha = FXData.StartAlpha + ((FXData.EndAlpha - FXData.StartAlpha) * alphaTimePerc);
		alpha = Math.Clamp(alpha, 0.0f, 1.0f);

		if (alpha == 0)
			return;

		using MatRenderContextPtr renderContext = new(materials);
		IMesh mesh = renderContext.GetDynamicMesh(true, null, null, FXData.Material)!;

		MeshBuilder meshBuilder = new();
		meshBuilder.Begin(mesh, MaterialPrimitiveType.Quads, 1);

		FXData.Yaw = MathLib.anglemod(FXData.Yaw + (FXData.DeltaYaw * (float)frametime));

		Span<float> color = stackalloc float[4];
		color[0] = FXData.Color.X;
		color[1] = FXData.Color.Y;
		color[2] = FXData.Color.Z;

		if ((FXData.Flags & FXQuadFlags.ColorFade) != 0) {
			color[0] *= alpha;
			color[1] *= alpha;
			color[2] *= alpha;
		}

		color[3] = alpha;

		MathLib.VectorVectors(FXData.Normal, out Vector3 right, out Vector3 up);

		float yaw = MathLib.DEG2RAD(FXData.Yaw);
		float yaw90 = MathLib.DEG2RAD(FXData.Yaw + 90.0f);
		Vector3 rRight = (right * MathF.Cos(yaw)) - (up * MathF.Sin(yaw));
		Vector3 rUp = (right * MathF.Cos(yaw90)) - (up * MathF.Sin(yaw90));

		right = rRight * (scale * 0.5f);
		up = rUp * (scale * 0.5f);

		Vector3 pos = FXData.Origin + right - up;
		meshBuilder.Position3fv(in pos);
		meshBuilder.Normal3fv(in FXData.Normal);
		meshBuilder.TexCoord2f(0, 1.0f, 1.0f);
		meshBuilder.Color4fv(color);
		meshBuilder.AdvanceVertex();

		pos = FXData.Origin - right - up;
		meshBuilder.Position3fv(in pos);
		meshBuilder.Normal3fv(in FXData.Normal);
		meshBuilder.TexCoord2f(0, 0.0f, 1.0f);
		meshBuilder.Color4fv(color);
		meshBuilder.AdvanceVertex();

		pos = FXData.Origin - right + up;
		meshBuilder.Position3fv(in pos);
		meshBuilder.Normal3fv(in FXData.Normal);
		meshBuilder.TexCoord2f(0, 0.0f, 0.0f);
		meshBuilder.Color4fv(color);
		meshBuilder.AdvanceVertex();

		pos = FXData.Origin + right + up;
		meshBuilder.Position3fv(in pos);
		meshBuilder.Normal3fv(in FXData.Normal);
		meshBuilder.TexCoord2f(0, 1.0f, 0.0f);
		meshBuilder.Color4fv(color);
		meshBuilder.AdvanceVertex();

		meshBuilder.End();
		mesh.Draw();
	}

	public override bool IsActive() => FXData.LifeTime < FXData.DieTime;

	public override void Destroy() {
		SetEffectName(EffectName);

		if (FXData.Material != null) {
			FXData.Material.DecrementReferenceCount();
			FXData.Material = null;
		}
	}

	public void Update(double frametime) => FXData.LifeTime += (float)frametime;
}
