using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed partial class BoxLauncher : Weapon
{
	[Property] public GameObject Box { get; set; }
	[Property] public Material WhiteMaterial { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( ColorChanged ) )] Color nextColor { get; set; }
	Material skin;
	[Property] public Vector3 Offset { get; set; }
	[Property] public float ReleaseDelay { get; set; }
	[Property] public float SpeedVariation { get; set; }
	[Property] public SpeechLine[] FireLines { get; set; }
	[Property] public SpeechLine[] HitLines { get; set; }
	bool spokeOnFire, spokeOnHit;
	TimeUntil speechEnds;
	TimeUntil? release;
	TimeUntil nextShot;

	public override bool CanPrimaryAttack() => !controlled.IsValid() && base.CanPrimaryAttack();

	public override void PrimaryAttack() => Fire( StartTimedShot( SpeedVariation ) );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Fire( float extra )
	{
		if ( !IsActive || controlled.IsValid() || release.HasValue || nextShot > 0 || !HasPrimaryAmmo() || !float.IsFinite( extra ) || extra < 0 || extra > SpeedVariation ) return;
		release = FireTweenDuration + ReleaseDelay / (1 + extra);
		nextShot = FireTweenDuration + PrimaryDelay / (1 + extra);
		Comment( false );
	}

	internal void Comment( bool onHit )
	{
		var lines = onHit ? HitLines : FireLines;
		if ( (onHit ? spokeOnHit : spokeOnFire) || speechEnds > 0 || lines is not { Length: > 0 } || Holder is not PlayerController ) return;
		int index = Game.Random.Int( 0, lines.Length - 1 );
		speechEnds = lines[index].Duration;
		if ( onHit ) spokeOnHit = true;
		else spokeOnFire = true;
		PlayLine( onHit, index );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayLine( bool onHit, int index ) => PlayHolderSound( (onHit ? HitLines : FireLines)[index].LoadSound() );

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( IsActive && ViewModel.IsValid() ) ViewModel.Enabled = !controlled.IsValid();
		if ( !Networking.IsHost || !IsActive || release is not { } delay || delay > 0 ) return;
		release = null;
		var player = Holder as PlayerController;
		var aim = AimRay;
		var rotation = Rotation.LookAt( aim.Forward );
		var muzzle = aim.Position + rotation * Offset;
		if ( !HasProjectileClearance( muzzle ) ) return;
		if ( !TakePrimaryAmmo() ) return;
		var box = Box.Clone( muzzle, rotation );
		if ( nextColor.a > 0 )
		{
			var renderer = box.GetComponentInChildren<ModelRenderer>();
			renderer.Materials.SetOverride( 0, WhiteMaterial );
			renderer.Tint = nextColor;
		}
		var projectile = box.GetComponent<LaunchedBox>();
		projectile.Launcher = this;
		projectile.Launch( Attacker, aim.Forward, player?.Velocity ?? Vector3.Zero );
		box.NetworkSpawn();
		if ( cameraMode )
		{
			controlled = projectile;
			projectile.Controller = this;
		}
		nextColor = new ColorHsv( Game.Random.Float( 0, 360 ), 1, 1 );
	}

	void ColorChanged( Color before, Color after )
	{
		if ( Application.IsDedicatedServer || after.a == 0 ) return;
		skin ??= WhiteMaterial.CreateCopy();
		skin.Set( "g_vColorTint", new Vector3( after.r, after.g, after.b ) );
		ApplyColor( ViewModel );
		ApplyColor( WorldModel );
	}

	void ApplyColor( GameObject model )
	{
		if ( skin is null || !model.IsValid() || model.GetComponentInChildren<ModelRenderer>() is not { } renderer ) return;
		for ( int slot = 2; slot < 4 && slot < renderer.Materials.Count; slot++ )
			renderer.Materials.SetOverride( slot, skin );
	}

	protected override void OnEquipped()
	{
		base.OnEquipped();
		ColorChanged( default, nextColor );
	}

	protected override void OnHolstered()
	{
		release = null;
		if ( Networking.IsHost ) StopControl();
		if ( !IsProxy ) Steering = default;
		base.OnHolstered();
	}
}
