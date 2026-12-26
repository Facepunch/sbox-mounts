using System;
using Point = Descent.RetailMine.Point;

namespace Descent;

// Render only the exterior, the escaping actor and the portal explosion after
// ENDLEVEL.C switches from render_mine to render_external_scene.
public sealed partial class DescentLevel
{
	internal const string OutsideTag = "descent_flyout";
	CameraComponent _outsideCamera;
	TagSet _oldTags, _outsideTags;
	ClearFlags _oldFlags;
	Color _oldSky;
	float _oldFar;
	GameObject _landscape, _outsideActor;
	Texture _terrainMap, _planetMap;

	void LeaveExterior()
	{
		if ( _outsideCamera.IsValid() && _outsideCamera.RenderTags == _outsideTags )
		{
			_outsideCamera.RenderTags = _oldTags;
			_outsideCamera.ClearFlags = _oldFlags;
			_outsideCamera.BackgroundColor = _oldSky;
			_outsideCamera.ZFar = _oldFar;
		}
		if ( _outsideActor.IsValid() ) _outsideActor.Tags.Remove( OutsideTag );
		_outsideCamera = null;
		_oldTags = _outsideTags = null;
		_outsideActor = null;
		if ( _landscape.IsValid() ) _landscape.Destroy();
		_landscape = null;
		_exitModel = null;
		_terrainMap?.Dispose();
		_planetMap?.Dispose();
		_terrainMap = _planetMap = null;
	}

	void ShowExterior( MineEscape run, GameObject actor, bool destroyed )
	{
		if ( Application.IsHeadless || !Scene.Camera.IsValid() ) return;
		if ( _outsideCamera != Scene.Camera )
		{
			LeaveExterior();
			var cam = _outsideCamera = Scene.Camera;
			_oldTags = cam.RenderTags;
			_oldFlags = cam.ClearFlags;
			_oldSky = cam.BackgroundColor;
			_oldFar = cam.ZFar;
			cam.ZFar = Math.Max( 40000, _oldFar );
			_outsideTags = new TagSet();
			_outsideTags.Add( OutsideTag );
			cam.RenderTags = _outsideTags;
			cam.ClearFlags = ClearFlags.All;
			cam.BackgroundColor = Color.Black;
			_landscape = Child( "Descent exterior" );
			_landscape.Tags.Add( OutsideTag );
			_landscape.AddComponent<ModelRenderer>().Model = BuildLandscape( run );
			var door = new GameObject( _landscape, true, "Tunnel exit" );
			door.Tags.Add( OutsideTag );
			door.LocalPosition = (Mine.Center( run.Path.Last ) + run.Exit.Forward.Scale( 15 * 65536 )).Position;
			door.LocalRotation = Rotation.LookAt( run.Exit.Forward.Direction, run.Exit.Up.Direction );
			_exitModel = door.AddComponent<ModelRenderer>();
			_exitModel.Model = ExitModel( destroyed );
			_outsideActor = actor;
			if ( actor.IsValid() ) actor.Tags.Add( OutsideTag );
		}
	}

	void ExitBlast( Vector3 point )
	{
		if ( !_landscape.IsValid() ) return;
		var blast = new GameObject( _landscape, true, "Exit explosion" );
		blast.WorldPosition = point;
		blast.Tags.Add( OutsideTag );
		blast.AddComponent<DescentClip>().Setup( 58, 50 * PolyModelLoader.UnitScale, _pig.ClipFrame( 58, 0 ).Duration, 0, null, 0, 0, default );
	}

