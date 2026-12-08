namespace Doom;

public sealed class BossBrain : Component, Component.IDamageable
{
	[Property, Sync( SyncFlags.FromHost )] public float Health { get; set; } = 250;
	[Property] public SoundEvent PainSound { get; set; }
	[Property] public SoundEvent DeathSound { get; set; }
	[Property] public string DestinationMap { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeUntil PainUntil { get; set; }
	[Property] public string ExplosionPath { get; set; }
	[Property] public float UnitScale { get; set; }
	private TimeUntil? exit;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || Health <= 0 || damage.Damage <= 0 ) return;
		Health = System.Math.Max( 0, Health - damage.Damage );
		if ( Health == 0 )
		{
			exit = 120f / 35;
			MapAudio.PlayGlobal( DeathSound );
			Explode();
		}
		else if ( Game.Random.Int( 0, 255 ) < 255 )
		{
			PainUntil = 36f / 35;
			MapAudio.PlayGlobal( PainSound );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Explode()
	{
		if ( Application.IsHeadless || ExplosionPath is null || GameObject.GetPrefab( ExplosionPath ) is not { } prefab ) return;
		var parent = GetComponentInParent<MapInstance>()?.GameObject ?? GameObject.Root;
		var origin = parent.WorldTransform.PointToLocal( WorldPosition );
		for ( int x = -196; x < 320; x += 8 )
		{
			var local = new Vector3( origin.x + x * UnitScale, origin.y - 320 * UnitScale, Game.Random.Int( 0, 255 ) * 2 * UnitScale );
			BrainExplosion.Spawn( prefab, parent, local, UnitScale, 120f / 35 );
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( !Application.IsHeadless && GetComponent<SpriteRenderer>() is { } sprite )
			sprite.CurrentFrameIndex = Health > 0 && PainUntil > 0 ? 1 : 0;
		if ( Networking.IsHost && exit is { } delay && delay <= 0 )
		{
			exit = null;
			EpisodeEnding.Exit( this, DestinationMap );
		}
	}
}
