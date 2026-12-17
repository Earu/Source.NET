using Source;
using Source.Common;
using Source.Common.Commands;
using Source.Common.Engine;
using Source.Common.MaterialSystem;
using Source.Common.Mathematics;
using Source.Engine;

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Game.Client;

public class Particle
{
	public Particle? Prev;
	public Particle? Next;
	public ParticleSubTexture? SubTexture;
	public Vector3 Pos;

	public static void UnlinkParticle(Particle particle) {
		particle.Prev!.Next = particle.Next;
		particle.Next!.Prev = particle.Prev;
	}

	public static void InsertParticleBefore(Particle insert, Particle next) {
		insert.Next = next;
		insert.Prev = next.Prev;
		insert.Next.Prev = insert.Prev!.Next = insert;
	}

	public static void InsertParticleAfter(Particle insert, Particle prev) {
		insert.Prev = prev;
		insert.Next = prev.Next;
		insert.Next!.Prev = insert.Prev.Next = insert;
	}

	public static void SwapParticles(Particle prev, Particle cur) {
		UnlinkParticle(cur);
		InsertParticleBefore(cur, prev);
	}
}

public class ParticleSubTextureGroup
{
	public IMaterial? PageMaterial;
}

public class ParticleSubTexture
{
	public Vector2 TCoordMins = new(0, 0);
	public Vector2 TCoordMaxs = new(1, 1);
	public ParticleSubTextureGroup Group;
	public readonly ParticleSubTextureGroup DefaultGroup = new();
	public IMaterial? Material;
	public string? Name;

	public ParticleSubTexture() => Group = DefaultGroup;
}

public class EffectMaterial
{
	public ParticleSubTextureGroup? Group;
	public readonly Particle Particles = new();

	public EffectMaterial() => Particles.Next = Particles.Prev = Particles;
}

public interface IParticleEffect
{
	void Update(float timeDelta) { }
	void StartRender(ref Matrix4x4 effectMatrix) { }
	bool ShouldSimulate();
	void SetShouldSimulate(bool sim);
	void SimulateParticles(ParticleSimulateIterator iterator);
	void RenderParticles(ParticleRenderIterator iterator);
	void NotifyRemove() { }
	void NotifyDestroyParticle(Particle particle) { }
	ref readonly Vector3 GetSortOrigin();
	ref readonly Vector3 GetParticlePosition(Particle particle) => ref particle.Pos;
	string GetEffectName() => "???";
}

public class ParticleDraw
{
	public ParticleSubTexture? SubTexture;

	MeshBuilder MeshBuilder;
	IMaterial? Material;
	float TimeDelta;

	public void Init(IMaterial? material, float timeDelta) {
		Material = material;
		TimeDelta = timeDelta;
	}

	public float GetTimeDelta() => TimeDelta;
	public ref MeshBuilder GetMeshBuilder() => ref MeshBuilder;
}

public class ParticleRenderIterator
{
	public const int NUM_PARTICLES_PER_BATCH = 200;

	internal ParticleEffectBinding? EffectBinding;
	internal EffectMaterial? Material;
	internal ParticleDraw? ParticleDraw;
	internal IMesh? Mesh;
	internal bool BucketSort;
	internal float MinZ;
	internal float MaxZ;
	internal readonly float[] ZCoords = new float[ParticleMgr.MAX_TOTAL_PARTICLES];
	internal int NZCoords;

	Particle? Cur;
	bool GotFirst;
	float PrevZ;
	int ParticlesInCurrentBatch;

	internal void Reset() {
		Cur = null;
		GotFirst = false;
		PrevZ = 0;
		ParticlesInCurrentBatch = 0;
		MinZ = 1e24f;
		MaxZ = -1e24f;
		NZCoords = 0;
	}

	public Particle? GetFirst() {
		Assert(!GotFirst);
		GotFirst = true;

		Cur = Material!.Particles.Next;
		if (Cur == Material.Particles)
			return null;

		ParticleDraw!.SubTexture = Cur!.SubTexture;
		return Cur;
	}

	void TestFlushBatch() {
		++ParticlesInCurrentBatch;
		if (ParticlesInCurrentBatch >= NUM_PARTICLES_PER_BATCH) {
			ref MeshBuilder meshBuilder = ref ParticleDraw!.GetMeshBuilder();
			meshBuilder.End(false, true);
			meshBuilder.Begin(Mesh!, MaterialPrimitiveType.Quads, NUM_PARTICLES_PER_BATCH * 4);
			ParticlesInCurrentBatch = 0;
		}
	}

