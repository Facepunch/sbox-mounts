namespace EvolutionEngine;

partial class WarframeVehicle
{
	/// <summary>The entry in Packages.bin that lists the effects of the vehicle.</summary>
	[Property] public string EffectsPath { get; set; }

	private protected static WarframeMount Mount => Sandbox.Mounting.Directory.Get( "warframe" ) as WarframeMount;

	/// <summary>Whether the game has an explosion for it, which then replaces the one of the Sandbox game.</summary>
	protected virtual bool HasExplosion => false;

	/// <summary>Runs every frame while there are effects to play, and never on a dedicated server.</summary>
	protected virtual void UpdateEffects( bool hasDriver ) { }
	/// <summary>Ends everything that would go on forever.</summary>
	protected virtual void StopEffects() { }
	/// <summary>Runs right before it is gone.</summary>
	protected virtual void PlayDestroyed() { }

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowDestroyed()
	{
		if ( !Application.IsDedicatedServer && Library is not null ) PlayDestroyed();
	}

	/// <summary>Host only.</summary>
	void Explode( GameObject attacker )
	{
		const float radius = 150, damage = 25;
		var middle = WorldPosition + Vector3.Up * HullHeight / 2;
		ShowDestroyed();
		if ( !HasExplosion )
		{
			EntityEffects.Explode( GameObject, attacker, middle, radius, damage );
			return;
		}
		var blast = new GameObject( true, "blast" ) { NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved, WorldPosition = middle };
		var area = blast.AddComponent<RadiusDamage>( false );
		(area.Radius, area.DamageAmount, area.Occlusion, area.DamageOnEnabled) = (radius, damage, true, false);
		area.Attacker = attacker.IsValid() ? attacker : blast;
		area.Ignore = GameObject;
		area.DamageTags = new TagSet( ["explosion"] );
		area.Apply();
		blast.Destroy();
	}

	/// <summary>For a sound that outlasts the vehicle.</summary>
	private protected void PlayBehind( string sound )
	{
		if ( Library?.Find( sound ) is { } found ) Sound.Play( found.Event, WorldPosition );
	}
}