	struct OutsideVertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.TexCoord] public Vector4 Uv;
	}

	Model BuildLandscape( MineEscape run )
	{
		var data = Exterior;
		var builder = Model.Builder.WithName( "Descent escape" );
		Texture Map( string name, ReadOnlyMemory<byte> indices ) => Texture.Create( 64, 64, ImageFormat.I8 )
			.WithName( name ).WithData( indices.Span ).Finish();
		_terrainMap = Map( data.GroundName, data.Ground );
		_planetMap = Map( data.PlanetName, data.Planet );
		void Add( int kind, Texture texture, OutsideVertex[] vertices, int[] indices )
		{
			var mat = Material.Create( $"descent_exterior_{kind}", "shaders/descent_exterior.shader" );
			mat.Set( "g_tIndices", texture );
			mat.Set( "g_tFade", GameMount.Current.MineFade() );
			mat.Set( "g_flKind", (float)kind );
			if ( kind == 0 )
			{
				var right = run.Exit.Right.Direction;
				float width = 0, height = 0;
				for ( int i = 0; i < 4; i++ )
				{
					var v = Mine.Points.Span[Mine.Corner( run.Path.Last, run.Path.ExitSide, i )].Position;
					width = Math.Max( width, MathF.Abs( (v - run.Portal.Position).Dot( right ) ) );
					height = Math.Max( height, MathF.Abs( (v - run.Portal.Position).Dot( run.Exit.Up.Direction ) ) );
				}
				mat.Set( "g_vPortal", run.Portal.Position );
				mat.Set( "g_vForward", run.Exit.Forward.Direction );
				mat.Set( "g_vRight", right );
				mat.Set( "g_vHalfExtent", new Vector2( width, height ) );
			}
			var mesh = new Mesh( mat );
			mesh.CreateVertexBuffer( vertices.Length, vertices );
			mesh.CreateIndexBuffer( indices.Length, indices );
			var bounds = new BBox( vertices[0].Position, vertices[0].Position );
			foreach ( var v in vertices ) bounds = bounds.AddPoint( v.Position );
			mesh.Bounds = bounds;
			builder.AddMesh( mesh );
		}
		static void Quad( int[] indices, int k, int a, int b, int c, int d )
		{
			indices[k] = a; indices[k + 1] = c; indices[k + 2] = b;
			indices[k + 3] = b; indices[k + 4] = c; indices[k + 5] = d;
		}
		// TERRAIN.C swaps the two bitmap origin coordinates and uses a
		// forty-unit horizontal grid, with one texture repeat per four cells.
		var terrain = new OutsideVertex[256];
		var faces = new int[15 * 15 * 6];
		var lights = TerrainLights( data );
		var surface = run.Surface;
		for ( int i = 0; i < 16; i++ )
			for ( int j = 0; j < 16; j++ )
			{
				int k = i * 16 + j;
				var p = run.Ground + surface.Right.Scale( (i - data.ExitJ) * 40 * 65536 ) +
					surface.Forward.Scale( (j - data.ExitI) * 40 * 65536 ) + surface.Up.Scale( data.Heights.Span[k] * 65536 );
				terrain[k] = new() { Position = p.Position, Uv = new Vector4( i / 4f, j / 4f, lights[k] / 256f, 0 ) };
				if ( i < 15 && j < 15 ) Quad( faces, (15 * i + j) * 6, k, k + 1, k + 16, k + 17 );
			}
		Add( 0, _terrainMap, terrain, faces );

		// ENDLEVEL.C draws the satellite as a textured rod, anchored at
		// its lower edge. Its up vector is perpendicular to the sky direction.
		var axis = RetailMine.Attitude.Look( run.Planet - Mine.Center( run.Path.Last ), surface.Up );
		var planet = new OutsideVertex[4];
		var stars = new OutsideVertex[500 * 4];
		var random = new MineRandom();
		var starIndices = new int[500 * 6];
		for ( int i = 0; i < 500; i++ )
		{
			int x = random.Next() - 16383, z = random.Next() - 16383, y = random.Next() / 2;
			var dir = (surface.Right.Direction * x + surface.Forward.Direction * z + surface.Up.Direction * y).Normal;
			float intensity = (31 - 3 * (i / 64)) / 31f;
			for ( int j = 0; j < 4; j++ )
			{
				int a = j & 1, b = j >> 1;
				stars[i * 4 + j] = new() { Position = dir * 30000, Uv = new Vector4( a * 2 - 1, b * 2 - 1, intensity, 0 ) };
				if ( i == 0 )
				{
					var pos = run.Planet + axis.Right.Scale( (2 * a - 1) * data.PlanetSize * 65536 ) +
						axis.Up.Scale( b * data.PlanetSize * 9 * 16384 );
					planet[j] = new() { Position = pos.Position, Uv = new Vector4( a, 1 - b, 0, 0 ) };
				}
			}
			Quad( starIndices, i * 6, i * 4, i * 4 + 2, i * 4 + 1, i * 4 + 3 );
		}
		Add( 1, _planetMap, planet, [0, 1, 2, 1, 3, 2] );
		Add( 2, Texture.White, stars, starIndices );
		// Render the actual tunnel lining inside the exit model, without
		// reintroducing the grouped surfaces of unrelated rooms.
		int segment = run.Path.Last, forward = run.Path.ExitSide;
		for ( int n = 0; n <= run.Path.Length; n++ )
		{
			for ( int i = 0; i < 6; i++ )
			{
				var side = Mine.GetSide( segment, i );
				if ( i == forward || side.Corners.IsEmpty ) continue;
				var group = new MineSurface();
				group.Add( Mine, segment, i );
				group.Append( builder, _materials.Resolve( side.Texture, side.Overlay ), false );
			}
			int back = RetailMine.Opposite( forward );
			if ( n == run.Path.Length )
			{
				// The mine behind the last rendered tunnel cell is dark. Seal
				// its open portal so the mountains cannot show through it.
				var end = new OutsideVertex[4];
				for ( int i = 0; i < 4; i++ )
					end[i].Position = Mine.Points.Span[Mine.Corner( segment, back, i )].Position;
				Add( 3, Texture.White, end, [0, 1, 2, 0, 2, 3, 2, 1, 0, 3, 2, 0] );
				break;
			}
			int next = Neighbor( segment, back );
			if ( next < 0 ) break;
			forward = ConnectedSide( segment, back );
			if ( forward < 0 ) break;
			segment = next;
		}
		return builder.Create();
	}

	static byte[] TerrainLights( MineExterior data )
	{
		// TERRAIN.C get_avg_light uses (face+1)%5 even for its sixth
		// triangle. Bound the original out-of-image edge reads to the rim.
		Vector3 P( int i, int j ) => new( i * 40, data.Heights.Span[Math.Clamp( i, 0, 15 ) * 16 + Math.Clamp( j, 0, 15 )], j * 40 );
		var light = new Vector3( 0x2e14, 0xe8f5, 0x5eb8 ) / 65536f;
		Span<float> values = stackalloc float[256];
		float min = float.MaxValue, max = float.MinValue;
		Span<Vector3> ring = stackalloc Vector3[6];
		for ( int i = 0; i < 16; i++ )
			for ( int j = 0; j < 16; j++ )
			{
				var center = P( i, j );
				ring[0] = P( i - 1, j ); ring[1] = P( i, j - 1 ); ring[2] = P( i + 1, j - 1 );
				ring[3] = P( i + 1, j ); ring[4] = P( i, j + 1 ); ring[5] = P( i - 1, j + 1 );
				float sum = 0;
				for ( int f = 0; f < 6; f++ )
					sum -= Vector3.Cross( ring[f] - center, ring[(f + 1) % 5] - center ).Normal.Dot( light );
				values[16 * i + j] = sum / 6;
				if ( i * j == 0 ) continue;
				min = MathF.Min( min, sum / 6 ); max = MathF.Max( max, sum / 6 );
			}
		var result = new byte[256];
		for ( int i = 0; i < 256; i++ )
			result[i] = (byte)Math.Clamp( 256 * (max == min ? values[i] : (values[i] - min) / (max - min)), 0, 255 );
		return result;
	}
}
