namespace Quake;

[Hide]
public class LeapContact : Component, Component.ICollisionListener
{
	[Property] public Monster Monster { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float Damage { get; set; }
	internal bool InFlight
	{
		get;
		set
		{
			field = value;
			lastVictim = null;
			flightSpeedSquared = 0;
		}
	}
	private IDamageable lastVictim;
	private float flightSpeedSquared;

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost && InFlight )
			flightSpeedSquared = GetComponent<Rigidbody>().Velocity.LengthSquared;
	}

	void ICollisionListener.OnCollisionStart( Collision hit )
	{
		if ( !Networking.IsHost || !InFlight || !Monster.IsValid() || Monster.Health <= 0
			|| flightSpeedSquared <= Speed * Speed || !hit.Other.GameObject.IsValid() ) return;
		var victim = hit.Other.GameObject.GetComponentInParent<IDamageable>();
		if ( victim is null || victim == lastVictim ) return;
		lastVictim = victim;
		OnContact( hit.Other.GameObject );
	}

	protected virtual void OnContact( GameObject target ) => Monster.Hit( target, Game.Random.Float( Damage, Damage + 10 ) );
}
