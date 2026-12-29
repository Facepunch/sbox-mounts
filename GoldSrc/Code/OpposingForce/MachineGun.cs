using System;
using GoldSrc.HalfLife;

namespace GoldSrc.OpposingForce;

[Title( "M249" ), Category( "Opposing Force" )]
[WeaponPickup( "saw", MachineGun.AmmoPool, 200, WeaponBucket.Primary, 4, ClassName = "m249", Mount = "opfor", SelectionBucket = 5, Weight = 20 )]
public sealed class MachineGun : OpposingForceRifle
{
	internal const string AmmoPool = "556";
	internal const int MagazineSize = 50;
	private const float ReloadDuration = 3.78f;
	private int _startingBelt;
	private bool _ejectLink;

	internal override int PlayerMuzzleFlash => 40;
	internal override string ReloadSequence => "reload1";
	internal override float IdleAfterReloadStart => ReloadDuration;
	internal override float? IdleAfterShot => 0.2f;
	internal override string ShotSequence => Game.Random.Int( 0, 2 ) switch
	{
		1 => "shoot_7",
		2 => "shoot_8",
		_ => "shoot"
	};
	internal override string ShotSound => "weapons/saw_fire1.wav";
	internal override (string Name, float? Delay) IdleAnimation =>
		Game.Random.Float() <= 0.95f ? ("slowidle", 5) : ("idle2", 6.16f);

	internal override void Configure()
	{
		HoldType = WeaponHolds.Rifle;
		ClipMaxSize = MagazineSize;
		PrimaryDelay = 0.067f;
		ReloadTime = 1;
		CanCancelReload = false;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 15, Range = 8192, Radius = 0 };
	}

	internal override Vector2 PelletSpread
	{
		get
		{
			var spread = Networking.MaxPlayers > 1 ? 0.05234f : 0.0349f;
			if ( Owner is { } owner )
			{
				if ( owner.IsDucking ) spread = Networking.MaxPlayers > 1 ? 0.02618f : 0.01745f;
				else if ( !owner.GroundObject.IsValid() || owner.Velocity.WithZ( 0 ).Length > 1 )
					spread = Networking.MaxPlayers > 1 ? 0.13053f : 0.08716f;
			}
			return Vector2.One * spread;
		}
	}

	public override bool CanSecondaryAttack() => false;

	public override void PrimaryAttack()
	{
		if ( !BelowSurface() ) base.PrimaryAttack();
	}

	protected override void OnReloadStarted()
	{
		_startingBelt = BeltBody( Clip1 );
		ScheduleReloadFinish( "reload1_3", 1.33f, ReloadDuration );
		base.OnReloadStarted();
	}

	internal static int BeltBody( int rounds ) => rounds >= 8 ? 0 : Math.Clamp( 9 - rounds, 0, 8 );

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is { } renderer )
		{
			var belt = WaitingForReloadFinish ? _startingBelt : ReloadLocked ? 0 : BeltBody( Clip1 );
			renderer.SetBodyGroup( "rounds", belt );
		}
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( shot.NoEvents ) return;

		_ejectLink = !_ejectLink;
		EjectShells( 1, false, _ejectLink ? "models/saw_link.mdl" : "models/saw_shell.mdl" );
		if ( !IsProxy && Owner is { ThirdPerson: false } )
			MeleeViewPunch.Apply( Scene.Camera, new Angles( Game.Random.Float( -2, 2 ), Game.Random.Float( -1, 1 ), 0 ) );
	}
}
