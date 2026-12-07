using Sandbox;
using UnrealEngine2.Formats;

namespace UnrealEngine2.KillingFloor.Effects;

/// <summary>
/// A KF effect: the shared emitter prefab, plus the light the KF effect actor carries (a burning Zed's orange flicker,
/// a flare's glow). Without it KF's flames, whose sprites are a dull additive texture, lose most of their colour.
/// </summary>
internal sealed class KfEffectPrefab( Base.ParticleEmitterPrefab.Layer[] layers, bool loop, KfEmitters.EffectLight light )
	: Base.ParticleEmitterPrefab( layers, Units.InchesPerUnit, loop )
{
	protected override void ConfigurePrimaryEmitter( ParticleEffect effect, UnrealParticleEmitter layer )
	{
		if ( light is null ) return;
		var root = effect.GameObject.Root;
		var lamp = root.AddComponent<PointLight>();
		lamp.LightColor = light.Color * (light.Brightness / 128f);
		lamp.Radius = Units.Inches( light.ReachUnits );
		lamp.Shadows = false;
		if ( light.Flickers ) root.AddComponent<Components.KfLightFlicker>().Light = lamp;
	}
}
