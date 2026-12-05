using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Dynamite" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "dynamite", "dynamite", 20, WeaponBucket.Explosive, 5, SelectionBucket = 4, Weight = 10, SkipAutoSelect = true, Mount = "bhl" )]
public sealed class Dynamite : PinGrenadeWeapon
{
	const float FuseLength = 5;
	const int BoxBody = 2;
	SoundHandle _fuseSound;

	internal override string DeploySequence => "DYNAMITE_DEPLOY";
	internal override string WorldModelPath => "models/w_dynamite.mdl";
	internal override string PinSequence => "DYNAMITE_PREPARE";
	internal override string WindupSequence => "DYNAMITE_THROW";
	internal override float MinimumPinTime => 0.4f;
	internal override float ThrowWindup => 0.2f;
	internal override float RedrawDelay => 0.64f;
	internal override bool CanPullPin => Owner.IsValid() && !WaterBody.Find( Scene, Owner.EyePosition ).IsValid();
	internal override (string Name, float? Delay) IdleAnimation => (Game.Random.Int( 1, 2 ) == 1 ? "DYNAMITE_IDLE1" : "DYNAMITE_IDLE2", null);
	internal override bool UsesViewSequence( string name ) => name.StartsWith( "DYNAMITE_", System.StringComparison.OrdinalIgnoreCase );

	internal override void Configure()
	{
		base.Configure();
		StartingAmmo = 1;
		DeployTime = 1;
		PrimaryDelay = SecondaryDelay = 1.65f;
	}

	public override bool CanSecondaryAttack() => CanPrime && NextPrimaryFire <= 0 && NextSecondaryFire <= 0;
	public override void SecondaryAttack() => Prime( true );

	internal void ApplyMapBody( int body )
	{
		if ( body != BoxBody ) return;
		StartingAmmo = 5;
		GetComponent<SkinnedModelRenderer>( true )?.SetBodyGroup( "dynamite", BoxBody );
	}

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is not { } renderer ) return;
		renderer.SetBodyGroup( "arms", 1 );
		renderer.SetBodyGroup( "leg", 2 );
	}

	internal override Vector3 LaunchOrigin( Vector3 direction )
	{
		var basis = Rotation.LookAt( direction );
		var ray = new Ray( Owner.EyePosition - basis.Right * 10 + basis.Up * 5, direction );
		return BulletTrace( ray, 16, 2 ).Run().EndPosition;
	}

	internal override string LaunchGrenade( Vector3 origin, Vector3 direction, float pitch, float pinAge )
	{
		var velocity = direction * 600 + Rotation.LookAt( direction ).Right * 200;
		if ( Underhand ) velocity *= 0.8f;
		DynamiteCharge.Throw( Owner.GameObject, origin, velocity + Owner.Velocity, FuseLength - pinAge, ContentMount );
		return null;
	}

	internal override void OnPrimePresentation( bool primed )
	{
		StopFuse();
		if ( primed ) _fuseSound = PlaySample( DynamiteCharge.FuseSample, 0.25f, Game.Random.Float( 1, 1.2f ) );
		else SetNextSecondaryFire( SecondaryDelay );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _fuseSound.IsValid() ) _fuseSound.Position = Owner.IsValid() ? Owner.EyePosition : WorldPosition;
	}

	protected override void OnHolstered()
	{
		StopFuse();
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		StopFuse();
		base.OnDisabled();
	}

	void StopFuse()
	{
		_fuseSound?.Stop();
		_fuseSound = null;
	}
}
