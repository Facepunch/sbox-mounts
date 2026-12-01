namespace Source1.Bgt;

public sealed class Tranquilizer : DualFireProjectileWeapon
{
	protected override (Vector3 Origin, Vector3 Velocity) LaunchTransform( Vector3 eye, Vector3 forward, Vector3 inherited, ThrowStyle style ) =>
		(eye, forward * 1900);
}

[WeaponProjectile( Projectile.Kinds.BgtDart, Model = "models/weapons/w_models/w_dart.mdl" )]
public sealed class Dart : Projectile
{
	protected override float Gravity => Scene.PhysicsWorld.Gravity.Length * 0.05f;
	protected override float TraceRadius => 1;

	protected override void Hit( SceneTraceResult tr )
	{
		if ( !tr.HasTag( "source1_sky" ) )
		{
			var character = tr.GameObject?.GetComponentInParent<Character>();
			if ( character.IsValid() ) character.Restrain( asleep: true );
			var player = tr.GameObject?.GetComponentInParent<PlayerController>();
			if ( player.IsValid() ) Stun.Apply( player.GameObject, delay: 0.5f );
			PlayImpact( tr, Npcs.IsCharacter( tr.GameObject ) ? "Weapon_DartGun.ImpactFlesh" : "Weapon_DartGun.Impact", surfaceSound: false );
		}
		GameObject.Destroy();
	}
}
