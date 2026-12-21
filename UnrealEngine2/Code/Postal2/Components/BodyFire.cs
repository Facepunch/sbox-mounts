using Sandbox;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class BodyFire : Component
{
	[Property] public GameObject Effect { get; set; }
	[Property] public float Health { get; set; }
	[Property] public float Lifetime { get; set; }
	[Property] public float DamagePerSecond { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnFadeChanged ) )] internal bool Fading { get; set; }
	MountedPawn victim;
	internal GameObject Attacker { get; private set; }
	float remaining, pending, rate;

	internal void Ignite( MountedPawn pawn, GameObject source )
	{
		victim = pawn;
		Attacker = source;
		remaining = Lifetime;
		rate = pawn.FireScale == 1 ? pawn.Health / Lifetime : DamagePerSecond;
	}

	internal void Cool( float amount )
	{
		if ( Health <= 0 ) return;
		Health -= amount;
		if ( Health <= 0 ) GameObject.Destroy();
	}

	protected override void OnStart()
	{
		if ( !Fading && !Application.IsDedicatedServer ) Effect.Clone( global::Transform.Zero, GameObject );
	}

	void OnFadeChanged( bool before, bool after )
	{
		if ( !after || Application.IsDedicatedServer ) return;
		foreach ( var emitter in GetComponentsInChildren<ParticleEmitter>() ) emitter.Enabled = false;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Fading ) return;
		if ( remaining > 0 && victim.IsValid() && victim.Health > 0 )
		{
			float delta = System.MathF.Min( Time.Delta, remaining );
			remaining -= delta;
			pending += rate * delta;
			int amount = remaining == 0 ? (int)System.MathF.Round( pending ) : (int)pending;
			if ( amount * victim.BurnDamageScale * victim.FireScale >= 1 )
			{
				pending -= amount;
				var hit = new DamageInfo( amount, Attacker, GameObject ) { Position = WorldPosition, Origin = WorldPosition };
				hit.Tags.Add( "burn" );
				((IDamageable)victim).OnDamage( hit );
			}
			if ( remaining > 0 ) return;
		}
		GameObject.Destroy();
	}
}
