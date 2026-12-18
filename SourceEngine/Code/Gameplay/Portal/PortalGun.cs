namespace Source1.Portal;

[Title( "Portal Gun" )]
[Category( "Portal" )]
public sealed class PortalGun : Weapon
{
	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		EntityPrefab.WeaponSet<PortalGun>( "portal", WeaponBucket.Melee, "portalgun", "Portal Gun", "models/weapons/w_portalgun.mdl", "models/weapons/v_portalgun.mdl",
			w =>
			{
				w.DisplayName = "Portal Gun";
				w.HoldType = "tool";
				w.UsesAmmo = false;
				w.UsableByNpcs = false;
				w.PrimaryAutomatic = w.SecondaryAutomatic = true;
				w.PrimaryDelay = w.SecondaryDelay = 0.5f;
			}, v => v.ReplaceHands = false );

	protected override void OnStart()
	{
		base.OnStart();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override void PrimaryAttack() => Fire( false );
	public override void SecondaryAttack() => Fire( true );

	void Fire( bool orange )
	{
		SetNextFire( PrimaryDelay );
		var ray = AimRay;
		var basis = Rotation.LookAt( ray.Forward );
		var start = ray.Position + basis.Forward * 30 + basis.Right * 4 - basis.Up * 5;
		var hit = Scene.Trace.Ray( ray, 56756 ).IgnoreGameObjectHierarchy( GameObject.Root ).WithoutTags( "trigger" ).Run();
		PlayShot( orange, start, ray.Forward, hit.EndPosition, hit.Hit ? hit.Normal : Vector3.Zero, Game.Random.Next() );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PlayShot( bool orange, Vector3 start, Vector3 direction, Vector3 end, Vector3 normal, int seed )
	{
		if ( Application.IsDedicatedServer ) return;
		Sounds.PlayWeaponSound( this, orange ? "double_shot" : "single_shot", seed );
		if ( WeaponModel is SourceViewModel view ) view.OnAlternateAttack( muzzleFlash: false );
		else WeaponModel?.OnAttack();
		if ( Owner is { IsProxy: false, ThirdPerson: false } )
			ViewPunch.Apply( Owner, new Angles( Game.Random.Float( -1, -0.5f ), Game.Random.Float( -1, 1 ), 0 ), reset: false );

		PortalBlast.Spawn( orange, start, direction, end, normal );
	}
}
