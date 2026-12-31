namespace Source1.JabroniBrawl;

public sealed class Pistol : BulletWeapon
{
	// Standard jb_wep_pistol_fart settings, without the Fart Cops streak modifier.
	const float Boost = 740;
	const float BlastRadius = 75;
	const float ConeAngle = 110;
	const float BlastDamage = 175;

	public override bool CanSecondaryAttack() => HasOwner && !IsDeploying && !IsReloading && NextSecondaryFire <= 0;

	public override void SecondaryAttack()
	{
		var player = Owner;
		if ( !player.IsValid() || !player.Body.IsValid() ) return;

		var forward = AimRay.Forward;
		var origin = player.WorldPosition + Vector3.Up * (player.CurrentHeight * 0.5f);
		var hit = BlastBehind( player, origin, -forward );
		player.Body.Velocity += forward * Boost;
		PlayBlast( origin, -forward, hit );
	}

	bool BlastBehind( PlayerController player, Vector3 origin, Vector3 direction )
	{
		var hit = false;
		var targets = Scene.FindInPhysics( new Sphere( origin, BlastRadius ) )
			.Select( obj => obj.GetComponentInParent<IDamageable>() ).OfType<Component>().Distinct().ToArray();
		foreach ( var target in targets )
		{
			if ( !target.IsValid() || target.GameObject.Root == player.GameObject.Root || target is Prop ) continue;
			var center = target.GameObject.GetBounds().Center;
			if ( center.Distance( origin ) > BlastRadius || Vector3.GetAngle( center - origin, direction ) > ConeAngle * 0.5f ) continue;
			var trace = Scene.Trace.Ray( origin, center ).IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" ).Run();
			if ( !trace.Hit || trace.GameObject?.GetComponentInParent<IDamageable>() != target ) continue;

			ShootBullet( trace, BlastDamage, 0, ["nervegas"], hitboxTags: false );
			hit = true;
		}
		return hit;
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PlayBlast( Vector3 origin, Vector3 direction, bool hit )
	{
		if ( Application.IsDedicatedServer ) return;
		Sounds.PlayWeaponSound( this, SourceWaterMap.IsUnderwater( Scene, origin ) ? "special2" : "special1" );
		if ( hit ) Sounds.PlayWeaponSound( this, "special3" );
		MountedEffects.Spawn( "jb_fart_catastrophic_tiny", new Transform( origin, Rotation.LookAt( direction ) ), Mount.GameId );
	}
}
