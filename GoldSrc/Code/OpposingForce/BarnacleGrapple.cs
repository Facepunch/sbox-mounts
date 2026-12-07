using GoldSrc.HalfLife;

namespace GoldSrc.OpposingForce;

[Title( "Barnacle Grapple" ), Category( "Opposing Force" )]
[WeaponPickup( "bgrap", null, 0, WeaponBucket.Equipment, 0, ClassName = "grapple", Mount = "opfor", SelectionBucket = 0, Weight = 21 )]
public sealed class BarnacleGrapple : StudioWeapon
{
	private const float HoldTimeout = 0.25f;
	private TimeUntil _held, _windup, _ready;
	private bool _starting;
	private Vector3 _direction;
	private GrappleTongue _tongue;
	private SoundHandle _pullSound;

	internal override string DeploySequence => "up";
	internal override bool CanIdle => !_starting && !_tongue.IsValid() && !_pullSound.IsValid();
	internal override (string Name, float? Delay) IdleAnimation => Game.Random.Float() switch
	{
		<= 0.5f => ("longidle", 10),
		<= 0.95f => ("breathe", 77f / 30),
		_ => ("cough", 4.6f)
	};

	internal override void Configure()
	{
		HoldType = WeaponHolds.Rifle;
		PrimaryAutomatic = true;
		PrimaryDelay = 0.1f;
		SecondaryDelay = 1;
		UsesAmmo = false;
		UsesClips = false;
	}

	public override Ray AimRay => Owner.IsValid() ? Owner.EyeTransform.ForwardRay : base.AimRay;
	internal Vector3 AttackDirection => _direction;

	public override void PrimaryAttack() => Hold( AimRay );

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void Hold( Ray ray )
	{
		if ( !IsActive || !Owner.IsValid() || !ray.Position.IsFinite || !ray.Forward.IsFinite ||
			ray.Position.Distance( Owner.EyePosition ) > 96 || ray.Forward.IsNearlyZero() ) return;

		_held = HoldTimeout;
		_direction = ray.Forward.Normal;
		if ( _starting || _tongue.IsValid() || _ready > 0 ) return;
		_starting = true;
		_windup = WeaponDamage.Deathmatch ? 0 : 0.35f;
		ShowSequence( "fire", "weapons/bgrapple_fire.wav" );
	}

	public override void SecondaryAttack() => Release();

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void Release() => StopPull( true );

	protected override void Think()
	{
		base.Think();
		if ( IsActive && !IsProxy && Input.Released( "attack1" ) ) Release();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _pullSound.IsValid() ) _pullSound.Position = WorldPosition;
		if ( !Networking.IsHost || (!_starting && !_tongue.IsValid()) ) return;

		if ( !IsActive || !Owner.IsValid() || _held <= 0 )
		{
			StopPull( IsActive );
			return;
		}

		if ( !_starting || _windup > 0 ) return;
		_starting = false;
		var rotation = Rotation.LookAt( _direction );
		var eye = Owner.EyePosition;
		var muzzle = eye + rotation.Forward * 16 + rotation.Right * 8 - rotation.Up * 8;
		var cover = Scene.Trace.Ray( eye, muzzle ).IgnoreGameObjectHierarchy( Owner.GameObject ).Run();
		_tongue = GrappleTongue.Launch( this, cover.EndPosition, _direction );
		ShowSequence( "firewaiting", "weapons/bgrapple_wait.wav" );
	}

	internal void Latch( bool movesPlayer ) => ShowSequence( movesPlayer ? "firetravel" : "firereached", "weapons/bgrapple_impact.wav", movesPlayer );

	internal void StopPull( bool playRelease )
	{
		if ( !_starting && !_tongue.IsValid() ) return;
		_starting = false;
		_ready = 1;
		var tongue = _tongue;
		_tongue = null;
		if ( tongue.IsValid() ) tongue.GameObject.Destroy();
		ShowEnd( playRelease );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowSequence( string sequence, string sound, bool pulling = false )
	{
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( sequence, holdLastFrame: true );
		PlaySample( sound );
		if ( pulling ) _pullSound = PlaySample( "weapons/bgrapple_pull.wav" );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowEnd( bool playRelease )
	{
		StopSound();
		if ( !playRelease ) return;
		SetNextFire( 1 );
		PlaySample( "weapons/bgrapple_release.wav" );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( "firerelease", idleAfter: 1 );
	}

	protected override void OnHolstered()
	{
		if ( Networking.IsHost ) StopPull( false );
		StopSound();
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		if ( Networking.IsHost ) StopPull( false );
		StopSound();
		base.OnDisabled();
	}

	private void StopSound()
	{
		_pullSound?.Stop();
		_pullSound = null;
	}
}