	public Particle? GetNext(float sortKey) {
		Assert(GotFirst);
		Assert(Cur != null);

		TestFlushBatch();

		Particle? next = Cur!.Next;

		if (BucketSort) {
			MinZ = Math.Min(sortKey, MinZ);
			MaxZ = Math.Max(sortKey, MaxZ);
			ZCoords[NZCoords] = sortKey;
			++NZCoords;
		}
		else {
			if (Cur != Material!.Particles.Next && PrevZ > sortKey)
				Particle.SwapParticles(Cur.Prev!, Cur);
			else
				PrevZ = sortKey;
		}

		Cur = next;
		if (Cur == Material!.Particles)
			return null;

		ParticleDraw!.SubTexture = Cur!.SubTexture;
		return Cur;
	}

	public ParticleDraw GetParticleDraw() => ParticleDraw!;
}

public class ParticleSimulateIterator
{
	internal ParticleEffectBinding? EffectBinding;
	internal EffectMaterial? Material;
	internal float TimeDelta;

	Particle? NextParticle;

	public Particle? GetFirst() {
		if (Material == null)
			return null;

		Particle ret = Material.Particles.Next!;
		if (ret == Material.Particles)
			return null;

		NextParticle = ret.Next;
		return ret;
	}

	public Particle? GetNext() {
		Particle? ret = NextParticle;
		if (ret == null || ret == Material!.Particles)
			return null;

		NextParticle = ret.Next;
		return ret;
	}

	public float GetTimeDelta() => TimeDelta;

	public void RemoveParticle(Particle particle) => EffectBinding!.RemoveParticle(particle);

	public void RemoveAllParticles() {
		Particle? particle = GetFirst();
		while (particle != null) {
			RemoveParticle(particle);
			particle = GetNext();
		}
	}
}

public class ParticleEffectBinding : IClientUnknown, IClientRenderable
{
	public const int PARTICLE_SIZE = 256;
	const int BUCKET_SORT_EVERY_N = 8;
	const int BBOX_UPDATE_EVERY_N = 8;
	const int NUM_BUCKETS = 32;

	static readonly ConVar particle_simulateoverflow = new("particle_simulateoverflow", "0", FCvar.Cheat, "Used for stress-testing particle systems. Randomly denies creation of particles.");

	const int FLAGS_REMOVE = 1 << 0;
	const int FLAGS_REMOVALINPROGRESS = 1 << 1;
	const int FLAGS_NEEDS_BBOX_UPDATE = 1 << 2;
	const int FLAGS_AUTOUPDATEBBOX = 1 << 3;
	const int FLAGS_ALWAYSSIMULATE = 1 << 4;
	const int FLAGS_DRAWN = 1 << 5;
	const int FLAGS_DRAWN_PREVFRAME = 1 << 6;
	const int FLAGS_CAMERASPACE = 1 << 7;
	const int FLAGS_DRAW_THRU_LEAF_SYSTEM = 1 << 8;
	const int FLAGS_DRAW_BEFORE_VIEW_MODEL = 1 << 9;
	const int FLAGS_AUTOAPPLYLOCALTRANSFORM = 1 << 10;
	const int FLAGS_FIRST_FRAME = 1 << 11;
	const int FLAGS_NEW_PARTICLE_SYSTEM = 1 << 12;

	static readonly ParticleRenderIterator RenderIterator = new();
	static readonly ParticleSimulateIterator SimulateIterator = new();
	static readonly ParticleDraw ParticleDrawer = new();
	static readonly Particle[] Buckets = CreateBuckets();

	static Particle[] CreateBuckets() {
		Particle[] buckets = new Particle[NUM_BUCKETS];
		for (int i = 0; i < NUM_BUCKETS; i++)
			buckets[i] = new();
		return buckets;
	}

	Matrix4x4 LocalSpaceTransform = Matrix4x4.Identity;
	Matrix3x4 LocalSpaceTransform3x4;
	bool LocalSpaceTransformIdentity = true;

	Vector3 Min;
	Vector3 Max;
	Vector3 LastMin;
	Vector3 LastMax;

	float ParticleCullRadius;

