using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class AirTank : MapEntity, Component.ITriggerListener, Component.IDamageable
{
	[Property, Sync( SyncFlags.FromHost )] public float Health { get; set; } = 20;
	public float MaxHealth => 20;
	[Property] public BoxCollider TouchVolume { get; set; }
	TimeUntil? _recharge;

	void ITriggerListener.OnTriggerEnter( Collider other ) => Touch( other );

	void Touch( Collider other )
	{
		if ( !Networking.IsHost || !CanTrigger || !other.IsValid() ||
			other.GetComponentInParent<PlayerController>() is not { } player ) return;
		var mount = Sandbox.Mounting.Directory.Get( "hl1" ) as HalfLifeMount;
		if ( _recharge.HasValue )
		{
			mount?.NpcAudio.Emit( "player/pl_swim2.wav", WorldPosition );
			return;
		}
		player.GetComponent<AirSupply>()?.Refill();
		_recharge = 30;
		mount?.NpcAudio.Emit( "doors/aliendoor3.wav", WorldPosition );
		Fire( OnTrigger, GameObject, 1 );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || _recharge is not { } remaining || remaining > 0 ) return;
		_recharge = null;
		Fire( OnTrigger, GameObject );
		if ( !CanTrigger || !TouchVolume.IsValid() ) return;
		foreach ( var other in TouchVolume.Touching )
		{
			Touch( other );
			if ( _recharge.HasValue || !CanTrigger ) break;
		}
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || Health <= 0 || damage.Damage <= 0 ) return;
		Health -= damage.Damage;
		if ( Health > 0 ) return;
		GetComponent<BoxCollider>().Enabled = false;
		var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * 32 )
			.IgnoreGameObjectHierarchy( GameObject ).Run();
		Blast.Detonate( GameObject, damage.Attacker, hit.Hit ? hit.EndPosition : WorldPosition, hit.Normal, 50, hit.Hit );
		Kill();
	}
}
