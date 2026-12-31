namespace EvolutionEngine;

/// <summary>Gives the explosion of a projectile the game's sound and look. The Sandbox game uses one explosion for everything, with its own.</summary>
public sealed class ExplosionSound : Component
{
	/// <summary>How far the projectile can still move after it explodes, in units.</summary>
	const float Tolerance = 64;

	[Property] public string SoundPath { get; set; }
	/// <summary>The effect's entry in Packages.bin.</summary>
	[Property] public string EffectPath { get; set; }
	/// <summary>The entry of the weapon that launched it.</summary>
	[Property] public string WeaponPath { get; set; }
	/// <summary>In units.</summary>
	[Property] public float Radius { get; set; }

	protected override void OnDestroy()
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		// The explosion is made right before the projectile goes. Without one, the projectile was only removed.
		var sounds = Scene.GetAllComponents<SoundBoxComponent>().Where( x => x.WorldPosition.Distance( WorldPosition ) < Tolerance ).ToArray();
		if ( sounds.Length == 0 ) return;
		WeaponElement.Exploded( Scene, WeaponPath, WorldPosition, Radius );
		if ( EffectPath is not null && FxPlayer.Play( Scene, EffectPath, new Transform( WorldPosition ) ) is not null )
		{
			// Its root does the damage, so only what can be seen goes.
			foreach ( var particles in sounds.SelectMany( x => x.GetComponentInParent<TemporaryEffect>()?.GetComponentsInChildren<ParticleEffect>() ?? [] ).ToArray() ) particles.GameObject.Enabled = false;
		}
		if ( (Sandbox.Mounting.Directory.Get( "warframe" ) as WarframeMount)?.Sounds?.Find( SoundPath ) is not { } sound ) return;
		foreach ( var other in sounds )
		{
			other.StopSound();
			other.Enabled = false;
		}
		Sound.Play( sound.Event, WorldPosition );
	}
}