	ushort ActiveParticles;
	internal ushort FrameCode;
	internal LinkedListNode<ParticleEffectBinding>? ListNode;

	internal IParticleEffect? Sim;
	internal ParticleMgr? ParticleMgr_;

	int Flags;

	readonly List<EffectMaterial> Materials = [];

	ushort UpdateBBoxCounter;

	ClientRenderHandle_t RenderHandle_ = INVALID_CLIENT_RENDER_HANDLE;

	public ParticleEffectBinding() {
		MathLib.SetIdentityMatrix(out LocalSpaceTransform3x4);

		SetAutoUpdateBBox(true);
		SetFirstFrameFlag(true);
		SetNeedsBBoxUpdate(true);
		SetAlwaysSimulate(true);
		SetEffectCameraSpace(true);
		SetDrawThruLeafSystem(true);
		SetAutoApplyLocalTransform(true);

		Min = new(-50, -50, -50);
		Max = new(50, 50, 50);

		LastMin = Min;
		LastMax = Max;

		ParticleCullRadius = -1.0f;
		SetParticleCullRadius(0.0f);
	}

	internal void Destroy() {
		ParticleMgr_?.RemoveEffect(this);
		Sim = null;
		Term();
	}

	public void SetParticleCullRadius(float maxParticleRadius) {
		if (ParticleCullRadius != maxParticleRadius) {
			ParticleCullRadius = maxParticleRadius;
			if (RenderHandle_ != INVALID_CLIENT_RENDER_HANDLE)
				clientLeafSystem.RenderableChanged(RenderHandle_);
		}
	}

	public ref readonly Vector3 GetRenderOrigin() => ref Sim!.GetSortOrigin();
	public ref readonly QAngle GetRenderAngles() => ref MathLibConsts.vec3_angle;

	static Matrix3x4 RenderableToWorldMat;
	public ref readonly Matrix3x4 RenderableToWorldTransform() {
		MathLib.SetIdentityMatrix(out RenderableToWorldMat);
		MathLib.PositionMatrix(GetRenderOrigin(), ref RenderableToWorldMat);
		return ref RenderableToWorldMat;
	}

	public void GetRenderBounds(out Vector3 mins, out Vector3 maxs) {
		ref readonly Vector3 sortOrigin = ref Sim!.GetSortOrigin();

		mins = Min - sortOrigin;
		mins.X -= ParticleCullRadius; mins.Y -= ParticleCullRadius; mins.Z -= ParticleCullRadius;

		maxs = Max - sortOrigin;
		maxs.X += ParticleCullRadius; maxs.Y += ParticleCullRadius; maxs.Z += ParticleCullRadius;
	}

	public bool ShouldDraw() => GetFlag(FLAGS_DRAW_THRU_LEAF_SYSTEM) != 0;
	public bool IsTransparent() => true;

	void StartDrawMaterialParticles(EffectMaterial material, float timeDelta, out IMesh mesh, ParticleDraw particleDraw, bool wireframe) {
		using MatRenderContextPtr renderContext = new(ParticleMgr_!.MaterialSystem!);

		if (wireframe) {
			IMaterial? materialWire = ParticleMgr_.MaterialSystem!.FindMaterial("debug/debugparticlewireframe", MaterialDefines.TEXTURE_GROUP_OTHER);
			renderContext.Bind(materialWire, null);
		}
		else
			renderContext.Bind(material.Group!.PageMaterial, ParticleMgr_);

		mesh = renderContext.GetDynamicMesh(true)!;

		particleDraw.GetMeshBuilder().Begin(mesh, MaterialPrimitiveType.Quads, ParticleRenderIterator.NUM_PARTICLES_PER_BATCH * 4);
		particleDraw.Init(material.Group!.PageMaterial, timeDelta);
	}

	void BBoxCalcStart(ref Vector3 bbMin, ref Vector3 bbMax) {
		if (GetAutoUpdateBBox() == 0)
			return;

		bbMin = new(float.MaxValue, float.MaxValue, float.MaxValue);
		bbMax = new(-float.MaxValue, -float.MaxValue, -float.MaxValue);
	}

