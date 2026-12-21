namespace Quake;

partial class MapBuilder
{
	private void AddHipnoticBlocker( GameObject go, BSP.Entity entity, Model model )
	{
		go.NetworkMode = NetworkMode.Object;
		go.Tags.Add( "world" );
		var wall = go.AddComponent<Mods.Hipnotic.Blocker>();
		wall.Hull = go.AddComponent<ModelCollider>();
		wall.Hull.Model = model;
		float damage = entity.GetFloat( "dmg" );
		if ( damage > 0 ) wall.Contact = Mods.Hipnotic.WallContact.Create( go, model, damage ).Field;
		wall.Solid = (entity.SpawnFlags & 1) == 0;
		if ( entity.GetString( "noise" ) is { Length: > 0 } off ) wall.OffSound = Host.AssetPath( PakDir, $"sound/{off}", "vsnd" );
		if ( entity.GetString( "noise1" ) is { Length: > 0 } on ) wall.OnSound = Host.AssetPath( PakDir, $"sound/{on}", "vsnd" );
		RegisterInput( entity.TargetName, wall, nameof( wall.Toggle ) );
		RegisterRemoval( entity.TargetName, wall );
	}
}
