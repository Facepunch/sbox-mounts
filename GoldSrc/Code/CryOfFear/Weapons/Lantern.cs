using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Title( "Lantern" ), Category( "Cry of Fear" )]
[WeaponPickup( "lantern", null, 0, WeaponBucket.Equipment, 2, SelectionBucket = 4, Weight = 5, SkipAutoSelect = true,
	ModelDirectory = "models/weapons/lantern", Mount = "cof" )]
public sealed class Lantern : MeleeWeapon
{
	PointLight _light;

	internal override float StrikeDelay => 0.3f;
	internal override Angles StrikePunch => default;
	internal override bool SwingSoundAtImpact => false;
	internal override string SwingSample => "weapons/mobile/punch_swing.wav";
	internal override string WorldModelPath => "models/weapons/lantern/w_lantern.mdl";
	internal override (string Name, float? Delay) IdleAnimation => ("idle", null);
	internal override string ImpactSample( bool flesh ) => "weapons/mobile/punch_smack.wav";

	internal override void Configure()
	{
		base.Configure();
		HoldType = WeaponHolds.Throwable;
		PrimaryAutomatic = false;
		DeployTime = 34f / 30;
		SecondaryDelay = 1;
		Ballistics = new() { Damage = 5, Range = 32, Radius = 0 };
	}

	public override bool CanPrimaryAttack() => false;

	public override void SecondaryAttack()
	{
		var sequence = TraceSwing( AimRay ).Hit ? "punch" : "punch_miss";
		BeginSwing( sequence, Ballistics.Damage, SecondaryDelay );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer ) return;

		if ( !IsActive || !Owner.IsValid() )
		{
			if ( _light.IsValid() ) _light.Enabled = false;
			return;
		}

		if ( !_light.IsValid() )
		{
			var glow = new GameObject( GameObject, false, "Lantern light" ) { NetworkMode = NetworkMode.Never };
			_light = glow.AddComponent<PointLight>();
			_light.Radius = 240;
			_light.LightColor = new Color32( 255, 198, 124 );
			_light.Shadows = true;
			glow.Enabled = true;
		}

		var eye = Owner.EyeTransform;
		var origin = eye.Position;
		var placement = !IsProxy && !Owner.ThirdPerson
			? ViewModel?.GetComponent<SkinnedModelRenderer>()?.GetAttachment( "attachment1" )?.Position
			: null;
		var target = placement ?? eye.PointToWorld( new Vector3( 18, -10, -10 ) );
		var trace = Scene.Trace.Ray( origin, target ).IgnoreGameObjectHierarchy( Owner.GameObject ).WithoutTags( "trigger" ).Run();
		_light.WorldPosition = trace.Hit ? trace.EndPosition + trace.Normal : target;
		_light.Enabled = true;
	}

	protected override void OnHolstered()
	{
		if ( _light.IsValid() ) _light.Enabled = false;
		base.OnHolstered();
	}
}