	void BBoxCalcEnd(bool bboxSet, in Vector3 bbMin, in Vector3 bbMax) {
		if (GetAutoUpdateBBox() == 0)
			return;

		Vector3 bbMinWorld, bbMaxWorld;
		if (LocalSpaceTransformIdentity) {
			bbMinWorld = bbMin;
			bbMaxWorld = bbMax;
		}
		else
			MathLib.TransformAABB(in LocalSpaceTransform3x4, in bbMin, in bbMax, out bbMinWorld, out bbMaxWorld);

		if (bboxSet) {
			Min = bbMinWorld;
			Max = bbMaxWorld;
		}
		else
			Min = Max = Sim!.GetSortOrigin();
	}

	public int DrawModel(StudioFlags flags) {
		if (!ParticleMgr.r_DrawParticles.GetBool())
			return 0;

		Assert(flags != 0);

		if (!clientMode.ShouldDrawParticles())
			return 0;

		if ((flags & (StudioFlags.ShadowDepthTexture | StudioFlags.SSAODepthTexture)) != 0)
			return 0;

		SetDrawn(true);

		if (ActiveParticles == 0)
			return 1;

		RenderStart(out Matrix4x4 tempModel, out Matrix4x4 tempView);

		bool bucketSort = random.RandomInt(0, BUCKET_SORT_EVERY_N) == 0;

		float frameTime = 0;
		if (FrameCode != ParticleMgr_!.FrameCode) {
			FrameCode = ParticleMgr_.FrameCode;
			frameTime = (float)gpGlobals.FrameTime;
		}

		bool wireframe = false;
		for (int i = 0; i < Materials.Count; i++) {
			EffectMaterial material = Materials[i];

			IMaterial? pageMaterial = material.Group!.PageMaterial;
			if (pageMaterial != null && pageMaterial.NeedsPowerOfTwoFrameBufferTexture(true))
				UpdateRefractTexture();

			if (pageMaterial != null && pageMaterial.NeedsFullFrameBufferTexture(true))
				UpdateScreenEffectTexture();

			DrawMaterialParticles(bucketSort, material, frameTime, wireframe);
		}

		if (GLRSurfGlobals.ShouldDrawInWireFrameMode()) {
			wireframe = true;
			for (int i = 0; i < Materials.Count; i++)
				DrawMaterialParticles(bucketSort, Materials[i], frameTime, wireframe);
		}

		RenderEnd(in tempModel, in tempView);
		return 1;
	}

	public ParticleSubTexture? FindOrAddMaterial(ReadOnlySpan<char> materialName) {
		if (ParticleMgr_ == null)
			return null;

		return ParticleMgr_.GetPMaterial(materialName);
	}

	public T? AddParticle<T>(ParticleSubTexture material) where T : Particle, new() {
		ParticleMgr_!.RepairPMaterial(material);

		if (particle_simulateoverflow.GetInt() != 0) {
			if (random.RandomInt(0, 9) <= 6)
				return null;
		}

		T? particle = ParticleMgr_.AllocParticle<T>();
		if (particle == null)
			return null;

		EffectMaterial effectMat = GetEffectMaterial(material);
		Particle.InsertParticleAfter(particle, effectMat.Particles);

		particle.SubTexture = material;

		++ActiveParticles;
		return particle;
	}

	public void SetBBox(in Vector3 bbMin, in Vector3 bbMax, bool disableAutoUpdate = true) {
		Min = bbMin;
		Max = bbMax;

		if (disableAutoUpdate)
			SetAutoUpdateBBox(false);
	}

	public void GetWorldspaceBounds(out Vector3 mins, out Vector3 maxs) {
		mins = Min;
		maxs = Max;
	}

	public ref readonly Matrix3x4 GetLocalSpaceTransform() => ref LocalSpaceTransform3x4;

	public void SetLocalSpaceTransform(in Matrix3x4 transform) {
		LocalSpaceTransform3x4 = transform;
		LocalSpaceTransform = transform;
		LocalSpaceTransformIdentity = LocalSpaceTransform.IsIdentity;
	}

	public bool EnlargeBBoxToContain(in Vector3 pt) {
		if (ActiveParticles == 0) {
			Min = Max = pt;
			return true;
		}

		bool hasChanged = false;

		if (pt.X < Min.X) { Min.X = pt.X; hasChanged = true; }
		if (pt.Y < Min.Y) { Min.Y = pt.Y; hasChanged = true; }
		if (pt.Z < Min.Z) { Min.Z = pt.Z; hasChanged = true; }

		if (pt.X > Max.X) { Max.X = pt.X; hasChanged = true; }
		if (pt.Y > Max.Y) { Max.Y = pt.Y; hasChanged = true; }
		if (pt.Z > Max.Z) { Max.Z = pt.Z; hasChanged = true; }

		return hasChanged;
	}

