using Sandbox;

namespace SourceEngine2.Base;

/// <summary>The external endpoint shared by paths, emitters and movement operators.</summary>
[Hide]
sealed class ParticleTarget : Component, ITargetedEffect
{
	[Property] public ParticlePath Path { get; set; }

	public void SetTarget( SceneAnchor target )
	{
		WorldPosition = target.Position;
		if ( Path.IsValid() ) Path.SetDistance( Path.Start.WorldPosition.Distance( WorldPosition ) );
	}
}
