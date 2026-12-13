using Sandbox.Mounting;

namespace Catlines;

sealed class Mount : Source2Mount
{
	public override string Ident => "catlines";
	public override string Title => "CATLINES";
	public override long? SteamAppId => 5300870;
	public override string CapsuleUrl => "https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/5300870/7dba80faa5708d8c6d184e632e141f889da93b7d/header.jpg";
	protected override string ContentPath => "assets";
}
