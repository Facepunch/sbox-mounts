namespace Source1.Tf2;

public sealed class Mount : SourceGameMount
{
	protected override string ContentDirectory => "tf";
	public override string Ident => "tf2";
	public override string Title => "Team Fortress 2";
	public override long AppId => 440;
	protected override string WeaponScriptPrefix => "scripts/tf_weapon_";
	protected override string WeaponScriptKey => "E2NcUkG2";
	private protected override (string Title, int? Capacity) AmmoDefaults( string ammo ) =>
		ammo == "TF_AMMO_PRIMARY" ? ("Primary Ammo", 200) : base.AmmoDefaults( ammo );
}
