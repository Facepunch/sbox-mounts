namespace Source1.JabroniBrawl;

public sealed class ThrownSmokeGrenade : ThrownGrenade, ISmokeCloud
{
	const float CloudDuration = 20;
	const float FogRadius = 150;

	[Sync( SyncFlags.FromHost )] TimeUntil SmokeEnd { get; set; }
	public bool Smoking => SmokeEnd.Absolute > 0;
	bool _presented;

	protected override string BounceSound => "JB.Weapon.Grenade_Smoke.Bounce";
	protected override string ExplosionSound => "JB.Weapon.Grenade_Smoke.Explode";

	protected override bool Simulate()
	{
		if ( !Smoking ) return true;
		if ( SmokeEnd <= 0 ) GameObject.Destroy();
		return false;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer || !Smoking || _presented ) return;
		_presented = true;
		Visual?.Destroy();

		// The third PCF child is a screen-space sprite. SmokeFog handles the local overlay.
		if ( SmokeEnd > CloudDuration - 2 )
			MountedEffects.Attach( "jb_grenade_smoke_burst", GameObject, MountName );
		MountedEffects.Attach( "jb_grenade_smoke_cloud", GameObject, MountName );
		SmokeFog.Ensure( Scene );
	}

	protected override void Expire()
	{
		var ground = Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * 32 ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "projectile", "trigger" ).Run();
		if ( ground.Hit && !ground.StartedSolid ) WorldPosition = ground.HitPosition + ground.Normal * 0.6f;
		WorldRotation = Rotation.Identity;
		Velocity = Vector3.Zero;
		SmokeEnd = CloudDuration;
		PlayBurst();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayBurst()
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( ExplosionSound, MountName ) is { } sound )
			Sound.Play( sound, WorldPosition );
	}

	public float FogAlpha( Vector3 eye )
	{
		if ( !Smoking || SmokeEnd <= 0 ) return 0;
		var age = CloudDuration - SmokeEnd;
		var fade = (age / 0.8f).Clamp( 0, 1 ) * ((float)SmokeEnd / 2).Clamp( 0, 1 );
		var distance = (WorldPosition + Vector3.Up * 32).Distance( eye );
		return (1 - distance / FogRadius).Clamp( 0, 1 ) * fade;
	}
}
