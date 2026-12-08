using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class RifleBullet : Component
{
	[ConVar( "postal2_super_rifle", Help = "Allow POSTAL 2 rifle rounds to sever limbs and burst heads." )]
	public static bool SuperRifle { get; set; } = true;

	const float Interval = 0.05f;
	Rifle rifle;
	GameObject attacker;
	Vector3 step;
	float damage, speed;
	TimeUntil expiry, next;
	GameObject lastHit;

	internal void Launch( Rifle source, GameObject shooter, Vector3 direction )
	{
		rifle = source;
		attacker = shooter;
		damage = source.Ballistics.Damage;
		speed = source.ProjectileSpeed;
		step = direction * speed * Interval;
		expiry = source.ProjectileLife;
		Advance();
	}

	protected override void OnFixedUpdate()
	{
		if ( expiry <= 0 ) GameObject.Destroy();
		else if ( next <= 0 ) Advance();
	}

	void Advance()
	{
		next = Interval;
		var trace = Scene.Trace.Ray( WorldPosition, WorldPosition + step ).WithoutTags( "trigger", "playerclip" ).UseHitboxes();
		if ( attacker.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( attacker );
		if ( lastHit.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( lastHit );
		var hit = trace.Run();
		WorldPosition = hit.EndPosition;
		if ( !hit.Hit ) return;
		var target = hit.GameObject;
		var damageable = target.GetComponentInParent<IDamageable>();
		bool stops = hit.Body?.BodyType == PhysicsBodyType.Static && damageable is null
			|| target.GetComponentInParent<Prop>() is { IsStatic: true };
		if ( !stops )
		{
			// Retail advances by the target's collision radius plus half-height before the next trace.
			var size = hit.Collider?.GetWorldBounds().Size ?? hit.Body?.GetBounds().Size ?? Vector3.Zero;
			float clearance = (System.MathF.Max( size.x, size.y ) + size.z) * 0.5f;
			WorldPosition += step.Normal * System.MathF.Max( 10 * Units.InchesPerUnit, clearance );
			lastHit = damageable is Component component ? component.GameObject : target;
			// The rifle passes its projectile velocity as the hit momentum.
			BaseCombatWeapon.ShootBullet( hit, damage, speed, attacker, rifle.IsValid() ? rifle.GameObject : null, SuperRifle ? ["bullet", "super_rifle"] : ["bullet"] );
			stops = damageable is Npcs.MountedPawn { RifleHeadScale: 0 };
		}
		if ( rifle.IsValid() ) rifle.ProjectileImpact( new( hit.EndPosition, true, hit.Normal, target, hit.Surface, hit.StartPosition, NoEvents: true ) );
		if ( stops ) GameObject.Destroy();
	}
}
