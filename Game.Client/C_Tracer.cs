using Source.Common.MaterialSystem;

using System.Numerics;

namespace Game.Client;

public static class C_Tracer
{
	static bool ClipTracer(in Vector3 start, in Vector3 delta, out Vector3 clippedStart, out Vector3 clippedDelta) {
		clippedStart = default;
		clippedDelta = default;

		float dist1 = -start.Z;
		float dist2 = dist1 - delta.Z;

		if (dist1 <= 0 && dist2 <= 0)
			return true;

		clippedStart = start;
		clippedDelta = delta;

		if (dist1 <= 0 || dist2 <= 0) {
			float fraction = dist2 - dist1;

			if (fraction < 1e-3 && fraction > -1e-3)
				return true;

			fraction = -dist1 / fraction;

			if (dist1 <= 0)
				clippedStart = start + delta * fraction;
			else
				clippedDelta = delta * fraction;
		}

		return false;
	}

	public static bool Tracer_ComputeVerts(in Vector3 start, in Vector3 delta, float width, Span<Vector3> verts) {
		if (ClipTracer(start, delta, out Vector3 clippedStart, out Vector3 clippedDelta))
			return false;

		Vector3 normal = Vector3.Cross(clippedDelta, clippedStart);

		float sqLength = Vector3.Dot(normal, normal);
		if (sqLength < 1e-3)
			return false;

		normal *= 0.5f * width / MathF.Sqrt(sqLength);

		verts[0] = clippedStart - normal;
		verts[1] = clippedStart + normal;
		verts[2] = verts[0] + clippedDelta;
		verts[3] = verts[1] + clippedDelta;

		return true;
	}

	public static void Tracer_Draw(ref MeshBuilder meshBuilder, in Vector3 start, in Vector3 delta, float width, ReadOnlySpan<float> color, float startV = 0.0f, float endV = 1.0f) {
		Span<Vector3> verts = stackalloc Vector3[4];
		if (!Tracer_ComputeVerts(start, delta, width, verts))
			return;

		meshBuilder.Position3f(verts[0].X, verts[0].Y, verts[0].Z);
		meshBuilder.TexCoord2f(0, 0.0f, startV);
		if (!color.IsEmpty)
			meshBuilder.Color4fv(color);
		else
			meshBuilder.Color4ub(255, 255, 255, 255);
		meshBuilder.AdvanceVertex();

		meshBuilder.Position3f(verts[1].X, verts[1].Y, verts[1].Z);
		meshBuilder.TexCoord2f(0, 1.0f, startV);
		if (!color.IsEmpty)
			meshBuilder.Color4fv(color);
		else
			meshBuilder.Color4ub(255, 255, 255, 255);
		meshBuilder.AdvanceVertex();

		meshBuilder.Position3f(verts[3].X, verts[3].Y, verts[3].Z);
		meshBuilder.TexCoord2f(0, 1.0f, endV);
		if (!color.IsEmpty)
			meshBuilder.Color4fv(color);
		else
			meshBuilder.Color4ub(255, 255, 255, 255);
		meshBuilder.AdvanceVertex();

		meshBuilder.Position3f(verts[2].X, verts[2].Y, verts[2].Z);
		meshBuilder.TexCoord2f(0, 0.0f, endV);
		if (!color.IsEmpty)
			meshBuilder.Color4fv(color);
		else
			meshBuilder.Color4ub(255, 255, 255, 255);
		meshBuilder.AdvanceVertex();
	}

	public static void Tracer_Draw(ParticleDraw draw, in Vector3 start, in Vector3 delta, float width, ReadOnlySpan<float> color, float startV = 0.0f, float endV = 1.0f)
		=> Tracer_Draw(ref draw.GetMeshBuilder(), start, delta, width, color, startV, endV);
}
