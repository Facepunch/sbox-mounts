namespace Source1.JabroniBrawl;

public sealed class ThrownHallucinationGrenade : GasGrenadeCloud
{
	const float ConfettiInterval = 1.5f;
	TimeUntil _nextConfetti;

	protected override float TrailWidth => 8;
	protected override Color TrailTint => new Color32( 40, 40, 255, 64 );
	protected override float CloudDuration => 15;
	protected override bool FallsAfterBurst => true;
	protected override string BounceSound => "JB.Projectile.Grenade_Gas.Bounce";
	protected override string ExplosionSound => "JB.Projectile.Grenade_Gas.Explode";

	protected override void DamageCloud()
		=> Hl2.NpcBlast.RadiusDamage( Scene, WorldPosition + Vector3.Up, Radius, Damage,
			Attacker.IsValid() ? Attacker : GameObject, ["nervegas", "prevent_physics_force"], GameObject,
			pushProps: false, afterHit: HallucinationExposure.Apply );

	protected override void UpdateCloud()
	{
		if ( _nextConfetti > 0 ) return;
		_nextConfetti = ConfettiInterval;
		// The spent canister simulates as a point. Leave room above the floor for the confetti sprites.
		var findAir = Scene.Trace.Ray( WorldPosition + Vector3.Up * 16, WorldPosition + Vector3.Up )
			.Size( Vector3.One * 8 ).WithoutTags( "projectile", "trigger" ).Run();
		if ( !findAir.StartedSolid )
			PlayConfetti( findAir.EndPosition + (findAir.Hit ? findAir.Normal * 0.5f : Vector3.Zero), MountName );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PlayConfetti( Vector3 position, string mount )
	{
		if ( Application.IsDedicatedServer ) return;
		MountedEffects.Spawn( "jb_chaff_confetti", new Transform( position ), mount );
	}
}
