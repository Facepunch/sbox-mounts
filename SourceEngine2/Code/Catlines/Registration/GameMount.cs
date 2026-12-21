using System;

namespace SourceEngine2.Catlines;

sealed class GameMount : Base.GameMount
{
	public override string Ident => "catlines";
	public override string Title => "CATLINES";
	public override long? SteamAppId => 5300870;
	public override string CapsuleUrl => "https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/5300870/7dba80faa5708d8c6d184e632e141f889da93b7d/header.jpg";
	protected override string ContentPath => "assets";

	internal override bool IsParticlePrefab( string path ) =>
		path.StartsWith( "prefabs/particles/", StringComparison.OrdinalIgnoreCase ) ||
		(path.StartsWith( "prefabs/surface/", StringComparison.OrdinalIgnoreCase ) &&
		 !path.EndsWith( "-decal.prefab_c", StringComparison.OrdinalIgnoreCase ));
}
