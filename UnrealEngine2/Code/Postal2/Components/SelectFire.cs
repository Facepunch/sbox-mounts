using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public class SelectFire : DualFirearm
{
	public enum FireMode { Semi, Burst, Auto }
	[Property] public Vector3 SwitchTimes { get; set; }
	[Property] public Vector3 DrawTimes { get; set; }
	[Property] public Vector3 ShotTimes { get; set; }
	[Property] public Vector3 ReloadTimes { get; set; }
	[Property] public Vector3 ModeAccuracy { get; set; }
	[Property, Sync, Change( nameof( OnModeChanged ) )] public FireMode Mode { get; set; }
	protected virtual FireMode NextMode => Mode == FireMode.Semi ? FireMode.Auto : FireMode.Semi;
	bool switching;
	[Property] public bool DualWield { get; set; }
	internal override bool Powered => DualWield && base.Powered;
	protected override bool CanUseSingleWeaponAlternate => true;
	protected override bool WantsSecondaryAttack() => Powered && !PrimaryAutomatic
		? Input.Pressed( "attack1" ) : base.WantsSecondaryAttack();

	public override bool HasSecondaryAmmo() => !Powered || HasPrimaryAmmo();
	public override bool CanSecondaryAttack() => (Powered || NextPrimaryFire <= 0) && base.CanSecondaryAttack();
	public override bool CanReload() => NextPrimaryFire <= 0 && base.CanReload();
	protected virtual float TraceAccuracy => ModeAccuracy[(int)Mode];
	public override Vector2 CurrentSpread => Vector2.One * SpreadAngle( TraceAccuracy, Ballistics.Range / Units.InchesPerUnit ) * SpreadScale;

	public override void SecondaryAttack()
	{
		if ( Powered )
		{
			base.SecondaryAttack();
			return;
		}
		SetNextFire( SwitchTimes[(int)Mode] );
		switching = true;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "b_switch" );
	}

	protected override void Think()
	{
		base.Think();
		if ( !switching || NextPrimaryFire > 0 ) return;
		switching = false;
		Mode = NextMode;
	}

	protected override void OnHolstered()
	{
		switching = false;
		base.OnHolstered();
	}

	void OnModeChanged( FireMode before, FireMode after ) => ApplyMode();

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		var previous = LeftView;
		base.PlaceViewModel( camera, view );
		if ( LeftView.IsValid() && LeftView != previous ) ApplyMode();
	}

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		ApplyMode();
	}

	internal virtual void ApplyMode()
	{
		PrimaryAutomatic = Mode == FireMode.Auto;
		DeployTime = DrawTimes[(int)Mode];
		PrimaryDelay = ShotTimes[(int)Mode];
		ReloadTime = ReloadTimes[(int)Mode];
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "automatic", Mode == FireMode.Auto );
		if ( LeftView.IsValid() ) LeftView.Renderer.Animation.Parameters.TrySet( "automatic", Mode == FireMode.Auto );
	}
}
