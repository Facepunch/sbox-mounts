using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Prey.Textures;

namespace Prey.Maps;

/// <summary>What the sky around the station is made of. Made once, and shared by every map.</summary>
internal sealed class SkyParts
{
	readonly PreyGameMount host;
	readonly Lazy<SkyPictures.Lookup> milkyWay;
	readonly Lazy<byte[]>[] stars;
	readonly Lazy<Pixels> ground, cities, veil, top, bottom, glare;
	readonly Dictionary<string, Model> models = new();
	Material space;

	/// <summary>How many pixels each side of the sky is across.</summary>
	const int StarSize = 1536;

	public SkyParts( PreyGameMount host )
	{
		this.host = host;
		Func<string, byte[]> read = path => host.Files.Read( path );
		milkyWay = new( () => SkyPictures.ReadMilkyWay( read ) );
		stars = Enumerable.Range( 0, 6 ).Select( side => new Lazy<byte[]>( () => SkyPictures.Stars( read, milkyWay.Value, side, StarSize ) ) ).ToArray();
		ground = new( () => SkyPictures.EarthGround( read ) );
		cities = new( () => SkyPictures.EarthCities( read ) );
		veil = new( () => SkyPictures.EarthVeil( 1024 ) );
		top = new( () => SkyPictures.MoonHalf( read, true, 1024 ) );
		bottom = new( () => SkyPictures.MoonHalf( read, false, 1024 ) );
		glare = new( () => SkyPictures.SunGlare( 512 ) );
	}

	/// <summary>What's to be done ahead, each on any thread.</summary>
	public IEnumerable<Action> Prepare()
	{
		foreach ( var side in stars )
			yield return () => _ = side.Value;
		foreach ( var picture in new[] { ground, cities, veil, top, bottom, glare } )
			yield return () => _ = picture.Value;
	}

	/// <summary>The stars. Main thread only, as is all that follows.</summary>
	public Material Space()
	{
		if ( space.IsValid() )
			return space;
		space = Material.Create( $"mount://{PreyGameMount.Id}/station/space.vmat", "shaders/sky.shader" );
		space.Set( "g_tSkyTexture", StationProbes.Create( $"{PreyGameMount.Id}/space", StarSize, ImageFormat.RGBA8888, new[] { stars.Select( x => x.Value ).ToArray() } ) );
		return space;
	}

	/// <summary>All of these are one unit from their middle to their edge. Null when the game's pictures aren't there.</summary>
	public Model Moon => Get( "moon", x => top.Value is null || bottom.Value is null ? null : x.AddMesh( Half( true, Glowing( "moon_top", top.Value, 0 ) ) ).AddMesh( Half( false, Glowing( "moon_bottom", bottom.Value, 0 ) ) ) );
	public Model Earth => Get( "earth", x => ground.Value is null ? null : x.AddMesh( Globe( Glowing( "earth", ground.Value, 0 ) ) ) );
	public Model Cities => Get( "earth_cities", x => cities.Value is null ? null : x.AddMesh( Globe( Glowing( "earth_cities", cities.Value, -0.7f, additive: true ) ) ) );
	public Model Veil => Get( "earth_veil", x => x.AddMesh( Flat( Glowing( "earth_veil", veil.Value, 0, blends: true ) ) ) );
	public Model Sun => Get( "sun", x => x.AddMesh( Flat( Glowing( "sun", glare.Value, 1.6f, additive: true ) ) ) );

	Model Get( string name, Func<ModelBuilder, ModelBuilder> build )
	{
		if ( !models.TryGetValue( name, out var model ) || model is not null && !model.IsValid() )
			models[name] = model = build( Model.Builder.WithName( $"mount://{PreyGameMount.Id}/station/sky/{name}.vmdl" ) )?.Create();
		return model;
	}

	/// <summary>Something that has its own light only, and mirrors nothing.</summary>
	internal static Material Glowing( string name, Pixels pixels, float brightness, bool blends = false, bool additive = false, bool twoSided = false )
	{
		var texture = Upload( name, Smaller( pixels ) );
		return SelfLit( name, texture, texture, brightness, blends, additive, twoSided );
	}

	/// <summary>Every size of a picture, largest first. Any thread.</summary>
	internal static List<Pixels> Smaller( Pixels pixels )
	{
		var sizes = new List<Pixels> { pixels };
		while ( sizes[^1].Width > 1 || sizes[^1].Height > 1 )
			sizes.Add( sizes[^1].Halved() );
		return sizes;
	}

	/// <param name="sizes">Largest first.</param>
	internal static Texture Upload( string name, List<Pixels> sizes )
		// The smallest comes first
		=> Texture.Create( sizes[0].Width, sizes[0].Height, ImageFormat.RGBA8888 ).WithName( $"{PreyGameMount.Id}/{name}" ).WithMips( sizes.Count ).WithData( Enumerable.Reverse( sizes ).SelectMany( x => x.Data ).ToArray() ).WithStaticUsage().Finish();

