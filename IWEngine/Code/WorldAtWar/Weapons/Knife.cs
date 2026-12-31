namespace IWEngine.WorldAtWar;

/// <summary>A knife to hold. Those who have one with them also use it with everything else in their hands.</summary>
[Title( "World at War Knife" ), Category( "World at War" ), Icon( "restaurant" )]
public sealed class Knife : Held
{
	private protected override GunKind ViewKind => Kind?.Rest;

	internal override void Configure( GunKind kind )
	{
		GunName = kind.Id;
		DisplayName = kind.Title;
		UsesAmmo = UsesClips = AutoReload = PrimaryAutomatic = false;
		(HoldType, PreferredSlot) = ("melee", 0);
		DeployTime = kind.Rest.Weapon.RaiseTime;
	}

	public override bool CanPrimaryAttack() => CanSwing && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;
	public override void PrimaryAttack() => Swing( Kind );

	protected override void UpdateBodyAnimations( SkinnedModelRenderer body )
	{
		base.UpdateBodyAnimations( body );
		if ( _swung ) body.Animation.Parameters.TrySet( "b_attack", true );
		_swung = false;
	}
}
