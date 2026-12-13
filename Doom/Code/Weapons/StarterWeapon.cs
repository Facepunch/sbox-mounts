namespace Doom;

public sealed class StarterWeapon : Weapon
{
	internal const int Pistol = -1, Fist = -2;
	internal static readonly ThingType[] Types = [
		new( Pistol, "pistol", ThingCategory.Weapon, "PISG" ),
		new( Fist, "fist", ThingCategory.Weapon, "PUNG" )
	];

	private TimeSince? swing;
	private bool pending, repeating, accurate;

	protected override bool OnDrop() => ThingId != Fist && base.OnDrop();

	protected override bool WantsPrimaryAttack()
	{
		bool held = base.WantsPrimaryAttack();
		if ( !held ) repeating = false;
		return held;
	}

	public override void PrimaryAttack()
	{
		if ( pending ) Strike();
		accurate = !repeating;
		repeating = true;
		swing = 0;
		pending = true;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsProxy && IsHeld && pending && swing is { } elapsed && elapsed >= 4f / 35 )
			Strike();
	}

	private void Strike()
	{
		pending = false;
		if ( ThingId == Pistol )
		{
			if ( TakePrimaryAmmo( 1 ) ) FireHitscan( accurate ? 0 : 360f / 16384 );
			return;
		}

		var aim = AimRay;
		float yaw = (Game.Random.Int( 0, 255 ) - Game.Random.Int( 0, 255 )) * (360f / 16384);
		var hit = BulletTrace( new Ray( aim.Position, Rotation.FromYaw( yaw ) * aim.Forward ), Ballistics.Range, 0 ).Run();
		if ( !hit.GameObject.IsValid() || hit.GameObject.GetComponentInParent<IDamageable>() is not Component target ) return;
		int damage = Game.Random.Int( 1, 10 ) * 2;
		if ( Owner is { IsValid: true } player )
		{
			var direction = target.WorldPosition - player.WorldPosition;
			player.EyeAngles = player.EyeAngles.WithYaw( direction.EulerAngles.yaw );
			if ( player.GetComponent<Berserk>().IsValid() ) damage *= 10;
		}
		ShootBullet( hit, damage, 0, hitboxTags: false );
		ShootEffects();
	}

	protected override void OnHolstered()
	{
		swing = null;
		pending = repeating = false;
		base.OnHolstered();
	}

	protected override void DrawFirstPerson( Painter painter, Vector2 center )
	{
		int tic = swing is { } elapsed ? (int)(elapsed * 35) : -1;
		UpdateReadyBob( tic, ThingId == Pistol ? 19 : 22 );
		if ( ThingId == Pistol )
		{
			DrawFrame( painter, center, tic switch { >= 4 and < 10 or >= 14 and < 19 => 1, >= 10 and < 14 => 2, _ => 0 } );
			if ( tic is >= 4 and < 11 ) DrawFrame( painter, center, 3 );
		}
		else
			DrawFrame( painter, center, tic switch { >= 0 and < 4 or >= 17 and < 22 => 1, >= 4 and < 8 or >= 13 and < 17 => 2, >= 8 and < 13 => 3, _ => 0 } );
	}
}