	internal void DetectChanges() {
		if (RenderHandle_ == INVALID_CLIENT_RENDER_HANDLE)
			return;

		float buffer = ParticleMgr.cl_particleeffect_aabb_buffer.GetFloat();
		float extraBuffer = buffer * 1.3f;

		if (Min.X < LastMin.X ||
			Min.Y < LastMin.Y ||
			Min.Z < LastMin.Z ||

			Min.X > (LastMin.X + extraBuffer) ||
			Min.Y > (LastMin.Y + extraBuffer) ||
			Min.Z > (LastMin.Z + extraBuffer) ||

			Max.X > LastMax.X ||
			Max.Y > LastMax.Y ||
			Max.Z > LastMax.Z ||

			Max.X < (LastMax.X - extraBuffer) ||
			Max.Y < (LastMax.Y - extraBuffer) ||
			Max.Z < (LastMax.Z - extraBuffer)
		) {
			clientLeafSystem.RenderableChanged(RenderHandle_);
			LastMin = Min - new Vector3(buffer, buffer, buffer);
			LastMax = Max + new Vector3(buffer, buffer, buffer);
		}
	}

	void GrowBBoxFromParticlePositions(EffectMaterial material, ref bool bboxSet, ref Vector3 bbMin, ref Vector3 bbMax) {
		if (GetAutoUpdateBBox() == 0)
			return;

		for (Particle cur = material.Particles.Next!; cur != material.Particles; cur = cur.Next!) {
			bbMin = Vector3.Min(bbMin, cur.Pos);
			bbMax = Vector3.Max(bbMax, cur.Pos);
			bboxSet = true;
		}
	}

	internal void SimulateParticles(float timeDelta) {
		if (!Sim!.ShouldSimulate())
			return;

		ParticleSimulateIterator simulateIterator = SimulateIterator;

		if (GetFlag(FLAGS_NEW_PARTICLE_SYSTEM) != 0) {
			simulateIterator.EffectBinding = this;
			simulateIterator.Material = null;
			simulateIterator.TimeDelta = timeDelta;

			Sim.SimulateParticles(simulateIterator);
			return;
		}

		Vector3 bbMin = default, bbMax = default;
		bool bboxSet = false;

		bool fullBBoxUpdate = false;
		++UpdateBBoxCounter;
		if ((UpdateBBoxCounter >= BBOX_UPDATE_EVERY_N && random.RandomInt(0, BBOX_UPDATE_EVERY_N) == 0) || (UpdateBBoxCounter >= 2 * BBOX_UPDATE_EVERY_N)) {
			fullBBoxUpdate = true;
			UpdateBBoxCounter = 0;
		}

		if (fullBBoxUpdate)
			BBoxCalcStart(ref bbMin, ref bbMax);

		for (int i = 0; i < Materials.Count; i++) {
			EffectMaterial material = Materials[i];

			simulateIterator.EffectBinding = this;
			simulateIterator.Material = material;
			simulateIterator.TimeDelta = timeDelta;

			Sim!.SimulateParticles(simulateIterator);

			if (fullBBoxUpdate)
				GrowBBoxFromParticlePositions(material, ref bboxSet, ref bbMin, ref bbMax);
		}

		if (fullBBoxUpdate)
			BBoxCalcEnd(bboxSet, in bbMin, in bbMax);
	}

	public void SetDrawThruLeafSystem(bool draw) {
		if (draw)
			Assert((Flags & FLAGS_DRAW_BEFORE_VIEW_MODEL) == 0);

		SetFlag(FLAGS_DRAW_THRU_LEAF_SYSTEM, draw);
	}

	public void SetDrawBeforeViewModel(bool draw) {
		if (draw)
			Flags &= ~FLAGS_DRAW_THRU_LEAF_SYSTEM;

		SetFlag(FLAGS_DRAW_BEFORE_VIEW_MODEL, draw);
	}

	public int GetNumActiveParticles() => ActiveParticles;

	public int GetActiveParticleList(int count, Span<Particle?> particleList) {
		int currCount = 0;
		for (int i = 0; i < Materials.Count; i++) {
			EffectMaterial material = Materials[i];
			for (Particle particle = material.Particles.Next!; particle != material.Particles; particle = particle.Next!) {
				particleList[currCount] = particle;
				if (++currCount == count)
					return currCount;
			}
		}

		return currCount;
	}

