using Sandbox.Mounting;
using GoldSrc.Bsp;

namespace GoldSrc.Maps;

/// <summary>
/// Turns a GoldSrc BSP (Half-Life and friends) into a scene: lightmapped world geometry,
/// brush entities, player starts and lights.
/// </summary>
internal abstract class BspSceneLoader( string filePath ) : SceneLoader<GameMount>
{
	internal virtual string WorldPath => Path;
	protected string BspPath => filePath;

	protected override Texture GetThumbnail()
	{
		if ( !Host.UseOverviewThumbnails ) return null;

		var map = System.IO.Path.GetFileNameWithoutExtension( filePath );
		var overview = Host.FindFile( $"overviews/{map}.bmp" ) ?? Host.FindFile( $"overviews/{map}.tga" );
		if ( overview is null ) return null;
		using var bitmap = Bitmap.CreateFromBytes( Host.FileSystem.ReadAllBytes( overview ).ToArray() );
		return bitmap?.ToTexture();
	}
}

internal sealed class MapLoader( string filePath ) : BspSceneLoader( filePath )
{
	// The serialized scene refers to generated resources by name. Keep them alive for its lifetime.
	private MapBuilder builder;
	internal VisibilityRow VisibilityAt( Vector3 point ) => builder?.Visibility?.At( point );
	internal bool HasLandmark( string name ) => builder?.HasLandmark( name ) == true;
	internal int ContentsAt( Vector3 point, int root = 0 ) => builder?.ContentsAt?.Invoke( point, root ) ?? -1;

	protected override void BuildScene()
	{
		builder = new MapBuilder( Host, BspPath, Path );
		builder.Build();
	}

	protected override void OnSceneUnloaded() => builder = null;
}

internal sealed partial class MapBuilder( GameMount host, string filePath, string resourcePath )
{
	private GameMount Host => host;
	private string FilePath => filePath;
	private LightStyles _lightStyles;
	private MapState _mapState;
	internal MapVisibility Visibility { get; private set; }
	internal System.Func<Vector3, int, int> ContentsAt { get; private set; }
	readonly List<LiquidBrush> _liquidBrushes = [];
	internal bool HasLandmark( string name ) => _entities.Keys.Any( e => e.ClassName == "info_landmark" && e.TargetName == name );

	internal void Build()
	{
		using var stream = Host.FileSystem.OpenRead( FilePath );
		var bsp = new BspFile( stream );

		BuildTextures( bsp );
		CreateSurfaces( bsp );

		var geometry = CreateGeometry( bsp, bsp.Models[0], WorldModelName, aggregate: true );
		if ( geometry.IsEmpty )
			return;

		var world = new GameObject( true, "worldspawn" ) { IsStatic = true };
		_lightStyles = world.AddComponent<LightStyles>();
		_mapState = world.AddComponent<MapState>();
		_mapState.MountIdent = Host.Ident;
		_mapState.MapPath = Host.GetByPath( resourcePath )?.Parent?.Path ?? resourcePath;
		AddRenderers( world, geometry, Color.White );
		AddCollider( world, geometry.Physics, true );
		_decalReceivers.Add( (bsp.Models[0], world, Vector3.Zero) );

		SpawnSkyBox( bsp );
		Visibility = MapVisibility.From( bsp );
		SpawnEntities( bsp );
		if ( bsp.Nodes.Length > 0 && (_liquidBrushes.Count > 0 || bsp.Leaves.Any( l => LiquidBrush.IsLiquid( l.Contents ) )) )
		{
			var nodes = bsp.Nodes;
			var planes = bsp.Planes;
			var contents = bsp.Leaves.Select( l => (sbyte)l.Contents ).ToArray();
			ContentsAt = (point, root) => contents[BspFile.LeafAt( nodes, planes, point, root )];
			if ( bsp.Leaves.Any( l => LiquidBrush.IsLiquid( l.Contents ) ) )
				AddWaterVolume( bsp, 0, world, Vector3.Zero );
			_mapState.LiquidMapPath = resourcePath;
			_mapState.LiquidBrushes = _liquidBrushes.ToArray();
			Host.ConfigureWater( world );
		}
		CreateStaticRenderers( world );
		SpawnLightProbes( bsp );
	}

	/// <summary>
	/// Stable prefix for the map's generated render models and physics resources.
	/// </summary>
	private string WorldModelName => $"goldsrcmap/{resourcePath}".Replace( '\\', '/' );

	private string BrushModelName( int modelIndex ) => $"{WorldModelName}*{modelIndex}";
}
