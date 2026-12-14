namespace IdTech3.jedi;

public enum JediShotKind
{
	Bolt, Hitscan, Melee, Shockwave, Thermal, TripLaser, TripProximity, DetPack
}

/// <summary>One projectile or ray. Times are seconds; distances retain the original game units.</summary>
public sealed record JediShot
{
	public JediShotKind Kind { get; init; } = JediShotKind.Bolt;
	public float Damage
	{
		get; init;
	}
	public float Speed
	{
		get; init;
	}
	public float Radius
	{
		get; init;
	}
	public float Range { get; init; } = 8192;
	public float Lifetime { get; init; } = 10;
	public float SplashDamage
	{
		get; init;
	}
	public float SplashRadius
	{
		get; init;
	}
	public float Gravity
	{
		get; init;
	}
	public float UpBoost
	{
		get; init;
	}
	public float Spread
	{
		get; init;
	}
	public float Yaw
	{
		get; init;
	}
	public int Bounces
	{
		get; init;
	}
	public float Restitution { get; init; } = 1;
	public int Penetrations { get; init; } = 1;
	public int ChargeLevel { get; init; } = 1;
}

public static class JediShotPlan
{
	public static JediShot[] Build( JediWeaponId id, bool secondary, float seconds = 0 )
	{
		var definition = JediWeapons.Get( id );
		var shot = new JediShot { Damage = secondary ? definition.AltDamage : definition.Damage, Speed = secondary ? definition.AltSpeed : definition.Speed };
		int count;
		switch ( id )
		{
			case JediWeaponId.Saber:
				return []; // Physical swept blade, never a projectile plan.
			case JediWeaponId.StunBaton:
				shot = shot with
				{
					Kind = JediShotKind.Melee,
					Range = 8,
					Radius = 6
				};
				break;
			case JediWeaponId.Blaster:
				shot = shot with
				{
					Spread = secondary ? 1.6f : 0
				};
				break;
			case JediWeaponId.Bryar when secondary:
				count = Math.Clamp( (int)(seconds * 1000 + .01f) / 200, 1, 5 );
				shot = shot with
				{
					Damage = (int)(10 * count * (count > 1 ? 1.7 : 1.5)),
					Radius = count * .5f,
					ChargeLevel = count
				};
				break;
			case JediWeaponId.Disruptor:
				count = Math.Clamp( ((int)(seconds * 1000 + .01f) / 50) * 2, 1, 60 );
				shot = shot with
				{
					Kind = JediShotKind.Hitscan,
					Damage = secondary ? 70 + count : 30,
					Penetrations = secondary ? count < 10 ? 1 : count < 20 ? 2 : 3 : 1
				};
				break;
			case JediWeaponId.Bowcaster:
				if ( secondary )
					return [shot with { Radius = 2, Bounces = 3 }];
				count = Math.Clamp( (int)(seconds * 1000 + .01f) / 200, 1, 5 );
				if ( count % 2 == 0 )
					count--;
				return Enumerable.Range( 0, count ).Select( i => shot with { Damage = count == 1 ? 50 : count == 3 ? 40 : 30, Radius = 2, Yaw = (i + .5f - count * .5f) * 5, Spread = 1, ChargeLevel = count } ).ToArray();
			case JediWeaponId.Repeater:
				shot = secondary ? shot with
				{
					Radius = 3,
					Gravity = 800,
					UpBoost = 40,
					SplashDamage = 60,
					SplashRadius = 128
				} : shot with
				{
					Spread = 1.4f
				};
				break;
			case JediWeaponId.Demp2:
				count = Math.Clamp( (int)(seconds * 1000 + .01f) / 700, 1, 3 );
				shot = secondary ? shot with
				{
					Kind = JediShotKind.Shockwave,
					Damage = seconds < .7f ? 1 : (int)(8 * Math.Max( 1, count * .8f )),
					Range = 4096,
					SplashRadius = 200 * Math.Max( 1, count * .6f ),
					ChargeLevel = count
				} : shot with
				{
					Radius = 2
				};
				break;
			case JediWeaponId.Flechette:
				if ( !secondary )
					return Enumerable.Range( 0, 5 ).Select( i => shot with { Radius = 1, Spread = i == 0 ? 0 : 4, Bounces = 6, Restitution = .25f } ).ToArray();
				return Enumerable.Repeat( shot with
				{
					Radius = 3,
					Gravity = 800,
					Bounces = 50,
					Restitution = .65f,
					Lifetime = 2.5f,
					SplashDamage = 60,
					SplashRadius = 128
				}, 2 ).ToArray();
			case JediWeaponId.RocketLauncher:
				shot = shot with
				{
					Radius = 3,
					SplashDamage = 100,
					SplashRadius = 160
				};
				break;
			case JediWeaponId.Thermal:
				shot = shot with
				{
					Kind = JediShotKind.Thermal,
					Speed = 900 * Math.Clamp( seconds / .9f, .15f, 1 ),
					Radius = 3,
					Gravity = 800,
					UpBoost = 120,
					Lifetime = 3.5f,
					SplashDamage = 90,
					SplashRadius = 128,
					Bounces = secondary ? 0 : -1,
					Restitution = .65f
				};
				break;
			case JediWeaponId.TripMine:
				shot = shot with
				{
					Kind = secondary ? JediShotKind.TripProximity : JediShotKind.TripLaser,
					Speed = secondary ? 512 : 256,
					Radius = 1.5f,
					Gravity = 800,
					Lifetime = float.PositiveInfinity,
					SplashDamage = 105,
					SplashRadius = 256
				};
				break;
			case JediWeaponId.DetPack:
				if ( secondary )
					return [];
				shot = shot with
				{
					Kind = JediShotKind.DetPack,
					Radius = 2,
					Gravity = 800,
					Lifetime = float.PositiveInfinity,
					SplashDamage = 200,
					SplashRadius = 200
				};
				break;
			case JediWeaponId.Concussion:
				shot = secondary ? shot with
				{
					Kind = JediShotKind.Hitscan,
					Penetrations = 3
				} : shot with
				{
					Radius = 3,
					SplashDamage = 40,
					SplashRadius = 200
				};
				break;
		}
		return [shot];
	}
}