	int DrawMaterialParticles(bool bucketSort, EffectMaterial material, float timeDelta, bool wireframe) {
		ParticleDraw particleDraw = ParticleDrawer;
		StartDrawMaterialParticles(material, timeDelta, out IMesh mesh, particleDraw, wireframe);

		if (ActiveParticles > ParticleMgr.MAX_TOTAL_PARTICLES)
			Error($"CParticleEffectBinding::DrawMaterialParticles: too many particles ({ActiveParticles} should be less than {ParticleMgr.MAX_TOTAL_PARTICLES})");

		ParticleRenderIterator renderIterator = RenderIterator;
		renderIterator.Reset();
		renderIterator.EffectBinding = this;
		renderIterator.Material = material;
		renderIterator.ParticleDraw = particleDraw;
		renderIterator.Mesh = mesh;
		renderIterator.BucketSort = bucketSort;

		Sim!.RenderParticles(renderIterator);

		if (bucketSort)
			DoBucketSort(material, renderIterator.ZCoords, renderIterator.NZCoords, renderIterator.MinZ, renderIterator.MaxZ);

		particleDraw.GetMeshBuilder().End(false, true);

		return ActiveParticles;
	}

	void RenderStart(out Matrix4x4 tempModel, out Matrix4x4 tempView) {
		ParticleMgr mgr = ParticleMgr_!;

		if (IsEffectCameraSpace() != 0) {
			using MatRenderContextPtr renderContext = new(mgr.MaterialSystem!);
			renderContext.GetMatrix(MaterialMatrixMode.View, out tempView);
			renderContext.GetMatrix(MaterialMatrixMode.Model, out tempModel);

			mgr.ModelView = tempView;

			renderContext.EnableUserClipTransformOverride(true);
			renderContext.UserClipTransform(tempView);

			renderContext.MatrixMode(MaterialMatrixMode.Model);
			renderContext.LoadIdentity();

			renderContext.MatrixMode(MaterialMatrixMode.View);
			renderContext.LoadIdentity();
		}
		else {
			tempModel = default;
			tempView = default;
			mgr.ModelView = Matrix4x4.Identity;
		}

		if (GetAutoApplyLocalTransform() != 0 && !LocalSpaceTransformIdentity) {
			MathLib.MatrixMultiply(in mgr.ModelView, in LocalSpaceTransform, out Matrix4x4 modelView);
			mgr.ModelView = modelView;
		}

		Sim!.StartRender(ref mgr.ModelView);
	}

	void RenderEnd(in Matrix4x4 tempModel, in Matrix4x4 tempView) {
		if (IsEffectCameraSpace() != 0) {
			using MatRenderContextPtr renderContext = new(ParticleMgr_!.MaterialSystem!);

			renderContext.EnableUserClipTransformOverride(false);

			renderContext.MatrixMode(MaterialMatrixMode.Model);
			renderContext.LoadMatrix(in tempModel);

			renderContext.MatrixMode(MaterialMatrixMode.View);
			renderContext.LoadMatrix(in tempView);
		}
	}

	static void DoBucketSort(EffectMaterial material, float[] zCoords, int nZCoords, float minZ, float maxZ) {
		Particle[] buckets = Buckets;
		for (int bucket = 0; bucket < NUM_BUCKETS; bucket++)
			buckets[bucket].Prev = buckets[bucket].Next = buckets[bucket];

		int curParticle = 0;
		Particle? next, cur;
		for (cur = material.Particles.Next; cur != material.Particles; cur = next) {
			next = cur!.Next;
			if (curParticle >= nZCoords)
				break;

			Particle.UnlinkParticle(cur);

			float percent;
			if (maxZ == minZ)
				percent = 0;
			else
				percent = (zCoords[curParticle] - minZ) / (maxZ - minZ);

			int addBucket = (int)(percent * (NUM_BUCKETS - 0.0001f));
			addBucket = NUM_BUCKETS - addBucket - 1;
			Assert(addBucket >= 0 && addBucket < NUM_BUCKETS);

			Particle.InsertParticleAfter(cur, buckets[addBucket]);

			++curParticle;
		}

		for (int reAddBucket = 0; reAddBucket < NUM_BUCKETS; reAddBucket++) {
			Particle listHead = buckets[reAddBucket];
			for (cur = listHead.Next; cur != listHead; cur = next) {
				next = cur!.Next;
				Particle.InsertParticleAfter(cur, material.Particles);
				--curParticle;
			}
		}

		Assert(curParticle == 0);
	}

