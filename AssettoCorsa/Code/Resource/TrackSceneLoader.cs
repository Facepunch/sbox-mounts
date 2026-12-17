using System;
using System.IO;

namespace AssettoCorsa;

/// <summary>
/// A whole Assetto Corsa track (one layout) as a scene: every model in its
/// <c>models.ini</c> (or the single <c>&lt;track&gt;.kn5</c> when there is no ini, as in
/// rustyAC's <c>find_lenient</c>) placed at its <c>POSITION</c>/<c>ROTATION</c> as a
/// <see cref="ModelRenderer"/> over the registered model resource. Transforms are
/// converted with the same basis change as <see cref="ModelLoader"/> (AC metres/Y-up →
/// s&amp;box inches/X-forward/Y-left/Z-up, 39.37 units per metre): positions directly,
/// rotations by conjugating the AC Euler rotation matrix with the basis change.
/// Euler convention assumed: intrinsic rotations about AC X, then Y, then Z (the common
/// models.ini case — zero or Y-only rotations — is exact under any convention).
/// </summary>
public sealed class TrackSceneLoader( string trackDirRel, string layout, string iniRel ) : SceneLoader<GameMount>
{
	const float Meter = 39.37f;

	public GameObject Root { get; private set; }

	static Vector3 ToSandboxPosition( float[] v ) => new Vector3( -v[2], -v[0], v[1] ) * Meter;

	static float[][] Mul3( float[][] a, float[][] b )
	{
		var o = new float[3][];
		for ( int i = 0; i < 3; i++ )
		{
			o[i] = new float[3];
			for ( int j = 0; j < 3; j++ )
				for ( int k = 0; k < 3; k++ )
					o[i][j] += a[i][k] * b[k][j];
		}
		return o;
	}

	static float[][] AxisX( float deg )
	{
		var r = deg * MathF.PI / 180f; var c = MathF.Cos( r ); var s = MathF.Sin( r );
		return new[] { new[] { 1f, 0f, 0f }, new[] { 0f, c, s }, new[] { 0f, -s, c } };
	}
	static float[][] AxisY( float deg )
	{
		var r = deg * MathF.PI / 180f; var c = MathF.Cos( r ); var s = MathF.Sin( r );
		return new[] { new[] { c, 0f, -s }, new[] { 0f, 1f, 0f }, new[] { s, 0f, c } };
	}
	static float[][] AxisZ( float deg )
	{
		var r = deg * MathF.PI / 180f; var c = MathF.Cos( r ); var s = MathF.Sin( r );
		return new[] { new[] { c, s, 0f }, new[] { -s, c, 0f }, new[] { 0f, 0f, 1f } };
	}

	// Basis change AC -> sandbox as row-vector matrices: v_sandbox = v_ac * C.
	static readonly float[][] BasisC =
	{
		new[] { 0f, -1f, 0f }, new[] { 0f, 0f, 1f }, new[] { -1f, 0f, 0f },
	};
	static readonly float[][] BasisCInverse = // transpose (orthogonal)
	{
		new[] { 0f, 0f, -1f }, new[] { -1f, 0f, 0f }, new[] { 0f, 1f, 0f },
	};

	static Rotation ConvertRotation( float[] eulerDeg )
	{
		if ( eulerDeg[0] == 0f && eulerDeg[1] == 0f && eulerDeg[2] == 0f )
			return Rotation.Identity;

		// AC rotation (row-vector, X then Y then Z), conjugated into sandbox basis.
		// AC createFromEuler: heading about -Y, pitch about X, roll about Z (vecmath.rs).
		var mac = Mul3( Mul3( AxisX( eulerDeg[1] ), AxisY( -eulerDeg[0] ) ), AxisZ( eulerDeg[2] ) );
		return RotationFromAcMatrix( mac );
	}

	/// <summary>Node world rotation (4x4 row-vector) converted like <see cref="ConvertRotation"/>.</summary>
	static Rotation ConvertMatrixRotation( float[][] world4 )
	{
		var m3 = new[]
		{
			new[] { world4[0][0], world4[0][1], world4[0][2] },
			new[] { world4[1][0], world4[1][1], world4[1][2] },
			new[] { world4[2][0], world4[2][1], world4[2][2] },
		};
		return RotationFromAcMatrix( m3 );
	}

