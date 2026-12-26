using Sandbox;
using System.Collections.Generic;
using Point = ShadowsOfTheEmpire.LevelData.SurfacePoint;
using Part = ShadowsOfTheEmpire.LevelData.Part;

namespace ShadowsOfTheEmpire;

// One build scope per level. Only the supplied resource owner survives it.
internal sealed class PcMeshes( LevelData level, PcPictures bank, string name, List<Resource> resources )
{
	internal const float Scale = 12f;
	// DATA17 uses half-size world coordinates. Also use for its actors, triggers and distances.
	internal const float SwoopScale = 2 * Scale;
	internal readonly float Units = level.ReadGroups().Exists( g => g.Type == 0x42696b65 && g.Stride == 328 && g.Count == 11 ) ? SwoopScale : Scale;
	sealed class Surface( float units )
	{
		internal readonly List<Vertex> Vertices = new();
		internal readonly List<int> Indices = new();
		internal BBox Bounds = new() { Mins = float.MaxValue, Maxs = float.MinValue };

		internal LevelData.Basis Matrix;
		Point Transform( Point point ) => point with { Position = Matrix.Apply( point.Position ) };

		internal void Add( Point a, Point b, Point c, Point d, int count, int parameter )
		{
			a = Transform( a ); b = Transform( b ); c = Transform( c );
			if ( count == 4 ) d = Transform( d );
			int start = Vertices.Count;
			var tangent = (b.Position - a.Position).Normal;
			var normal = Vector3.Cross( tangent, c.Position - a.Position ).Normal;
			void Append( Point p )
			{
				var pos = p.Position * units;
				Bounds = Bounds.AddPoint( pos );
				Vertices.Add( new Vertex
				{
					Position = pos, Color = p.Color, Normal = normal, Tangent = new Vector4( tangent, 1 ),
					TexCoord0 = new Vector4( p.UV.x, p.UV.y, 0, 0 )
				} );
			}
			Append( a ); Append( b ); Append( c );
			if ( count == 4 ) Append( d );
			AddIndices( start, count );
		}

		internal void AddIndices( int start, int count )
		{
			Indices.Add( start ); Indices.Add( start + 1 ); Indices.Add( start + 2 );
			if ( count == 4 )
			{
				Indices.Add( start ); Indices.Add( start + 2 ); Indices.Add( start + 3 );
			}
		}
	}

	// DATA03 PRBT arm planes use two 32x32 binary masks with transparent white.
	static bool ProbeArm( int picture ) => picture is 649 or 650;

	readonly record struct SurfaceKey( int Id, bool Fog, bool Effect, bool WorldUV );
	readonly Dictionary<int, Texture> textures = new();
	readonly Dictionary<SurfaceKey, Material> materials = new();

	internal bool CityInspection { get; init; }
	internal (int Picture, Vector4 Scroll)? Scroll { get; init; }

	// A single immutable stream. Four corners expand a D3D point in the
	// vertex shader so its raster size is independent of distance.
	internal Model BuildStars()
	{
		var surface = new Surface( Units );
		var vertices = surface.Vertices;
		vertices.Capacity = 1342 * 4;
		surface.Indices.Capacity = 1342 * 6;
		int ordinal = 0;
		void Add( Vector3 point, byte gray )
		{
			int first = vertices.Count;
			++ordinal;
			var data = new Color32( gray, (byte)(ordinal & 255), (byte)(ordinal >> 8), 255 );
			for ( int j = 0; j < 4; ++j )
				vertices.Add( new Vertex
				{
					Position = point, Color = data, Normal = Vector3.Up, Tangent = new Vector4( Vector3.Forward, 1 ),
					TexCoord0 = new Vector4( j is 1 or 2 ? 1 : 0, j >= 2 ? 1 : 0, 0, 0 )
				} );
			surface.AddIndices( first, 4 );
		}
		for ( int group = 2; group <= 4; ++group ) bank.ReadStars( group, Add );
		var material = Material.Create( $"{name}/stars", "shaders/sote_stars.shader" );
		resources.Add( material );
		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer( vertices.Count, vertices );
		mesh.CreateIndexBuffer( surface.Indices.Count, surface.Indices );
		mesh.Bounds = new BBox( -Vector3.One * 1000, Vector3.One * 1000 );
		var builder = Model.Builder.WithName( $"{name}/starfield" );
		builder.AddMesh( mesh );
		var model = builder.Create();
		resources.Add( model );
		return model;
	}

	internal Material SwitchMaterial( int record, int picture ) =>
		GetMaterial( new SurfaceKey( picture, level.FogEligible( record ), false, false ) );

