using System;
using System.IO;

namespace Source1.Vtmb;

/// <summary>
/// Builds a scene from a Bloodlines map: lightmapped world and brush geometry, collision, static, detail and
/// entity props, lights, the 2D sky and the 3D skybox.
/// </summary>
internal sealed partial class MapLoader( string fileName ) : SceneLoader<Mount>
{
	internal string FullPath { get; } = fileName;

	/// <summary>True while the 3D skybox area is being built, at its own scale, inside the map.</summary>
	private bool skybox;
	private float _skyboxScale = 1;
	private string ContentRoot => SourceGameMount.GetMapPakRoot( FullPath );
	private string ResourcePrefix => $"vtmb/{Host.Ident}/{FullPath}{(skybox ? "_skybox" : "")}";

	private readonly List<Model> _models = [];
	private readonly List<PhysicsGroupDescription> _physics = [];
	private readonly List<string> _warnings = [];
	private FaceSurface[] _faceSurfaces;

	private (BspFile Bsp, ModelLightBake Lighting, double ReadMilliseconds)? _preparedMap;

	protected override async Task<object> LoadAsync()
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var bsp = await GameTask.RunInThreadAsync( () => Host.ReadVtmbMap( FullPath ) );
		var readMilliseconds = timer.Elapsed.TotalMilliseconds;
		var lighting = await BakeModelLightProbes( bsp, background: true );
		await GameTask.MainThread();
		_preparedMap = (bsp, lighting, readMilliseconds);
		try
		{
			return await base.LoadAsync();
		}
		finally
		{
			_preparedMap = null;
		}
	}

	protected override void BuildScene()
	{
		_models.Clear();
		_physics.Clear();
		_warnings.Clear();
		_worldMaterials.Clear();
		_waterParameters.Clear();
		_skippedTexData.Clear();
		_mappingSizes.Clear();
		_propModels.Clear();
		_brushModels.Clear();
		_styledFaces.Clear();
		skybox = false;
		_skyboxScale = 1;
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var stages = new System.Text.StringBuilder();
		void Mark( string stage ) { stages.Append( $" {stage} {timer.Elapsed.TotalMilliseconds:0}ms," ); timer.Restart(); }
		var bsp = _preparedMap?.Bsp ?? Host.ReadVtmbMap( FullPath );
		stages.Append( $" read {_preparedMap?.ReadMilliseconds ?? timer.Elapsed.TotalMilliseconds:0}ms," );
		timer.Restart();

		_faceSurfaces = BuildLightmaps( bsp );
		Mark( "lightmaps" );
		var root = new GameObject( true, "worldspawn" );
		var world = new GameObject( true, "world" )
		{
			Parent = root,
			IsStatic = true
		};
		world.Tags.Add( "world" );
		world.Scene.NavMesh.ExcludedBodies.Add( "playerclip" );
		world.Scene.NavMesh.IsEnabled = true;

		BuildRegionMap( bsp, world );
		BuildWorldGeometry( bsp, world );
		Mark( "geometry" );
		BuildWorldPhysics( bsp, world, 0 );
		Mark( "physics" );
		var lighting = _preparedMap is { } prepared
			? prepared.Lighting : BakeModelLightProbes( bsp, background: false ).GetAwaiter().GetResult();
		timer.Restart();
		if ( lighting is not null )
			stages.Append( $" model light bake {lighting.Milliseconds}ms," );
		BuildModelLightProbes( bsp, root, lighting );
		Mark( "model light upload" );
		BuildCubemapProbes( bsp, root );
		Mark( "cubemaps" );
		BuildEntities( bsp, root );
		Mark( "entities" );
		BuildSky( bsp, root );
		BuildFog( bsp, root );
		BuildWaterFog( bsp, world );
		BuildSkybox( bsp, root );
		Mark( "sky" );
		BuildLightStyles( bsp, root );
		Log.Info( $"[load] {FullPath} world:{stages.ToString().TrimEnd( ',' )}" );

		foreach ( var group in _warnings.GroupBy( warning => warning ).Take( 20 ) )
			Log.Warning( $"{FullPath}: {group.Key}{(group.Count() > 1 ? $" (x{group.Count()})" : "")}" );
	}

	private void Warn( string message ) => _warnings.Add( message );

	private string LightStylesKey => $"{Host.Ident}/{FullPath}";

	/// <summary>The light style controller, with the styled lightmap faces of both passes registered under the map's key.</summary>
	private void BuildLightStyles( BspFile bsp, GameObject root )
	{
		var styles = root.AddComponent<SourceLightStyles>();
		styles.Patterns = [.. BspGeometry.BuildLightstylePatterns( bsp )];
		styles.Switches = BspGeometry.LightSwitches( bsp )
			.Select( x => new SourceLightStyles.Switch { Name = x.Name, Style = x.Style, OnPattern = x.OnPattern } ).ToList();
		if ( _styledFaces.Count == 0 )
			return;
		styles.LightmapKey = LightStylesKey;
		SourceLightStyles.Lightmaps[LightStylesKey] = [.. _styledFaces];
		_styledFaces.Clear();
	}

	protected override void OnSceneUnloaded()
	{
		SourceLightStyles.Lightmaps.TryRemove( LightStylesKey, out _ );
		_probeTextures?.Dispose();
		_probeTextures = null;
	}

	/// <summary>Whether model 0's face belongs to this scene: the world scene leaves out skybox-only faces.</summary>
	private bool InScene( BspFile bsp, int face, int model ) => model != 0 || bsp.IsSkyboxFace( face ) == skybox;

	private Model CreateModel( ModelBuilder builder, string name )
	{
		var model = builder.WithName( $"{ResourcePrefix}/{name}.vmdl" ).Create();
		if ( model is null || !model.IsValid || model.IsError )
			throw new InvalidDataException( $"{FullPath}: failed to build '{name}'." );
		_models.Add( model );
		return model;
	}
}