	static Rotation RotationFromAcMatrix( float[][] mac )
	{
		// M_sandbox = C^-1 * M_ac * C. Convert the row-vector matrix to a quaternion
		// via its transpose (column-vector form).
		var ms = Mul3( Mul3( BasisCInverse, mac ), BasisC );
		// mirrored basis (negative determinant) has no rotation equivalent
		var det = ms[0][0] * (ms[1][1] * ms[2][2] - ms[1][2] * ms[2][1])
			- ms[0][1] * (ms[1][0] * ms[2][2] - ms[1][2] * ms[2][0])
			+ ms[0][2] * (ms[1][0] * ms[2][1] - ms[1][1] * ms[2][0]);
		if ( det <= 0f ) return Rotation.Identity;
		// column-vector rotation matrix R = ms^T: R[i][j] = ms[j][i]
		float R( int i, int j ) => ms[j][i];

		var trace = R( 0, 0 ) + R( 1, 1 ) + R( 2, 2 );
		float x, y, z, w;
		if ( trace > 0f )
		{
			var s = MathF.Sqrt( trace + 1f ) * 2f;
			w = 0.25f * s;
			x = (R( 2, 1 ) - R( 1, 2 )) / s;
			y = (R( 0, 2 ) - R( 2, 0 )) / s;
			z = (R( 1, 0 ) - R( 0, 1 )) / s;
		}
		else if ( R( 0, 0 ) > R( 1, 1 ) && R( 0, 0 ) > R( 2, 2 ) )
		{
			var s = MathF.Sqrt( 1f + R( 0, 0 ) - R( 1, 1 ) - R( 2, 2 )) * 2f;
			w = (R( 2, 1 ) - R( 1, 2 )) / s;
			x = 0.25f * s;
			y = (R( 0, 1 ) + R( 1, 0 )) / s;
			z = (R( 0, 2 ) + R( 2, 0 )) / s;
		}
		else if ( R( 1, 1 ) > R( 2, 2 ) )
		{
			var s = MathF.Sqrt( 1f + R( 1, 1 ) - R( 0, 0 ) - R( 2, 2 )) * 2f;
			w = (R( 0, 2 ) - R( 2, 0 )) / s;
			x = (R( 0, 1 ) + R( 1, 0 )) / s;
			y = 0.25f * s;
			z = (R( 1, 2 ) + R( 2, 1 )) / s;
		}
		else
		{
			var s = MathF.Sqrt( 1f + R( 2, 2 ) - R( 0, 0 ) - R( 1, 1 )) * 2f;
			w = (R( 1, 0 ) - R( 0, 1 )) / s;
			x = (R( 0, 2 ) + R( 2, 0 )) / s;
			y = (R( 1, 2 ) + R( 2, 1 )) / s;
			z = 0.25f * s;
		}
		return new Rotation( x, y, z, w );
	}

	// Returned when the track has no preview image: rendering a whole-track thumbnail
	// would load every model and texture of the track, which pins HDDs in the menu.
	static readonly Texture Placeholder = CreatePlaceholder();

	static Texture CreatePlaceholder()
	{
		var bytes = new byte[256 * 256 * 4];
		for ( int i = 0; i < bytes.Length; i += 4 )
		{
			bytes[i] = bytes[i + 1] = bytes[i + 2] = 32;
			bytes[i + 3] = 255;
		}
		return Texture.Create( 256, 256 ).WithData( bytes ).WithStaticUsage().Finish();
	}

	protected override Texture GetThumbnail()
	{
		foreach ( var candidate in new[] { "preview.png", "preview.jpg", "preview_default.jpg" } )
		{
			var rel = $"{trackDirRel}/ui/{candidate}";
			if ( !Host.FileSystem.FileExists( rel ) ) continue;
			var data = Host.FileSystem.ReadAllBytes( rel ).ToArray();
			var texture = TextureDecode.FromImageBytes( data, rel );
			if ( texture is not null ) return texture;
		}
		return Placeholder;
	}

