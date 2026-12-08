using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class GaryHeadWeapon : Weapon
{
	[Property] public GameObject Primary { get; set; }
	[Property] public GameObject Alternate { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public float PointDuration { get; set; }
	[Property] public Vector2 PointSpeed { get; set; }
	[Property] public float Variation { get; set; }
	TimeUntil? release;
	TimeUntil nextShot;
	bool seeking;

	public override void PrimaryAttack() => Point( false );
	public override void SecondaryAttack() => Point( true );

	void Point( bool alternate )
	{
		float speed = alternate ? PointSpeed.y : PointSpeed.x;
		float extra = Game.Random.Float( Variation ) / speed;
		SetNextFire( PointDuration / (speed * (1 + extra)) );
		var parameters = WeaponModel?.Renderer?.Animation.Parameters;
		parameters?.TrySet( "fire_speed_extra", extra );
		parameters?.TryTrigger( alternate ? "alt_Point" : "Point" );
		QueueHead( alternate );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void QueueHead( bool alternate )
	{
		if ( !IsActive || release.HasValue || nextShot > 0 ) return;
		nextShot = PointDuration / ((alternate ? PointSpeed.y : PointSpeed.x) + Variation);
		release = 0.5f;
		seeking = alternate;
	}

	protected override void OnHolstered()
	{
		release = null;
		base.OnHolstered();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || !IsActive || release is not { } time || time > 0 ) return;
		release = null;
		var ray = AimRay;
		var rotation = Rotation.LookAt( ray.Forward );
		var head = (seeking ? Alternate : Primary).Clone( ray.Position + rotation * Offset, rotation );
		head.GetComponent<GaryHead>().Launch( Attacker );
		head.NetworkSpawn();
	}
}
