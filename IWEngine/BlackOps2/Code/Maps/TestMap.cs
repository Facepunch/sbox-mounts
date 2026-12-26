using Sandbox.Mounting;

namespace BlackOps2;

/// <summary>
/// A flat floor with nothing on it, to try things out. The lines are 64 units apart and the thick ones 512. It needs
/// nothing from the game itself.
/// </summary>
sealed class TestMap : SceneLoader<GameMount>
{
	public const string MapPath = "maps/bo2_flat_test", SpawnName = "Flat Map Spawn";
	const float Size = 6144, Tile = 512, Thickness = 32, WallHeight = 192, WallWidth = 16;
	const int Pixels = 1024, ThinLine = 2, ThickLine = 6, LinesPerTile = 8;
	const string Sky = "materials/skybox/skybox_day_01.vmat";

	public override string Title => "Black Ops II Flat Test Map";

	/// <summary>The engine finds these again by name, and only while someone still has them.</summary>
	readonly Dictionary<string, Model> _models = [];
	readonly Dictionary<string, Material> _materials = [];

	protected override void BuildScene()
	{
		var world = new GameObject( true, "World" );
		world.Tags.Add( "world" );
		var floor = Paint( "floor", new Color( 0.33f, 0.35f, 0.37f ), new Color( 0.5f, 0.52f, 0.54f ), new Color( 0.85f, 0.42f, 0.12f ) );
		var wall = Paint( "wall", new Color( 0.24f, 0.26f, 0.3f ), new Color( 0.32f, 0.34f, 0.38f ), new Color( 0.5f, 0.52f, 0.56f ) );
		Block( world, "Floor", floor, new Vector3( 0, 0, -Thickness / 2 ), new Vector3( Size, Size, Thickness ) );
		foreach ( var side in new[] { Vector3.Forward, Vector3.Backward, Vector3.Left, Vector3.Right } )
		{
			var along = side.Cross( Vector3.Up );
			var size = side.Abs() * WallWidth + along.Abs() * Size + Vector3.Up * WallHeight;
			Block( world, "Wall", wall, side * (Size + WallWidth) / 2 + Vector3.Up * WallHeight / 2, size );
		}

		var sun = new GameObject( world, true, "Sun" ) { WorldRotation = Rotation.From( 52, 35, 0 ) }.AddComponent<DirectionalLight>();
		sun.LightColor = new Color( 1.9f, 1.8f, 1.65f );
		sun.Shadows = true;
		new GameObject( world, true, "Ambient" ).AddComponent<AmbientLight>().Color = new Color( 0.3f, 0.34f, 0.4f );
		if ( Material.Load( Sky ) is { IsValid: true, IsError: false } sky )
			new GameObject( world, true, "Sky" ).AddComponent<SkyBox2D>().SkyMaterial = sky;

		for ( int i = 0; i < 8; i++ )
		{
			var facing = Rotation.FromYaw( i * 45 );
			var spawn = new GameObject( world, true, SpawnName ) { WorldPosition = facing.Backward * (i == 0 ? 0 : 128) + Vector3.Up, WorldRotation = facing };
			spawn.AddComponent<SpawnPoint>();
		}
	}

	/// <summary>A box that lines up with the grid.</summary>
	void Block( GameObject world, string name, Material material, Vector3 center, Vector3 size )
	{
		var path = $"{MapPath}/{name}_{size.x}_{size.y}";
		var block = new GameObject( world, true, name ) { WorldPosition = center };
		block.AddComponent<ModelRenderer>().Model = _models.TryGetValue( path, out var known ) && known.IsValid() ? known : _models[path] = Shape( path, material, center, size );
		var collider = block.AddComponent<BoxCollider>();
		collider.Scale = size;
		collider.Static = true;
	}

	static Model Shape( string path, Material material, Vector3 center, Vector3 size )
	{
		var vertices = new List<ModelVertex>();
		var indices = new List<int>();
		foreach ( var side in new[] { Vector3.Up, Vector3.Forward, Vector3.Backward, Vector3.Left, Vector3.Right } )
		{
			var right = side == Vector3.Up ? Vector3.Right : side.Cross( Vector3.Up );
			var up = right.Cross( side );
			int first = vertices.Count;
			foreach ( var (x, y) in new[] { (-1, 1), (1, 1), (1, -1), (-1, -1) } )
			{
				var at = (side + right * x + up * y) * size / 2;
				vertices.Add( new() { Position = at, Normal = side, Tangent = new Vector4( right, 1 ), TexCoord = new Vector2( Vector3.Dot( at + center, right ), -Vector3.Dot( at + center, up ) ) / Tile, Color = Color32.White } );
			}
			indices.AddRange( [first, first + 1, first + 2, first, first + 2, first + 3] );
		}
		var mesh = new Mesh( material ) { Bounds = BBox.FromPositionAndSize( Vector3.Zero, size ) };
		mesh.CreateVertexBuffer<ModelVertex>( vertices.Count, vertices.ToArray().AsSpan() );
		mesh.CreateIndexBuffer( indices.Count, indices.ToArray().AsSpan() );
		return Model.Builder.WithName( path ).AddMesh( mesh ).Create();
	}

	/// <summary>A plain material with a grid on it.</summary>
	Material Paint( string name, Color ground, Color thin, Color thick )
	{
		if ( _materials.TryGetValue( name, out var known ) && known.IsValid() ) return known;
		var pixels = new byte[Pixels * Pixels * 4];
		int step = Pixels / LinesPerTile;
		bool On( int at, int every, int width ) => (at + width / 2) % every < width;
		for ( int y = 0; y < Pixels; y++ )
			for ( int x = 0; x < Pixels; x++ )
			{
				Color32 color = On( x, Pixels, ThickLine ) || On( y, Pixels, ThickLine ) ? thick : On( x, step, ThinLine ) || On( y, step, ThinLine ) ? thin : ground;
				int i = (y * Pixels + x) * 4;
				(pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (color.r, color.g, color.b, 255);
			}
		var material = Material.Create( $"{MapPath}/{name}", "shaders/standard.shader", false );
		material.Set( "g_tColor", Texture.Create( Pixels, Pixels ).WithName( $"{MapPath}/{name}" ).WithData<byte>( pixels ).WithMips().Finish() );
		material.Set( "g_tNormal", Texture.Create( 1, 1, ImageFormat.RGBA8888_LINEAR ).WithData<byte>( new byte[] { 128, 128, 220, 255 } ).Finish() );
		material.Set( "g_tAmbientOcclusion", Texture.White );
		return _materials[name] = material;
	}
}
