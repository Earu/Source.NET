global using static Game.Client.ClientSideEffectsGlobals;

using Source.Common.MaterialSystem;
using Source.Common.Mathematics;

using System.Numerics;

namespace Game.Client;

public abstract class ClientSideEffect
{
	string Name;
	bool Active;

	public ClientSideEffect(string name) {
		Name = name;
		Active = true;
	}

	public abstract void Draw(double frametime);
	public virtual string GetName() => Name;
	public virtual bool IsActive() => Active;
	public virtual void Destroy() => Active = false;
	public virtual void SetEffectName(string name) => Name = name;
}

public interface IEffectsList
{
	void AddEffect(ClientSideEffect? effect);
	void RemoveEffect(ClientSideEffect effect);
	void DrawEffects(double frametime);
	void Flush();
}

public class EffectsList : IEffectsList
{
	const int MAX_EFFECTS = 256;

	int NumEffects;
	readonly ClientSideEffect?[] Effects = new ClientSideEffect?[MAX_EFFECTS];

	public void AddEffect(ClientSideEffect? effect) {
		if (effect == null)
			return;

		if (NumEffects >= MAX_EFFECTS) {
			DevWarning(1, $"No room for effect {effect.GetName()}\n");
			return;
		}

		Effects[NumEffects++] = effect;
	}

	public void RemoveEffect(ClientSideEffect effect) {
		for (int i = 0; i < NumEffects; i++) {
			if (Effects[i] == effect) {
				RemoveEffect(i);
				return;
			}
		}

		Assert(false);
	}

	void RemoveEffect(int effectIndex) {
		if (effectIndex >= NumEffects || effectIndex < 0)
			return;

		ClientSideEffect effect = Effects[effectIndex]!;
		NumEffects--;

		if (NumEffects > 0 && effectIndex != NumEffects)
			Effects[effectIndex] = Effects[NumEffects];

		Effects[NumEffects] = null;

		effect.Destroy();
	}

	public void DrawEffects(double frametime) {
		for (int i = NumEffects - 1; i >= 0; i--) {
			ClientSideEffect? effect = Effects[i];
			if (effect == null)
				continue;

			effect.Draw(frametime);

			if (!effect.IsActive())
				RemoveEffect(i);
		}
	}

	public void Flush() {
		for (int i = NumEffects - 1; i >= 0; i--) {
			if (Effects[i] == null)
				continue;

			RemoveEffect(i);
		}
	}
}

public static class ClientSideEffectsGlobals
{
	public static readonly IEffectsList clienteffects = new EffectsList();

	public static void FX_AddQuad(in FXQuadData data) => clienteffects.AddEffect(new FXQuad(data));

	public static void FX_AddQuad(in Vector3 origin, in Vector3 normal, float startSize, float endSize, float sizeBias, float startAlpha, float endAlpha, float alphaBias, float yaw, float deltaYaw, in Vector3 color, float lifeTime, ReadOnlySpan<char> shader, FXQuadFlags flags) {
		FXQuadData data = new();

		data.SetAlpha(startAlpha, endAlpha);
		data.SetScale(startSize, endSize);
		data.SetFlags(flags);
		data.SetMaterial(shader);
		data.SetNormal(normal);
		data.SetOrigin(origin);
		data.SetLifeTime(lifeTime);
		data.SetColor(color.X, color.Y, color.Z);
		data.SetScaleBias(sizeBias);
		data.SetAlphaBias(alphaBias);
		data.SetYaw(yaw, deltaYaw);

		FX_AddQuad(data);
	}
}
