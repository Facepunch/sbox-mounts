namespace Wolf3D;

public sealed class WolfensteinMount : WolfMount
{
	public override string Ident => "wolf3d";
	public override string Title => "Wolfenstein 3D";
	public override long? SteamAppId => 2270;
	internal override Edition Game => Edition.Wolf;
}

public sealed class SpearMount : WolfMount
{
	public override string Ident => "spear";
	public override string Title => "Spear of Destiny";
	public override long? SteamAppId => 9000;
	internal override Edition Game => Edition.Spear;
}
