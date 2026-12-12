namespace GoldSrc.Maps;

public sealed partial class MapState
{
	[Property] public string LiquidMapPath { get; set; }
	[Property] public LiquidBrush[] LiquidBrushes { get; set; } = [];
	private MapLoader _liquidMap;

	internal static bool IsSubmerged( Scene scene, Vector3 position )
	{
		if ( WaterBody.Find( scene, position ).IsValid() ) return true;
		foreach ( var map in scene.GetAllComponents<MapState>() )
			if ( map.IsSubmerged( position ) ) return true;
		return false;
	}

	internal bool IsSubmerged( Vector3 position )
	{
		if ( string.IsNullOrEmpty( LiquidMapPath ) ) return false;
		_liquidMap ??= SourceMount?.GetByPath( LiquidMapPath ) as MapLoader;
		if ( _liquidMap is null ) return false;
		if ( LiquidBrush.IsLiquid( _liquidMap.ContentsAt( WorldTransform.PointToLocal( position ) ) ) ) return true;
		foreach ( var brush in LiquidBrushes )
		{
			if ( !brush.IsValid() || !brush.Active ) continue;
			var point = brush.WorldTransform.PointToLocal( position ) + brush.ModelBounds.Center;
			if ( brush.ModelBounds.Contains( point ) && _liquidMap.ContentsAt( point, brush.Root ) != -1 ) return true;
		}
		return false;
	}
}