	Material GetMaterial( SurfaceKey key )
	{
		if ( materials.TryGetValue( key, out var material ) ) return material;
		int id = key.Id;
		var texture = Texture.White;
		if ( id >= 0 && !textures.TryGetValue( id, out texture ) )
		{
			var pixels = bank.Decode( id, out int width, out int height );
			texture = Texture.Create( width, height, ImageFormat.RGBA8888 )
				.WithName( $"{name}/tex{id}" ).WithData( pixels ).WithMips().Finish();
			textures.Add( id, texture );
			resources.Add( texture );
		}
		material = ProbeArm( id ) ? Material.Create( $"{name}/arm{id}", "shaders/sote_mask.shader" )
			: key.Effect ? Material.Create( $"{name}/fx{id}", "shaders/sote_effect.shader" )
			: Material.Create( $"{name}/mat{id}{(key.WorldUV ? "_world" : "")}{(key.Fog ? "_fog" : "")}", "shaders/sote_surface.shader" );
		// Classify before Mesh creation so the sky pass cannot overwrite the sprite.
		if ( key.Effect ) material.SetFeature( "F_TRANSLUCENT", 1 );
		material.Set( "Color", texture );
		if ( !key.Effect && !ProbeArm( id ) ) material.Set( "g_flSoteFogEligible", key.Fog ? 1f : 0f );
		if ( key.WorldUV ) material.Set( "g_flSoteWorldUV", .5f / Units );
		if ( CityInspection && !key.Effect && id == 1043 ) material.Set( "g_flCityWater", 1f );
		if ( !key.Effect && Scroll is { } flow && flow.Picture == id ) material.Set( "g_vSoteScroll", flow.Scroll );
		resources.Add( material );
		return materials[key] = material;
	}

	internal Model BuildModel( string modelName, IEnumerable<Part> records, int? overridePicture = null,
		System.Action<int, LevelData.Polygon> readFaces = null, float? collisionMass = null )
		=> BuildSurfaces( modelName, records, overridePicture, readFaces, collisionMass: collisionMass );

	internal Model BuildEffect( string modelName, IEnumerable<Part> records, int? picture = null )
		=> BuildSurfaces( modelName, records, picture, effect: true );

	Model BuildSurfaces( string modelName, IEnumerable<Part> records, int? overridePicture, System.Action<int, LevelData.Polygon> readFaces = null, bool effect = false, float? collisionMass = null )
	{
		var surfaces = new Dictionary<SurfaceKey, Surface>();
		var builder = Model.Builder.WithName( modelName );
		if ( collisionMass.HasValue ) builder.WithMass( collisionMass.Value );
		foreach ( var (record, matrix) in records )
		{
			int id = overridePicture ?? level.Picture( record );
			bool worldUV = !effect && !overridePicture.HasValue && id == 143 && level.WorldMapped( record );
			var picture = new SurfaceKey( id, level.FogEligible( record ), effect, worldUV );
			if ( !surfaces.TryGetValue( picture, out var surface ) )
				surfaces[picture] = surface = new Surface( Units );
			surface.Matrix = matrix;
			int start = surface.Vertices.Count;
			if ( readFaces == null ) level.ReadPolygons( record, surface.Add );
			else readFaces( record, surface.Add );
			if ( collisionMass.HasValue )
			{
				// Keep the grip and barrel separate even if their materials are shared.
				var points = new Vector3[surface.Vertices.Count - start];
				for ( int i = 0; i < points.Length; i++ ) points[i] = surface.Vertices[start + i].Position;
				builder.AddCollisionHull( points );
			}
		}

		var bounds = new BBox { Mins = float.MaxValue, Maxs = float.MinValue };
		foreach ( var surface in surfaces.Values ) bounds = bounds.AddBBox( surface.Bounds );
		builder.WithViewBounds( bounds );
		foreach ( var (id, surface) in surfaces )
		{
			var material = GetMaterial( id );
			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer( surface.Vertices.Count, surface.Vertices );
			mesh.CreateIndexBuffer( surface.Indices.Count, surface.Indices );
			mesh.Bounds = surface.Bounds;
			builder.AddMesh( mesh );
		}

		var model = builder.Create();
		resources.Add( model );
		return model;
	}
}

internal sealed partial class LevelData
{
	internal bool WorldMapped( int index )
	{
		int field = Record( index ) + 36;
		return Word( field ) != 0 && (Word( Pointer( field ) ) & 0x20) != 0;
	}
}
