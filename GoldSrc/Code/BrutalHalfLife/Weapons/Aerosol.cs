using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Aerosol" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "dynamite", "aerosol", 250, WeaponBucket.Explosive, 6, ClassName = "aerosol", PickupModel = "w_dynamite", SelectionBucket = 4, Weight = 15, Mount = "bhl" )]
public sealed class Aerosol : PinGrenadeWeapon
{
	const int CanFuel = 48;
	const float SprayInterval = 0.03f;
	const float ThrowDelay = 1.1f;
	TimeUntil _nextSpray, _sprayEnds;
	bool _spraying;
	SoundHandle _sound;

	internal override string WorldModelPath => "models/w_dynamite.mdl";
	internal override string DeploySequence => "AEROSOL_DEPLOY";
	internal override string PinSequence => "AEROSOL_TO_INCENDIARY";
	internal override string WindupSequence => "INCENDIARY_THROW";
	internal override float MinimumPinTime => 0.5f;
	internal override float ThrowWindup => 0.2f;
	internal override float RedrawDelay => 0.6f;
	internal override int GrenadeAmmoCost => System.Math.Min( CanFuel, Ammo1 );
	internal override (string Name, float? Delay) IdleAnimation => ("AEROSOL_IDLE1", null);
	internal override bool CanPullPin => Owner.IsValid() && !WaterBody.Find( Scene, Owner.EyePosition ).IsValid();
	internal override bool UsesViewSequence( string name ) =>
		name.StartsWith( "AEROSOL_", System.StringComparison.OrdinalIgnoreCase ) ||
		name.StartsWith( "INCENDIARY_", System.StringComparison.OrdinalIgnoreCase );

	internal override void Configure()
	{
		base.Configure();
		StartingAmmo = CanFuel;
		PrimaryDelay = SprayInterval;
		PrimaryAutomatic = true;
		SecondaryDelay = 0.5f;
		DeployTime = 1;
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "dynamite", 1 );

	protected override void CreateWorldModel()
	{
		base.CreateWorldModel();
		if ( WorldModel?.GetComponent<SkinnedModelRenderer>() is { } renderer ) PosePickup( renderer );
	}

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is not { } renderer ) return;
		renderer.SetBodyGroup( "weapon", 4 );
		renderer.SetBodyGroup( "arms", 1 );
		renderer.SetBodyGroup( "leg", 2 );
	}

	public override void PrimaryAttack() => Spray();
	public override bool CanSecondaryAttack() => IsActive && CanPrime && NextSecondaryFire <= 0;
	public override void SecondaryAttack() => Prime( true );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Spray()
	{
		if ( !IsActive || !CanPrime || _nextSpray > 0 ) return;
		_sprayEnds = 0.15f;
		if ( !_spraying )
		{
			_spraying = true;
			_nextSpray = 0.1f;
			ShowSpray( true );
			return;
		}
		if ( !TakePrimaryAmmo() ) return;

		var launch = OffsetLaunchRay( new Vector3( 16, 4.5f, 0 ) );
		var basis = Rotation.LookAt( launch.Forward );
		var velocity = basis.Forward * Game.Random.Float( 750, 1100 )
			+ basis.Right * Game.Random.Float( -42.5f, 42.5f )
			+ basis.Up * Game.Random.Float( 30, 70 ) + Owner.Velocity * 0.22f;
		NpcProjectile.Fire<AerosolPuff>( Owner.GameObject, null, 1, null, launch.Position, velocity.Normal, velocity.Length );
		_nextSpray = SprayInterval;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowSpray( bool spraying )
	{
		StopSound();
		if ( spraying ) _sound = PlaySample( "ambience/steamjet1.wav", 0.48f );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( spraying ? "AEROSOL_FIRESTART" : "AEROSOL_FIREEND", holdLastFrame: spraying );
		if ( spraying ) PostWeaponEvent( WeaponEvents.Attack );
	}

	internal override Vector3 LaunchOrigin( Vector3 direction )
	{
		var basis = Rotation.LookAt( direction );
		var ray = new Ray( Owner.EyePosition - basis.Right * 10 + basis.Up * 5, direction );
		return BulletTrace( ray, 16, 2 ).Run().EndPosition;
	}

	internal override string LaunchGrenade( Vector3 origin, Vector3 direction, float pitch, float pinAge )
	{
		var velocity = direction * 600 + Rotation.LookAt( direction ).Right * 200 + Owner.Velocity;
		DynamiteCharge.Throw( Owner.GameObject, origin, velocity, 5 - pinAge, ContentMount, aerosol: true );
		return null;
	}

	internal override void OnPrimePresentation( bool primed )
	{
		_spraying = false;
		StopSound();
		if ( primed )
		{
			_sound = PlaySample( DynamiteCharge.FuseSample, 0.25f, Game.Random.Float( 0.4f, 0.5f ) );
			return;
		}

		SetNextFire( ThrowDelay );
		_nextSpray = ThrowDelay;
		PlaySample( "weapons/ignite1.wav", Game.Random.Float( 0.4f, 0.7f ) );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _sound.IsValid() ) _sound.Position = Owner.IsValid() ? Owner.EyePosition : WorldPosition;
		if ( !Networking.IsHost || !_spraying || _sprayEnds > 0 ) return;

		_spraying = false;
		ShowSpray( false );
		if ( IsActive && !HasPrimaryAmmo() ) Inventory.Remove( this );
	}

	protected override void OnHolstered()
	{
		_spraying = false;
		StopSound();
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		_spraying = false;
		StopSound();
		base.OnDisabled();
	}

	void StopSound()
	{
		_sound?.Stop();
		_sound = null;
	}
}
