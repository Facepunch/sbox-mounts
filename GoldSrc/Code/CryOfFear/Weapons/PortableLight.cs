using GoldSrc.Bsp;
using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Hide]
public abstract class PortableLight : MeleeWeapon
{
	const float BeamDistance = 700;

	[Sync( SyncFlags.FromHost )] internal bool Lit { get; private set; }
	TimeUntil? _lampAt;
	TimeUntil _nextToggle;
	SpotLight _beam;

	internal abstract string CookieName { get; }
	internal abstract string ToggleSequence { get; }
	internal virtual string ToggleSound => null;
	internal virtual float ToggleDelay => 0;
	internal virtual float? AutoLightDelay => null;
	internal virtual bool KeepLampMode => false;
	internal virtual bool BeamAvailable => true;

	internal override Angles StrikePunch => default;
	internal override string SwingSample => "weapons/mobile/punch_swing.wav";
	internal override string ImpactSample( bool flesh ) => "weapons/mobile/punch_smack.wav";

	internal override void Configure()
	{
		base.Configure();
		HoldType = WeaponHolds.Throwable;
		PrimaryAutomatic = false;
		PrimaryDelay = 0.5f;
		SecondaryDelay = 1;
		Ballistics = new() { Damage = 5, Range = 32, Radius = 0 };
	}

	public override bool CanPrimaryAttack() => _lampAt is null && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => _lampAt is null && NextPrimaryFire <= 0 && base.CanSecondaryAttack();

	public override void PrimaryAttack()
	{
		SetNextFire( PrimaryDelay );
		BeginToggle();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginToggle()
	{
		if ( !IsActive || !Owner.IsValid() || _lampAt is not null || _nextToggle > 0 ) return;
		_nextToggle = PrimaryDelay;
		PlayToggle( ToggleSequence );
		if ( ToggleDelay > 0 ) _lampAt = ToggleDelay;
		else SetLamp( !Lit );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayToggle( string sequence )
	{
		if ( IsProxy ) return;
		SetNextFire( PrimaryDelay );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( sequence );
	}

	protected override void OnEquipped()
	{
		base.OnEquipped();
		if ( Networking.IsHost && !Lit && AutoLightDelay is { } delay ) _lampAt = delay;
	}

	protected override void OnHolstered()
	{
		_lampAt = null;
		if ( Networking.IsHost && !KeepLampMode ) SetLamp( false );
		if ( _beam.IsValid() ) _beam.Enabled = false;
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		if ( _beam.IsValid() ) _beam.Enabled = false;
		base.OnDisabled();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && IsActive && _lampAt is { } time && time <= 0 )
		{
			_lampAt = null;
			SetLamp( !Lit );
		}
		if ( !Application.IsDedicatedServer ) UpdateBeam();
	}

	void SetLamp( bool value )
	{
		if ( Lit == value ) return;
		Lit = value;
		if ( ToggleSound is { } sample && Owner.IsValid() )
			ContentMount?.NpcAudio.Emit( sample, Owner.EyePosition, attenuation: 0.8f );
	}

	void UpdateBeam()
	{
		if ( !Lit || !BeamAvailable || !IsActive || !Owner.IsValid() )
		{
			if ( _beam.IsValid() ) _beam.Enabled = false;
			return;
		}

		var eye = Owner.EyeTransform;
		var source = eye.PointToWorld( new Vector3( 5, -4, -4 ) );
		var placement = Scene.Trace.Ray( eye.Position, source )
			.IgnoreGameObjectHierarchy( Owner.GameObject ).WithoutTags( "trigger" ).Run();
		if ( placement.Hit ) source = placement.EndPosition + placement.Normal;

		if ( !_beam.IsValid() )
		{
			var lamp = new GameObject( GameObject, false, "Portable light beam" ) { NetworkMode = NetworkMode.Never };
			_beam = lamp.AddComponent<SpotLight>();
			_beam.Radius = BeamDistance;
			_beam.ConeInner = 22;
			_beam.ConeOuter = 35;
			_beam.LightColor = new Color( 1.6f, 1.6f, 1.6f );
			_beam.Shadows = true;
			_beam.Cookie = Texture.Load( $"mount://cof/gfx/{CookieName}.tga.vtex" );
			lamp.Enabled = true;
		}
		_beam.WorldPosition = source;
		_beam.WorldRotation = eye.Rotation;
		_beam.Enabled = true;
	}

	internal static void MountCookies( CryOfFearMount mount, MountContext context )
	{
		foreach ( var name in new[] { "flashlight", "flashlight2" } )
		{
			var path = $"gfx/{name}.tga";
			if ( mount.FindFile( path ) is { } file )
				context.Add( ResourceType.Texture, path, new CookieLoader( file ) );
		}
	}

	sealed class CookieLoader( string file ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			if ( SkyImage.Load( Host.FileSystem, file ) is not { } image ) return null;
			return Texture.Create( image.Width, image.Height, ImageFormat.RGBA8888_LINEAR )
				.WithName( Path ).WithData( image.Rgba ).WithMips().Finish();
		}
	}
}
