using System;

namespace EvolutionEngine;

/// <summary>Breaks when its health runs out. A crate then leaves supplies and a barrel explodes.</summary>
[Title( "Breakable Container" ), Category( "Warframe" )]
public sealed class BreakableContainer : Component, Component.IDamageable
{
	/// <summary>Seconds that the wreck stays.</summary>
	const float WreckTime = 10;

	[Property, Sync( SyncFlags.FromHost )] public float Health { get; set; }
	[Property] public float MaxHealth { get; set; }
	/// <summary>Replaces the model once this is broken. Without one nothing stays behind.</summary>
	[Property] public string WreckModel { get; set; }
	/// <summary>Names of items to choose from.</summary>
	[Property] public List<string> Contents { get; set; } = [];
	[Property] public int ContentCount { get; set; }
	[Property] public float BlastDamage { get; set; }
	[Property] public float BlastRadius { get; set; }

	[Sync( SyncFlags.FromHost ), Change( nameof( OnBrokenChanged ) )] bool Broken { get; set; }

	TimeSince _broken;

	protected override void OnStart()
	{
		// For players who join after it broke.
		if ( Broken ) ShowWreck();
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || Broken || damage.Damage <= 0 ) return;
		Health -= damage.Damage;
		if ( Health <= 0 ) Break( damage.Attacker );
	}

	void Break( GameObject attacker )
	{
		var bounds = GameObject.GetBounds();
		// Set this before the blast, which can reach other barrels that reach back.
		Broken = true;
		_broken = 0;
		PlayBreakSound();
		if ( BlastDamage > 0 ) EntityEffects.Explode( GameObject, attacker, bounds.Center, BlastRadius, BlastDamage );
		for ( int i = 0; i < ContentCount && Contents.Count > 0; i++ )
			EntityEffects.SpawnItem( Game.Random.FromList( Contents ), bounds.Center + Vector3.Random.WithZ( 0 ) * 12 + Vector3.Up * i * 12 );

		// The wreck doesn't fall, so one in the air would hang there.
		var ground = Scene.Trace.Ray( bounds.Center, bounds.Center.WithZ( bounds.Mins.z - 8 ) ).IgnoreGameObjectHierarchy( GameObject ).IgnoreDynamic().Run();
		if ( string.IsNullOrEmpty( WreckModel ) || !ground.Hit ) GameObject.Destroy();
		else ShowWreck();
	}

	void OnBrokenChanged( bool before, bool broken ) => ShowWreck();

	void ShowWreck()
	{
		if ( !Broken || string.IsNullOrEmpty( WreckModel ) ) return;
		if ( GetComponent<ModelRenderer>() is { } renderer ) renderer.Model = Model.Load( WreckModel );
		if ( GetComponent<Rigidbody>() is { } body ) body.MotionEnabled = false;
		if ( GetComponent<Collider>() is { } collider ) collider.Enabled = false;
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost && Broken && _broken > WreckTime ) GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayBreakSound() => EntityEffects.PlaySound( WorldPosition, "sounds/impacts/melee/impact-melee-metal.sound" );
}