	/// <param name="shape">How much of it there is, where it's cut out or see-through.</param>
	/// <param name="light">What it looks like.</param>
	internal static Material SelfLit( string name, Texture shape, Texture light, float brightness, bool blends = false, bool additive = false, bool twoSided = false )
	{
		var material = Material.Create( $"mount://{PreyGameMount.Id}/station/sky/{name}.vmat", "shaders/complex.shader" );
		material.Set( "g_tColor", shape );
		material.Set( "g_vColorTint", Vector3.Zero );
		material.Set( "g_tNormal", Defaults.FlatNormal );
		// Nothing's to glint on it
		material.Set( "g_tAmbientOcclusion", Defaults.Black );
		material.Set( "g_flAmbientOcclusionDirectDiffuse", 1f );
		material.Set( "g_flAmbientOcclusionDirectSpecular", 1f );
		material.Set( "g_flRoughnessScaleFactor", 0f );
		material.Set( "g_tMetalness", Defaults.Black );
		material.Set( "g_flMetalness", 1f );
		material.SetFeature( "F_SELF_ILLUM", 1 );
		material.Set( "g_tSelfIllumMask", light );
		material.Set( "g_vSelfIllumTint", Vector3.One );
		material.Set( "g_flSelfIllumBrightness", brightness );
		material.Set( "g_flSelfIllumScale", 1f );
		material.Set( "g_flSelfIllumAlbedoFactor", 0f );
		// It's far beyond any fog
		material.Set( "g_bFogEnabled", false );
		if ( twoSided )
			material.SetFeature( "F_RENDER_BACKFACES", 1 );
		if ( blends || additive )
		{
			material.SetFeature( "F_TRANSLUCENT", 1 );
			material.Set( "g_flOpacityScale", 1f );
		}
		if ( additive )
			material.SetFeature( "F_ADDITIVE_BLEND", 1 );
		return material;
	}

	static Vector3 Place( System.Numerics.Vector3 at ) => new( at.Y, -at.X, at.Z );

	static Mesh Create( Material material, List<StationModels.Vertex> vertices, List<int> indices )
	{
		var mesh = new Mesh( material, MeshPrimitiveType.Triangles );
		mesh.CreateVertexBuffer( vertices.Count, vertices.ToArray().AsSpan() );
		mesh.CreateIndexBuffer( indices.Count, indices.ToArray().AsSpan() );
		mesh.Bounds = BBox.FromPoints( vertices.Select( x => x.Position ) );
		return mesh;
	}

	static StationModels.Vertex Corner( Vector3 at, Vector3 normal, Vector3 along, float u, float v )
		=> new() { Position = at, Normal = normal, Tangent = new Vector4( along, 1 ), TexCoord = new Vector4( u, v, 0, 0 ), Color = Color32.White };

	/// <summary>The squares of a grid, seen from where its columns go to the right and its rows go down.</summary>
	static List<int> Grid( int columns, int rows, bool turned )
	{
		var indices = new List<int>();
		for ( int y = 0; y < rows; y++ )
		{
			for ( int x = 0; x < columns; x++ )
			{
				int a = y * (columns + 1) + x, b = a + 1, c = a + columns + 1, d = c + 1;
				indices.AddRange( turned ? new[] { a, b, c, b, d, c } : new[] { a, c, b, b, c, d } );
			}
		}
		return indices;
	}

	static Mesh Globe( Material material )
	{
		const int columns = 96, rows = 48;
		var vertices = new List<StationModels.Vertex>();
		for ( int y = 0; y <= rows; y++ )
		{
			for ( int x = 0; x <= columns; x++ )
			{
				float u = x / (float)columns, v = y / (float)rows, around = (u - 0.4797f) * MathF.Tau, down = v * MathF.PI;
				var at = Place( new System.Numerics.Vector3( MathF.Sin( down ) * MathF.Cos( around ), MathF.Sin( down ) * MathF.Sin( around ), MathF.Cos( down ) ) );
				vertices.Add( Corner( at, at, Vector3.Cross( Vector3.Up, at ).Normal, u, v ) );
			}
		}
		return Create( material, vertices, Grid( columns, rows, false ) );
	}

