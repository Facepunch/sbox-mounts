using Quake.Mods.Hipnotic;

namespace Quake;

partial class MapBuilder
{
	private void AddParticleField( BSP.Entity entity, BBox bounds )
	{
		var go = new GameObject( true, entity.TargetName ?? entity.TypeName )
			{ WorldPosition = bounds.Center, NetworkMode = NetworkMode.Object };
		var field = go.AddComponent<ParticleField>();
		field.Size = bounds.Size;
		int band = entity.GetNonZeroInt( "color", 192 ) & 248;
		if ( Host.GetPalette( PakDir ) is { Length: >= 768 } palette )
			field.Colors = Enumerable.Range( band, 8 ).Select( i => new Color32( palette[i * 3], palette[i * 3 + 1], palette[i * 3 + 2] ) ).ToArray();
		field.Count = entity.GetNonZeroInt( "count", 2 );
		if ( (entity.SpawnFlags & 1) != 0 ) field.RequiredCount = entity.GetInt( "cnt" );
		if ( entity.GetString( "noise" ) is { Length: > 0 } noise ) field.Sound = Host.AssetPath( PakDir, $"sound/{noise}", "vsnd" );
		RegisterInput( entity.TargetName, field, nameof( field.Activate ), passUser: true );
		RegisterRemoval( entity.TargetName, field );
	}
}
