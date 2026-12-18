using System;

namespace Source1.JabroniBrawl;

public sealed class ShockRifle : BulletWeapon
{
	internal const float OrbDelay = 0.47f;
	const float BeamRange = 16000;
	const float ComboDistance = 35;
	const float OrbSpeed = 750;
	TimeUntil _nextBeamCombo;
	TimeUntil _nextOrbShot;

	public ShockRifle()
	{
		PrimaryDelay = 0.7f;
		SecondaryDelay = OrbDelay;
		SecondaryAutomatic = true;
		TracerFrequency = 1;
		Ballistics = Ballistics with { Range = BeamRange };
		AttackDamageTags = ["shock"];
	}

	internal override bool UseDefaultMuzzleFlash => false;
	protected override bool UseSpreadDisk => true;
	public override Vector2 CurrentSpread => SpreadDegrees( 0.0001f );
	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();
	public override bool CanSecondaryAttack() => !IsDeploying && !IsReloading && NextSecondaryFire <= 0 && HasSecondaryAmmo();

	protected override SceneTraceResult[] TraceVolley( int count, Vector2 spread )
	{
		var hits = base.TraceVolley( count, spread );
		SetNextSecondaryFire( SecondaryDelay );
		TriggerOrbs();
		return hits;
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void TriggerOrbs()
	{
		if ( !IsActive || IsReloading || _nextBeamCombo > 0 || _nextOrbShot > 0 || !Attacker.IsValid() ) return;
		_nextBeamCombo = PrimaryDelay;

		// Jabroni checks nearby orbs against the full aim segment after its ordinary bullet trace.
		var aim = AimRay;
		foreach ( var orb in Scene.GetAllComponents<ShockOrb>().ToArray() )
		{
			var distance = Math.Clamp( (orb.WorldPosition - aim.Position).Dot( aim.Forward ), 0, BeamRange );
			if ( orb.WorldPosition.DistanceSquared( aim.Project( distance ) ) < ComboDistance * ComboDistance )
				orb.Combo( Attacker );
		}
	}

	public override void SecondaryAttack()
	{
		if ( !FiresUnderwater && BlockSubmergedShot( blockBothTriggers: true ) ) return;
		SetNextFire( SecondaryDelay );
		LaunchOrb();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void LaunchOrb()
	{
		if ( !IsActive || IsDeploying || IsReloading || _nextOrbShot > 0 || !Attacker.IsValid() || !TakePrimaryAmmo() ) return;
		_nextOrbShot = SecondaryDelay;

		var aim = AimRay;
		var direction = Rotation.LookAt( aim.Forward );
		var launch = aim.Project( 18 ) + direction.Right * 8 - direction.Up * 5;
		var clearance = Scene.Trace.Ray( aim.Position, launch ).IgnoreGameObjectHierarchy( AimIgnoreRoot )
			.WithoutTags( "trigger", "projectile" ).Run();
		var origin = clearance.StartedSolid ? aim.Position : clearance.EndPosition;
		Projectile.Spawn<ShockOrb>( Attacker, Mount.GameId, origin, aim.Forward * OrbSpeed, 70, 70,
			"models/effects/combineball.mdl", weapon: this );
		PresentOrbShot( Game.Random.Int( 2, 3 ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentOrbShot( int clip )
	{
		TimeSinceShoot = 0;
		Sounds.PlayWeaponSound( this, "double_shot" );
		if ( WeaponModel is SourceViewModel view ) view.OnAlternateAttack( $"shoot{clip}", muzzleFlash: false );
		else WeaponModel?.OnAttack();
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void DrawTracer( Vector3 start, Vector3 end ) => ShockBeam.Create( start, end );
}
