using Game.Shared;

using Source;
using Source.Common;
using Source.Common.Commands;
using Source.Common.Engine;
using Source.Common.MaterialSystem;

using System.Numerics;

namespace Game.Client;

public struct ParticleLightInfo
{
	[NetworkVar("m_vPos")]
	public Vector3 Pos;
	[NetworkVar("m_vColor")]
	public Vector3 Color;
	[NetworkVar("m_flIntensity")]
	public float Intensity;
}

public struct ParticleSimListEntry
{
	public CNewParticleEffect NewParticleEffect;
	public bool BoundingBoxOnly;
}

public sealed class ParticleMgr
{
	public const int MAX_TOTAL_PARTICLES = 8192;

	public static readonly ParticleMgr Instance = new();

	public static readonly ConVar r_DrawParticles = new("r_drawparticles", "1", FCvar.Cheat, "Enable/disable particle rendering");
	public static readonly ConVar cl_particleeffect_aabb_buffer = new("cl_particleeffect_aabb_buffer", "2", FCvar.Cheat, "Add this amount to a particle effect's bbox in the leaf system so if it's growing slowly, it won't have to be reinserted as often.");
	static readonly ConVar r_particle_timescale = new("r_particle_timescale", "1.0", FCvar.Cheat | FCvar.DevelopmentOnly);

	CNewParticleEffect? NewEffectsHead;
	internal IMaterialSystem? MaterialSystem;
	bool UpdatingEffects;
	bool RenderParticleSystems_ = true;

	readonly LinkedList<ParticleEffectBinding> Effects = new();
	readonly Dictionary<string, ParticleSubTexture> SubTextures = new(StringComparer.OrdinalIgnoreCase);
	readonly List<ParticleSubTextureGroup> SubTextureGroups = [];
	readonly ParticleSubTexture DefaultInvalidSubTexture = new();

	internal Matrix4x4 ModelView;
	internal ushort FrameCode = 1;
	int CurrentParticlesAllocated;

	static float ThreadedPSystemTimeStep;

	public ref Matrix4x4 GetModelView() => ref ModelView;

	public bool Init(int count, IMaterialSystem materials) {
		Term();

		MaterialSystem = materials;

		g_pParticleSystemMgr.Init(ParticleSystemQuery.g_pParticleSystemQuery, filesystem);
		g_pParticleSystemMgr.AddBuiltinSimulationOperators();
		g_pParticleSystemMgr.AddBuiltinRenderingOperators();

		ParseParticleEffects(true, false);

		return true;
	}

	public void Term() {
		for (LinkedListNode<ParticleEffectBinding>? node = Effects.First; node != null;) {
			LinkedListNode<ParticleEffectBinding>? next = node.Next;
			node.Value.Sim?.NotifyRemove();
			node = next;
		}
		Effects.Clear();

		NewEffectsHead = null;

		foreach (ParticleSubTexture subTexture in SubTextures.Values)
			subTexture.Material?.DecrementReferenceCount();
		SubTextures.Clear();

		for (int i = SubTextureGroups.Count; --i >= 0;)
			SubTextureGroups[i].PageMaterial?.DecrementReferenceCount();
		SubTextureGroups.Clear();

		g_pParticleSystemMgr.UncacheAllParticleSystems();
		MaterialSystem?.UncacheUnusedMaterials();
		MaterialSystem = null;
	}

	public void LevelInit() => g_pParticleSystemMgr.SetLastSimulationTime(gpGlobals.CurTime);

	internal T? AllocParticle<T>() where T : Particle, new() {
		if (CurrentParticlesAllocated >= MAX_TOTAL_PARTICLES)
			return null;

		++CurrentParticlesAllocated;
		return new T();
	}

	internal void FreeParticle(Particle particle) {
		Assert(CurrentParticlesAllocated > 0);
		--CurrentParticlesAllocated;
	}

	public void RenderParticleSystems(bool enable) => RenderParticleSystems_ = enable;
	public bool ShouldRenderParticleSystems() => RenderParticleSystems_;

