using Sandbox;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class ChemicalPillarPrefab( Base.ParticleEmitterPrefab.Layer[] layers, Vector3 velocity, string ball )
	: Base.ParticleEmitterPrefab( layers, Units.InchesPerUnit, false )
{
	protected override void ConfigurePrimaryEmitter( ParticleEffect effect, UnrealParticleEmitter source )
	{
		var pillar = effect.GameObject.Root.AddComponent<ChemicalPillar>();
		pillar.Velocity = velocity * Units.InchesPerUnit;
		pillar.Ball = GameObject.GetPrefab( $"mount://{Host.Ident}/{ball}" );
	}
}