	protected override void BuildScene()
	{
		var trackName = trackDirRel[(trackDirRel.LastIndexOf( '/' ) + 1)..];
		Root = new GameObject( true, layout.Length == 0 ? trackName : $"{trackName} ({layout})" );

		// Outdoor daylight (AC tracks carry no light entities): a sun and the default sky
		// so the scene is lit standalone; harmless when spawned into an already-lit scene.
		var sunGo = new GameObject( true, "Sun" )
		{
			Parent = Root,
			WorldRotation = Rotation.LookAt( new Vector3( 0.35f, 0.15f, -1f ).Normal ),
		};
		var sun = sunGo.AddComponent<DirectionalLight>();
		sun.Shadows = true;
		new GameObject( true, "Sky" ) { Parent = Root }.AddComponent<SkyBox2D>();

		var entries = iniRel is not null
			? TrackFiles.ParseModels( Host.FileSystem.ReadAllBytes( iniRel ).ToArray(), trackDirRel )
			: new List<ModelEntry>
			{
				new() { File = $"{trackDirRel}/{trackName}.kn5" },
			};

		foreach ( var entry in entries )
		{
			if ( string.IsNullOrEmpty( entry.File ) ) continue;
			if ( !Host.FileSystem.FileExists( entry.File ) ) continue;

			var model = Model.Load( $"mount://{Host.Ident}/{GameMount.ModelPath( entry.File )}" );
			if ( model is null ) continue;

			var go = new GameObject( true, System.IO.Path.GetFileNameWithoutExtension( entry.File ) )
			{
				Parent = Root,
				WorldPosition = ToSandboxPosition( entry.Position ),
				WorldRotation = ConvertRotation( entry.Rotation ),
			};
			go.AddComponent<ModelRenderer>().Model = model;
			var collider = go.AddComponent<ModelCollider>();
			collider.Model = model;
			collider.Static = true;
		}

		// Player spawns from the track's own placements: AC_HOTLAP_START_/AC_START_/
		// AC_GRID_ markers first, then AC_PIT_n pit boxes (ren=False helper meshes in
		// the track kn5s; world transforms from the node graph).
		var spawnCandidates = new List<(int Priority, string Name, float[] Position, float[][] Matrix)>();
		foreach ( var entry in entries )
		{
			if ( string.IsNullOrEmpty( entry.File ) || !Host.FileSystem.FileExists( entry.File ) ) continue;
			Kn5 kn5;
			try { kn5 = GameMount.OpenKn5( Host.FileSystem, entry.File ); }
			catch ( Exception e ) when ( e is InvalidDataException or IOException ) { continue; }

			for ( int i = 0; i < kn5.Nodes.Count; i++ )
			{
				var name = kn5.Nodes[i].Name.Text;
				int priority;
				if ( name.StartsWith( "AC_HOTLAP_START_", StringComparison.OrdinalIgnoreCase )
					|| name.StartsWith( "AC_START_", StringComparison.OrdinalIgnoreCase )
					|| name.StartsWith( "AC_GRID_", StringComparison.OrdinalIgnoreCase ) )
					priority = 100;
				else if ( name.StartsWith( "AC_PIT_", StringComparison.OrdinalIgnoreCase ) )
					priority = 50;
				else continue;

				var suffix = name[(name.LastIndexOf( '_' ) + 1)..];
				if ( int.TryParse( suffix, out var index ) ) priority -= index;
				if ( priority < 1 ) priority = 1;

				var world = Kn5IO.WorldMatrix( kn5, i );
				spawnCandidates.Add( (priority, name, new[] { world[3][0], world[3][1], world[3][2] }, world) );
			}
		}

		foreach ( var spawn in spawnCandidates )
		{
			var go = new GameObject( true, spawn.Name )
			{
				Parent = Root,
				WorldPosition = ToSandboxPosition( spawn.Position ) + new Vector3( 0f, 0f, Meter * 0.5f ),
				WorldRotation = ConvertMatrixRotation( spawn.Matrix ),
			};
			go.AddComponent<SpawnPoint>().Priority = spawn.Priority;
		}
	}
}