	internal void Init(ParticleMgr mgr, IParticleEffect sim) {
		Assert(Sim == null && ParticleMgr_ == null);
		Sim = sim;
		ParticleMgr_ = mgr;
	}

	void Term() {
		if (ParticleMgr_ == null)
			return;

		for (int i = 0; i < Materials.Count; i++) {
			EffectMaterial material = Materials[i];

			Particle? next;
			for (Particle? cur = material.Particles.Next; cur != material.Particles; cur = next) {
				next = cur!.Next;
				RemoveParticle(cur);
			}
		}

		Materials.Clear();
	}

	internal void RemoveParticle(Particle particle) {
		Particle.UnlinkParticle(particle);

		--ActiveParticles;
		Assert(ActiveParticles >= 0);

		Sim?.NotifyDestroyParticle(particle);

		ParticleMgr_!.FreeParticle(particle);
	}

	internal bool RecalculateBoundingBox() {
		if (ActiveParticles == 0) {
			Max = Min = Sim!.GetSortOrigin();
			return false;
		}

		Vector3 bbMin = new(1e28f, 1e28f, 1e28f);
		Vector3 bbMax = new(-1e28f, -1e28f, -1e28f);

		for (int i = 0; i < Materials.Count; i++) {
			EffectMaterial material = Materials[i];
			for (Particle cur = material.Particles.Next!; cur != material.Particles; cur = cur.Next!) {
				bbMin = Vector3.Min(bbMin, cur.Pos);
				bbMax = Vector3.Max(bbMax, cur.Pos);
			}
		}

		if (LocalSpaceTransformIdentity) {
			Min = bbMin;
			Max = bbMax;
		}
		else
			MathLib.TransformAABB(in LocalSpaceTransform3x4, in bbMin, in bbMax, out Min, out Max);

		return true;
	}

	EffectMaterial GetEffectMaterial(ParticleSubTexture subTexture) {
		for (int i = 0; i < Materials.Count; i++) {
			if (Materials[i].Group == subTexture.Group)
				return Materials[i];
		}

		EffectMaterial effectMat = new() { Group = subTexture.Group };
		Materials.Add(effectMat);
		return effectMat;
	}

	void SetFlag(int flag, bool on) {
		if (on)
			Flags |= flag;
		else
			Flags &= ~flag;
	}

	int GetFlag(int flag) => Flags & flag;

	public int GetRemoveFlag() => GetFlag(FLAGS_REMOVE);
	public void SetRemoveFlag() => SetFlag(FLAGS_REMOVE, true);
	public int GetAlwaysSimulate() => GetFlag(FLAGS_ALWAYSSIMULATE);
	public void SetAlwaysSimulate(bool alwaysSimulate) => SetFlag(FLAGS_ALWAYSSIMULATE, alwaysSimulate);
	public void SetIsNewParticleSystem() => SetFlag(FLAGS_NEW_PARTICLE_SYSTEM, true);
	public int WasDrawnPrevFrame() => GetFlag(FLAGS_DRAWN_PREVFRAME);
	public void SetWasDrawnPrevFrame(bool wasDrawnPrevFrame) => SetFlag(FLAGS_DRAWN_PREVFRAME, wasDrawnPrevFrame);
	public int IsEffectCameraSpace() => GetFlag(FLAGS_CAMERASPACE);
	public void SetEffectCameraSpace(bool cameraSpace) => SetFlag(FLAGS_CAMERASPACE, cameraSpace);
	public int GetAutoApplyLocalTransform() => GetFlag(FLAGS_AUTOAPPLYLOCALTRANSFORM);
	public void SetAutoApplyLocalTransform(bool b) => SetFlag(FLAGS_AUTOAPPLYLOCALTRANSFORM, b);
	public int GetAutoUpdateBBox() => GetFlag(FLAGS_AUTOUPDATEBBOX);
	public void SetAutoUpdateBBox(bool autoUpdate) => SetFlag(FLAGS_AUTOUPDATEBBOX, autoUpdate);
	public int GetRemovalInProgressFlag() => GetFlag(FLAGS_REMOVALINPROGRESS);
	public void SetRemovalInProgressFlag() => SetFlag(FLAGS_REMOVALINPROGRESS, true);
	public int GetNeedsBBoxUpdate() => GetFlag(FLAGS_NEEDS_BBOX_UPDATE);
	public void SetNeedsBBoxUpdate(bool firstUpdate) => SetFlag(FLAGS_NEEDS_BBOX_UPDATE, firstUpdate);
	public int GetFirstFrameFlag() => GetFlag(FLAGS_FIRST_FRAME);
	public void SetFirstFrameFlag(bool firstUpdate) => SetFlag(FLAGS_FIRST_FRAME, firstUpdate);
	public int WasDrawn() => GetFlag(FLAGS_DRAWN);
	public void SetDrawn(bool drawn) => SetFlag(FLAGS_DRAWN, drawn);
	public int GetDrawBeforeViewModel() => GetFlag(FLAGS_DRAW_BEFORE_VIEW_MODEL);

