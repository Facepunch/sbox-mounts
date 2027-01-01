namespace IWEngine.ModernWarfare2;

/// <summary>The knife by itself. It's the same one that everyone uses along with their guns.</summary>
[Title( "Modern Warfare 2 Knife" ), Category( "Modern Warfare 2" ), Icon( "restaurant" )]
public sealed class Knife : Held
{
	internal override void Configure( GunKind kind )
	{
		GunName = kind.Id;
		DisplayName = kind.Title;
		UsesAmmo = UsesClips = AutoReload = PrimaryAutomatic = false;
		(HoldType, PreferredSlot) = ("melee", 0);
		DeployTime = kind.Weapon.RaiseTime;
	}

	public override bool CanPrimaryAttack() => !IsKnifing && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;
	public override void PrimaryAttack() => Swing();

	protected override void UpdateBodyAnimations( SkinnedModelRenderer body )
	{
		base.UpdateBodyAnimations( body );
		if ( _swung ) body.Animation.Parameters.TrySet( "b_attack", true );
		_swung = false;
	}
}