	public bool AddEffect(ParticleEffectBinding effect, IParticleEffect sim) {
		effect.Init(this, sim);
		clientLeafSystem.CreateRenderableHandle(effect);
		effect.ListNode = Effects.AddLast(effect);
		return true;
	}

	public void RemoveEffect(ParticleEffectBinding effect) {
		if (effect.GetRemovalInProgressFlag() != 0)
			return;

		effect.SetRemovalInProgressFlag();

		Assert(!UpdatingEffects);

		clientLeafSystem.RemoveRenderable(effect.RenderHandle());

		LinkedListNode<ParticleEffectBinding>? node = effect.ListNode;
		if (effect.Sim != null) {
			effect.Sim.NotifyRemove();
			if (node != null && node.List == Effects)
				Effects.Remove(node);
			effect.ListNode = null;
		}
		else
			Assert(node == null);
	}

	public void IncrementFrameCode() {
		++FrameCode;
		if (FrameCode == 0) {
			foreach (ParticleEffectBinding effect in Effects)
				effect.FrameCode = 0;

			FrameCode = 1;
		}
	}

	public void PostRender() {
		foreach (ParticleEffectBinding effect in Effects) {
			effect.SetWasDrawnPrevFrame(effect.WasDrawn() != 0);
			effect.SetFirstFrameFlag(false);
		}
	}

	public ParticleSubTexture? GetPMaterial(ReadOnlySpan<char> materialName) {
		if (MaterialSystem == null) {
			Assert(false);
			return null;
		}

		string name = new(materialName);
		if (SubTextures.TryGetValue(name, out ParticleSubTexture? existing)) {
			RepairPMaterial(existing);
			return existing;
		}

		IMaterial? material = MaterialSystem.FindMaterial(materialName, MaterialDefines.TEXTURE_GROUP_PARTICLE);
		if (material == null)
			return null;

		material.IncrementReferenceCount();

		using (MatRenderContextPtr renderContext = new(MaterialSystem))
			renderContext.Bind(material, this);

		ParticleSubTexture subTexture = new() {
			Material = material,
			Name = name
		};
		SubTextures[name] = subTexture;

		IMaterial pageMaterial = material.GetMaterialPage();
		if (material.InMaterialPage() && pageMaterial != null) {
			Span<float> offset = stackalloc float[2];
			Span<float> scale = stackalloc float[2];
			material.GetMaterialOffset(offset);
			material.GetMaterialScale(scale);

			subTexture.TCoordMins.X = (0 * scale[0] + offset[0]) * pageMaterial.GetMappingWidth();
			subTexture.TCoordMaxs.X = (1 * scale[0] + offset[0]) * pageMaterial.GetMappingWidth();

			subTexture.TCoordMins.Y = (0 * scale[1] + offset[1]) * pageMaterial.GetMappingHeight();
			subTexture.TCoordMaxs.Y = (1 * scale[1] + offset[1]) * pageMaterial.GetMappingHeight();

			subTexture.Group = FindOrAddSubTextureGroup(pageMaterial);
		}
		else {
			subTexture.Group = subTexture.DefaultGroup;
			subTexture.DefaultGroup.PageMaterial = material;
			pageMaterial = material;

			subTexture.TCoordMins = Vector2.Zero;
			subTexture.TCoordMaxs.X = material.GetMappingWidth();
			subTexture.TCoordMaxs.Y = material.GetMappingHeight();
		}

		subTexture.TCoordMins.X = (subTexture.TCoordMins.X + 0.5f) / pageMaterial.GetMappingWidth();
		subTexture.TCoordMins.Y = (subTexture.TCoordMins.Y + 0.5f) / pageMaterial.GetMappingHeight();
		subTexture.TCoordMaxs.X = (subTexture.TCoordMaxs.X - 0.5f) / pageMaterial.GetMappingWidth();
		subTexture.TCoordMaxs.Y = (subTexture.TCoordMaxs.Y - 0.5f) / pageMaterial.GetMappingHeight();

		return subTexture;
	}