	/// <summary>A half of the Moon. Its picture is a circle, which rings go around in.</summary>
	static Mesh Half( bool top, Material material )
	{
		const int columns = 96, rows = 24;
		var vertices = new List<StationModels.Vertex>();
		for ( int y = 0; y <= rows; y++ )
		{
			for ( int x = 0; x <= columns; x++ )
			{
				float around = x / (float)columns * MathF.Tau, off = MathF.Tan( y / (float)rows * MathF.PI / 4 );
				float u = 0.5f - 0.5f * off * MathF.Cos( around ), v = 0.5f + 0.5f * off * MathF.Sin( around );
				var at = Place( SkyPictures.OnMoon( u, v, top ) );
				vertices.Add( Corner( at, at, Vector3.Cross( Vector3.Forward, at ).Normal, u, v ) );
			}
		}
		return Create( material, vertices, Grid( columns, rows, !top ) );
	}

	/// <summary>A square that's looked at along X.</summary>
	internal static Mesh Flat( Material material )
	{
		var vertices = new List<StationModels.Vertex>();
		for ( int i = 0; i < 4; i++ )
			vertices.Add( Corner( new Vector3( 0, i % 2 == 0 ? 1 : -1, i < 2 ? 1 : -1 ), Vector3.Backward, Vector3.Right, i % 2, i / 2 ) );
		return Create( material, vertices, Grid( 1, 1, false ) );
	}
}

/// <summary>
/// The sky around Talos I, as the game has it: the Moon near by, and the Sun, the Earth and the stars, which go around the station once in
/// sixteen minutes. They're drawn as far off as the camera sees, and always as if it was in their middle.
/// </summary>
public sealed class StationSky : Component
{
	SceneObject moon, earth, cities, veil, sun;

	/// <summary>Whether nothing's to be seen of it, where there are no windows.</summary>
	internal bool Hidden { get; set; }

	/// <summary>Degrees that the sky has gone around by now, which is the same for everyone.</summary>
	static float Turned => Time.Now * SkyPictures.Turning % 360;

	static Vector3 Way( System.Numerics.Vector3 from, float turned ) => Rotation.FromYaw( -turned ) * new Vector3( from.Y, -from.X, from.Z );

	/// <summary>Which way the Sun is.</summary>
	internal static Vector3 Sun => Way( SkyPictures.Sun, Turned );

	protected override void OnEnabled()
	{
		if ( StationWorld.Building.TryGetTarget( out var building ) && Scene == building || PreyGameMount.Current?.Sky is not { } parts )
			return;
		// Made here, and not of any file that the scene could name
		if ( GetComponent<SkyBox2D>() is { } sky )
			sky.SkyMaterial = parts.Space();
		moon = Create( parts.Moon );
		earth = Create( parts.Earth );
		cities = Create( parts.Cities );
		veil = Create( earth is null ? null : parts.Veil );
		sun = Create( parts.Sun );
	}

	SceneObject Create( Model model ) => model is null ? null : new SceneObject( Scene.SceneWorld, model ) { RenderingEnabled = false, Flags = { CastShadows = false } };

	protected override void OnDisabled()
	{
		foreach ( var body in new[] { moon, earth, cities, veil, sun } )
			body?.Delete();
		moon = earth = cities = veil = sun = null;
	}

	protected override void OnPreRender()
	{
		if ( sun is null || Scene.Camera is not { } camera )
			return;
		if ( GetComponent<SkyBox2D>() is { } sky )
			sky.Tint = Hidden ? Color.Black : Color.White;
		float turned = Turned, far = camera.ZFar;
		WorldRotation = Rotation.FromYaw( -turned );

		// How far off each is only says what's in front of what
		var eye = camera.WorldPosition;
		void Put( SceneObject body, System.Numerics.Vector3 from, float distance, float size, Rotation? rotation )
		{
			if ( body is null )
				return;
			var way = Way( from, turned );
			body.RenderingEnabled = !Hidden;
			body.Transform = new Transform( eye + way * distance * far, rotation ?? Rotation.LookAt( way ), size * distance * far );
		}
		// The game turns the Earth the other way
		var ground = Rotation.FromYaw( turned ) * Rotation.FromAxis( Vector3.Right, SkyPictures.EarthTilt );
		float round = MathF.Sin( SkyPictures.EarthSize.DegreeToRadian() );
		Put( sun, SkyPictures.Sun, 0.97f, MathF.Tan( SkyPictures.GlareSize.DegreeToRadian() ), null );
		Put( earth, SkyPictures.Earth, 0.95f, round, ground );
		Put( veil, SkyPictures.Earth, 0.8f, MathF.Tan( SkyPictures.EarthSize.DegreeToRadian() ) * SkyPictures.VeilSize, null );
		Put( cities, SkyPictures.Earth, 0.7f, round, ground );
		if ( moon is not null )
		{
			// It alone stays where it is
			var way = Way( SkyPictures.Moon, 0 );
			moon.RenderingEnabled = !Hidden;
			moon.Transform = new Transform( eye + way * 0.62f * far, Rotation.FromYaw( -turned ), MathF.Sin( SkyPictures.MoonSize.DegreeToRadian() ) * 0.62f * far );
		}
	}
}
