namespace Source1;

internal sealed partial class MapLoader : SceneLoader<SourceGameMount>
{
	internal string FullPath { get; }
	private bool skybox;

	private string ContentRoot => SourceGameMount.GetMapPakRoot( FullPath );
	private string ResourcePrefix => $"source1/{Host.Ident}/{FullPath}{(skybox ? "_skybox" : "")}";

	private readonly List<Model> _worldModels = [];
	private readonly List<PhysicsGroupDescription> _worldPhysics = [];
	private readonly Dictionary<(Material Material, int Page, bool NoDecals), Material> _worldMaterials = [];
	private readonly Dictionary<Material, Material> _vertexLitMaterials = [];
	private FaceSurface[] _faceSurfaces;
	private SourceMaterialOverrides _bakedShadowBindings;
	private BspLightingContext _lighting;
	private VisibilityBuilder _visibility;
	private readonly Dictionary<int, string> _overlayTargets = [];
	private readonly HashSet<int> _textureToggleBrushes = [];

	protected override Texture GetThumbnail()
	{
		var name = System.IO.Path.GetFileNameWithoutExtension( FullPath );
		var image = Host.GetContentPath( $"maps/thumb/{name}.png" )
			?? Host.GetContentPath( $"maps/{name}.png" );
		return image is null ? null : Texture.Load( $"{image}.vtex", false );
	}

	public MapLoader( string fileName, bool skybox = false )
	{
		FullPath = fileName;
		this.skybox = skybox;

		// hide skyboxes
		Flags = Flags.WithFlag( ResourceFlags.DeveloperOnly, skybox );
	}

	protected override void BuildScene()
	{
		OnSceneUnloaded();
		using var import = Host.BeginMapImport( FullPath );
		var bsp = import.Data;
		if ( skybox && bsp.SkyCamera is null )
			return;
		_lighting = new BspLightingContext();
		var lightingBuilder = new MapLightingBuilder( bsp, this );
		// World construction can overlap sampling. The nested skybox has less work before it needs the samples.
		var probes = skybox ? null : lightingBuilder.PrepareMainLightProbesAsync();
		try
		{
			BuildMapScene( bsp, lightingBuilder, probes );
		}
		catch
		{
			_ = probes?.ContinueWith( static task => Log.Trace( task.Exception.ToString() ),
				System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted );
			throw;
		}
		finally
		{
			_lighting = null;
			_visibility = null;
		}
	}

	protected override void OnSceneUnloaded()
	{
		// A live scene still renders the probes through these exact wrappers, so leave those to the GC
		if ( _probeTextures is not null && !LiveScenes.Any( scene => scene.GetComponentsInChildren<LightProbeVolume>( true ).Any( UsesProbeTextures ) ) )
			_probeTextures.Dispose();
		_probeTextures = null;
		_overlayTargets.Clear();
		_textureToggleBrushes.Clear();
		_worldModels.Clear();
		_propModels.Clear();
		_waterModels.Clear();
		_worldPhysics.Clear();
		_worldMaterials.Clear();
		_vertexLitMaterials.Clear();
		_lightmapPages.Clear();
		_faceSurfaces = null;
	}

	private bool UsesProbeTextures( LightProbeVolume volume ) =>
		_probeTextures.Contains( volume.Texture ) || _probeTextures.Contains( volume.IndicesTexture ) || _probeTextures.Contains( volume.ScalarsTexture );

	private void BuildMapScene( BspFile bsp, MapLightingBuilder lightingBuilder, Task<MapLightingBuilder.PreparedProbes> probes )
	{
		_bakedShadowBindings = lightingBuilder.CreateBakedShadowBindings( skybox );
		_faceSurfaces = BuildLightmaps( bsp, skybox );
		if ( skybox )
		{
			BuildSkyboxScene( bsp, lightingBuilder );
			return;
		}

		CollectTextureTargets( bsp );
		if ( bsp.ClusterCount > 0 ) _visibility = new VisibilityBuilder( bsp );
		var world = new GameObject( true, "worldspawn" );
		Host.ConfigureWorld( world );
		var geometry = new GameObject( true, "world" )
		{
			Parent = world,
			IsStatic = true
		};
		geometry.Tags.Add( "world" );
		if ( _visibility is null )
		{
			BuildWorldModel( bsp ).AddRenderers( geometry, Color.White );
		}
		else
		{
			foreach ( var faces in _visibility.WorldFaces() )
			{
				var model = BuildWorldModel( bsp, faces: faces );
				model.AddRenderers( geometry, Color.White, visibility: _visibility, area: faces.Key );
			}
		}

		var atmosphere = BuildFog( bsp, world );
		BuildWater( bsp, geometry, atmosphere );
		// Clips are siblings of the geometry so they don't inherit its world tag.
		BuildWorldPhysics( bsp, geometry, clipParent: world );
		var worldBrushes = GetModelBrushes( bsp, 0 );
		BuildBrushLadders( bsp, world, worldBrushes );
		Host.ConfigureBrush?.Invoke( bsp, geometry, worldBrushes );
		AddShadowBlocker( BuildHiddenShadowModels( bsp, 0, worldBrushes ), geometry );
		BuildEntities( bsp, world );
		_visibility?.Build( world );
		BuildLightProbes( world, lightingBuilder, probes );
		BuildCubemaps( bsp, world );
		BuildSkybox3D( bsp, world );
	}
}