	public void RepairPMaterial(ParticleSubTexture material) {
		if (material.Material != null)
			return;

		Assert(material.Name != null);

		IMaterial? newMaterial = MaterialSystem!.FindMaterial(material.Name, MaterialDefines.TEXTURE_GROUP_PARTICLE);
		material.Material = newMaterial;
		if (newMaterial == null)
			return;

		newMaterial.IncrementReferenceCount();

		using (MatRenderContextPtr renderContext = new(MaterialSystem))
			renderContext.Bind(newMaterial, this);

		IMaterial pageMaterial = newMaterial.GetMaterialPage();
		if (newMaterial.InMaterialPage() && pageMaterial != null) {
			if (material.Group.PageMaterial == null) {
				material.Group.PageMaterial = pageMaterial;
				pageMaterial.IncrementReferenceCount();
			}
		}
		else
			material.Group.PageMaterial = newMaterial;
	}

	ParticleSubTextureGroup FindOrAddSubTextureGroup(IMaterial pageMaterial) {
		for (int i = 0; i < SubTextureGroups.Count; i++) {
			if (SubTextureGroups[i].PageMaterial == pageMaterial)
				return SubTextureGroups[i];
		}

		ParticleSubTextureGroup group = new() { PageMaterial = pageMaterial };
		SubTextureGroups.Add(group);
		pageMaterial.IncrementReferenceCount();
		return group;
	}

	public void AddEffect(CNewParticleEffect effect) {
		effect.PrevEffect = null;
		effect.NextEffect = NewEffectsHead;
		if (NewEffectsHead != null)
			NewEffectsHead.PrevEffect = effect;
		NewEffectsHead = effect;

		clientLeafSystem.CreateRenderableHandle(effect);
		if (effect.IsValid() && effect.Def!.IsViewModelEffect())
			clientLeafSystem.SetRenderGroup(effect.RenderHandle(), RenderGroup.ViewModelTranslucent);
	}

	public void RemoveEffect(CNewParticleEffect effect) {
		Assert(!UpdatingEffects);

		clientLeafSystem.RemoveRenderable(effect.RenderHandle());

		if (effect.PrevEffect != null)
			effect.PrevEffect.NextEffect = effect.NextEffect;
		else if (NewEffectsHead == effect)
			NewEffectsHead = effect.NextEffect;
		if (effect.NextEffect != null)
			effect.NextEffect.PrevEffect = effect.PrevEffect;
		effect.NextEffect = null;
		effect.PrevEffect = null;

		effect.NotifyRemove();
	}

	public void RemoveAllNewEffects() {
		for (CNewParticleEffect? newEffect = NewEffectsHead; newEffect != null;) {
			CNewParticleEffect? nextEffect = newEffect.NextEffect;
			for (C_BaseEntity? ent = cl_entitylist.FirstBaseEntity(); ent != null; ent = cl_entitylist.NextBaseEntity(ent))
				ent.ParticleProp().OnParticleSystemDeleted(newEffect);

			RemoveEffect(newEffect);
			newEffect = nextEffect;
		}
	}

	public void RemoveAllEffects() {
		for (LinkedListNode<ParticleEffectBinding>? node = Effects.First; node != null;) {
			LinkedListNode<ParticleEffectBinding>? next = node.Next;
			RemoveEffect(node.Value);
			node = next;
		}

		RemoveAllNewEffects();

		foreach (ParticleSubTexture subTexture in SubTextures.Values) {
			subTexture.Material?.DecrementReferenceCount();
			subTexture.Material = null;
		}

		for (int i = SubTextureGroups.Count; --i >= 0;) {
			SubTextureGroups[i].PageMaterial?.DecrementReferenceCount();
			SubTextureGroups[i].PageMaterial = null;
		}
	}

	public void Simulate(float timeDelta) {
		if (MaterialSystem == null) {
			Assert(false);
			return;
		}

		UpdateAllEffects(timeDelta);
	}