	public IClientUnknown GetIClientUnknown() => this;
	public ICollideable? GetCollideable() => null;
	public IClientNetworkable? GetClientNetworkable() => null;
	public IClientRenderable? GetClientRenderable() => this;
	public IClientEntity? GetIClientEntity() => null;
	public IClientThinkable? GetClientThinkable() => null;

	public void SetRefEHandle(in BaseHandle handle) => Assert(false);
	public ref readonly BaseHandle GetRefEHandle() {
		Assert(false);
		return ref Unsafe.NullRef<BaseHandle>();
	}

	public bool IsTwoPass() => false;
	public bool UsesPowerOfTwoFrameBufferTexture() => false;
	public bool UsesFullFrameBufferTexture() => false;
	public ClientShadowHandle_t GetShadowHandle() => ClientRenderableGlobals.CLIENTSHADOW_INVALID_HANDLE;
	public ref ClientRenderHandle_t RenderHandle() => ref RenderHandle_;
	public Model? GetModel() => null;
	public int GetBody() => 0;
	public int GetSkin() => 0;
	public bool UsesFlexDelayedWeights() => false;
	public void ComputeFxBlend() { }
	public int GetFxBlend() => 255;
	public void GetColorModulation(Span<float> color) => color[..3].Fill(1.0f);
	public bool LODTest() => true;
	public bool SetupBones(Span<Matrix3x4> boneToWorldOut, int maxBones, int boneMask, TimeUnit_t currentTime) => true;
	public void SetupWeights(Span<Matrix3x4> boneToWorld, Span<float> flexWeights, Span<float> flexDelayedWeights) { }
	public void DoAnimationEvents() { }
	public IPVSNotify? GetPVSNotifyInterface() => null;
	public void GetRenderBoundsWorldspace(out Vector3 mins, out Vector3 maxs) => IClientLeafSystemEngine.DefaultRenderBoundsWorldspace(this, out mins, out maxs);
	public void GetShadowRenderBounds(out Vector3 mins, out Vector3 maxs, ShadowType shadowType) => GetRenderBounds(out mins, out maxs);
	public bool ShouldReceiveProjectedTextures(ShadowFlags flags) => false;
	public bool GetShadowCastDistance(ref float dist, ShadowType shadowType) => false;
	public bool GetShadowCastDirection(ref Vector3 direction, ShadowType shadowType) => false;
	public bool IsShadowDirty() => false;
	public void MarkShadowDirty(bool dirty) { }
	public IClientRenderable? GetShadowParent() => null;
	public IClientRenderable? FirstShadowChild() => null;
	public IClientRenderable? NextShadowPeer() => null;
	public ShadowType ShadowCastType() => ShadowType.None;
	public void CreateModelInstance() { }
	public ModelInstanceHandle_t GetModelInstance() => MODEL_INSTANCE_INVALID;
	public int LookupAttachment(ReadOnlySpan<char> attachmentName) => -1;
	public bool GetAttachment(int number, out Vector3 origin, out QAngle angles) {
		origin = default;
		angles = default;
		return false;
	}
	public bool GetAttachment(int number, out Matrix3x4 matrix) {
		matrix = default;
		return false;
	}
	public Span<float> GetRenderClipPlane() => default;
	public void OnThreadedDrawSetup() { }
	public void RecordToolMessage() { }
	public bool IgnoresZBuffer() => false;
}