	static void ProcessPSystem(in ParticleSimListEntry entry) {
		CNewParticleEffect newEffect = entry.NewParticleEffect;
		bool updateBboxOnly = entry.BoundingBoxOnly;

		if (newEffect.GetNeedsBBoxUpdate()) {
			if (!newEffect.GetAutoUpdateBBox() || newEffect.RecalculateBoundingBox())
				newEffect.SetNeedsBBoxUpdate(false);
		}

		newEffect.SetDrawn(false);

		if (newEffect.GetFirstFrameFlag()) {
			newEffect.Simulate(0.0f, updateBboxOnly);
			newEffect.SetFirstFrameFlag(false);
		}
		else if (newEffect.ShouldSimulate())
			newEffect.Simulate(ThreadedPSystemTimeStep, updateBboxOnly);

		if (newEffect.IsFinished())
			newEffect.SetRemoveFlag();
	}

	void BuildParticleSimList(List<ParticleSimListEntry> list) {
		double now = g_pParticleSystemMgr.GetLastSimulationTime();
		for (CNewParticleEffect? newEffect = NewEffectsHead; newEffect != null; newEffect = newEffect.NextEffect) {
			bool skip = false;
			bool needsBboxUpdate = false;

			if (now >= newEffect.NextSleepTime && newEffect.ActiveParticles > 0)
				skip = true;
			if (newEffect.GetRemoveFlag())
				skip = true;

			if (skip) {
				needsBboxUpdate = newEffect.HasMoved();
				skip = !needsBboxUpdate;
			}

			if (!skip)
				list.Add(new() { NewParticleEffect = newEffect, BoundingBoxOnly = needsBboxUpdate });
		}
	}

	readonly List<ParticleSimListEntry> ParticlesToSimulate = [];

	void UpdateNewEffects(float timeDelta) {
		timeDelta *= r_particle_timescale.GetFloat();

		g_pParticleSystemMgr.SetLastSimulationTime(gpGlobals.CurTime);

		ThreadedPSystemTimeStep = timeDelta;

		for (CNewParticleEffect? newEffect = NewEffectsHead; newEffect != null; newEffect = newEffect.NextEffect)
			newEffect.Update(ThreadedPSystemTimeStep);

		ParticlesToSimulate.Clear();
		BuildParticleSimList(ParticlesToSimulate);
		int count = ParticlesToSimulate.Count;

		if (count != 0) {
			DirtySpatialPartitionEntityList.UpdateDirtySpatialPartitionEntities();
			for (int i = 0; i < count; i++)
				ProcessPSystem(ParticlesToSimulate[i]);
		}

		for (int i = 0; i < count; i++)
			ParticlesToSimulate[i].NewParticleEffect.DetectChanges();
	}

	void UpdateAllEffects(float timeDelta) {
		UpdatingEffects = true;

		if (timeDelta > 0.1f)
			timeDelta = 0.1f;

		for (LinkedListNode<ParticleEffectBinding>? node = Effects.First; node != null; node = node.Next) {
			ParticleEffectBinding effect = node.Value;
			if (effect.GetRemoveFlag() != 0)
				continue;

			if (effect.GetNeedsBBoxUpdate() != 0) {
				if (effect.GetAutoUpdateBBox() == 0 || effect.RecalculateBoundingBox())
					effect.SetNeedsBBoxUpdate(false);
			}

			effect.SetDrawn(false);

			effect.Sim!.Update(timeDelta);

			if (effect.GetFirstFrameFlag() != 0)
				effect.SetFirstFrameFlag(false);
			else
				effect.SimulateParticles(timeDelta);

			effect.DetectChanges();
		}

		UpdateNewEffects(timeDelta);

		UpdatingEffects = false;

		for (LinkedListNode<ParticleEffectBinding>? node = Effects.First; node != null;) {
			LinkedListNode<ParticleEffectBinding>? next = node.Next;
			if (node.Value.GetRemoveFlag() != 0)
				RemoveEffect(node.Value);
			node = next;
		}

		for (CNewParticleEffect? newEffect = NewEffectsHead; newEffect != null;) {
			CNewParticleEffect? nextEffect = newEffect.NextEffect;
			if (newEffect.GetRemoveFlag())
				RemoveEffect(newEffect);
			newEffect = nextEffect;
		}
	}
}
