// Headless verification harness for the pure-C# KN5 parser (Code/AssettoCorsa).
// Commands:
//   gen-fixture <out.kn5>   write the synthetic v6 fixture from the mount plan
//   verify <file.kn5>       assert hand-computed expectations; exit 1 on any FAIL
//   parse <file.kn5>        print structure summary (diagnostic for real-install files)
using System.Text;
using AssettoCorsa;

return Commands.Run( args );

static class Commands
{
	public static int Run( string[] args )
	{
		if ( args.Length < 2 || args.Length > 4 ) return Usage();
		try
		{
			return args[0] switch
			{
				"gen-fixture" => GenFixture( args[1] ),
				"verify" => Verify( args[1] ),
				"parse" => Parse( args[1] ),
				"materials" => Materials( args[1] ),
				"extract" => Extract( args[1], args[2], args[3] ),
				"meshstats" => MeshStats( args[1] ),
				"volumes" => Volumes( args[1], args[2] ),
				"bounds" => BoundsCmd( args[1], args.Length > 2 ? float.Parse( args[2] ) : 50f ),
				"jpegdir" => JpegDir( args[1] ),
				"meshcheck" => MeshCheck( args[1], args[2] ),
				"ddsinfo" => DdsInfo( args[1] ),
				"cardata" => CarDataCmd( args[1] ),
				_ => Usage(),
			};
		}
		catch ( Exception e )
		{
			Console.Error.WriteLine( $"error: {e.Message}" );
			return 2;
		}
	}

	static int Usage()
	{
		Console.Error.WriteLine( "usage: gen-fixture <out.kn5> | verify <file.kn5> | parse <file.kn5>" );
		return 2;
	}

	static void Str( BinaryWriter w, string text )
	{
		var b = Encoding.UTF8.GetBytes( text );
		w.Write( b.Length );
		w.Write( b );
	}

	static void Mat( float[][] m, float tx, float ty, float tz )
	{
		// identity with translation in row 3, unless a component is the identity-translation marker
		m[0] = new[] { 1f, 0f, 0f, 0f };
		m[1] = new[] { 0f, 1f, 0f, 0f };
		m[2] = new[] { 0f, 0f, 1f, 0f };
		m[3] = new[] { tx, ty, tz, 1f };
	}

	static void WriteMatrix( BinaryWriter w, float tx, float ty, float tz )
	{
		var m = new float[4][];
		Mat( m, tx, ty, tz );
		foreach ( var row in m ) foreach ( var f in row ) w.Write( f );
	}

	static void Vertex( BinaryWriter w, float[] pos, float[] uv, bool skinned )
	{
		w.Write( pos[0] ); w.Write( pos[1] ); w.Write( pos[2] );
		w.Write( 0f ); w.Write( 0f ); w.Write( 1f ); // normal
		w.Write( uv[0] ); w.Write( uv[1] );
		w.Write( 1f ); w.Write( 0f ); w.Write( 0f ); // tangent
		if ( skinned )
		{
			w.Write( 1f ); w.Write( 0f ); w.Write( 0f ); w.Write( 0f ); // weights
			w.Write( 0f ); w.Write( 0f ); w.Write( 0f ); w.Write( 0f ); // bone indices
		}
	}

	static int GenFixture( string path )
	{
		using var fs = File.Create( path );
		using var w = new BinaryWriter( fs );
		w.Write( Encoding.ASCII.GetBytes( "sc6969" ) );
		w.Write( 6u ); // version
		w.Write( 0u ); // dlc key

		// textures
		w.Write( 1 );
		w.Write( 1 ); // active
		Str( w, "tex0.dds" );
		var img = Encoding.ASCII.GetBytes( "FAKEDDS0123456789" );
		w.Write( (uint)img.Length );
		w.Write( img );

		// materials
		w.Write( 1 );
		Str( w, "mat0" );
		Str( w, "ksDiffuse" );
		w.Write( (byte)0 ); // alpha blend
		w.Write( (byte)1 ); // alpha tested
		w.Write( 0 ); // depth mode (version > 4)
		w.Write( 1 ); // property count
		Str( w, "alphaRef" );
		w.Write( 0.25f );
		for ( int i = 0; i < 9; i++ ) w.Write( 0f );
		w.Write( 1 ); // texture slot count
		Str( w, "txDiffuse" );
		w.Write( 0 );
		Str( w, "tex0.dds" );

		// root node (class 1, translation (1,2,3)), 2 children
		w.Write( 1 ); Str( w, "root" ); w.Write( 2 ); w.Write( (byte)1 );
		WriteMatrix( w, 1f, 2f, 3f );

		// body mesh node (class 2)
		w.Write( 2 ); Str( w, "body_LOD_A" ); w.Write( 0 ); w.Write( (byte)1 );
		w.Write( (byte)1 ); w.Write( (byte)1 ); w.Write( (byte)0 );
		w.Write( 4u );
		Vertex( w, new[] { 0f, 0f, 0f }, new[] { 0f, 0f }, false );
		Vertex( w, new[] { 1f, 0f, 0f }, new[] { 1f, 0f }, false );
		Vertex( w, new[] { 1f, 1f, 0f }, new[] { 1f, 1f }, false );
		Vertex( w, new[] { 0f, 1f, 1f }, new[] { 0f, 1f }, false );
		w.Write( 6u );
		foreach ( var idx in new ushort[] { 0, 1, 2, 0, 2, 3 } ) w.Write( idx );
		w.Write( 0u ); // material id
		w.Write( 0u ); w.Write( 0f ); w.Write( 100f ); // layer, lod in, lod out
		w.Write( 0f ); w.Write( 0f ); w.Write( 0f ); w.Write( 1f ); w.Write( (byte)1 ); // sphere + renderable

		// driver skinned node (class 3)
		w.Write( 3 ); Str( w, "driver" ); w.Write( 0 ); w.Write( (byte)1 );
		w.Write( (byte)0 ); w.Write( (byte)1 ); w.Write( (byte)0 );
		w.Write( 1 ); // bone count
		Str( w, "bone0" );
		WriteMatrix( w, 0f, 1f, 0f );
		w.Write( 3u );
		Vertex( w, new[] { 0f, 0f, 0f }, new[] { 0f, 0f }, true );
		Vertex( w, new[] { 1f, 0f, 0f }, new[] { 1f, 0f }, true );
		Vertex( w, new[] { 0f, 1f, 0f }, new[] { 0f, 1f }, true );
		w.Write( 3u );
		foreach ( var idx in new ushort[] { 0, 1, 2 } ) w.Write( idx );
		w.Write( 0u );
		w.Write( 0u ); w.Write( 0f ); w.Write( 0f );

		var iniPath = Path.Combine( Path.GetDirectoryName( path ) ?? ".", "fixture_models.ini" );
		File.WriteAllText( iniPath, "; comment\n[MODEL_0]\nFILE=track.kn5\nPOSITION=1.5, -2, x\nROTATION=0, 90, 0\n\n[MODEL_1]\nFILE=sub\\other.kn5\nPOSITION=0,0,0\nROTATION=0,0,0\n\n[MODEL_3]\nFILE=skipped.kn5\n" );
		Console.WriteLine( $"wrote {path} ({fs.Position} bytes)" );
		return 0;
	}

	static bool Close( float a, float b ) => Math.Abs( a - b ) <= 1e-6f;
	static bool Close3( float[] a, params float[] b ) =>
		a.Length >= 3 && Close( a[0], b[0] ) && Close( a[1], b[1] ) && Close( a[2], b[2] );

	sealed class Checks
	{
		public int Failures;
		public void That( bool ok, string name, string detail )
		{
			Console.WriteLine( ok ? $"PASS {name}" : $"FAIL {name}: {detail}" );
			if ( !ok ) Failures++;
		}
	}

	static int Verify( string path )
	{
		var c = new Checks();
		using var fs = File.OpenRead( path );
		var kn5 = Kn5IO.Open( fs );
		using var readerStream = File.OpenRead( path );
		var reader = new Kn5Reader( readerStream );

		c.That( kn5.Version == 6 && kn5.DlcKey == 0, "header", $"version={kn5.Version} dlcKey={kn5.DlcKey}" );
		c.That( kn5.Textures.Count == 1, "texture-count", $"count={kn5.Textures.Count}" );
		if ( kn5.Textures.Count == 1 )
		{
			var t = kn5.Textures[0];
			c.That( t.Active == 1 && t.Size == 17 && t.Offset == 38, "texture-entry", $"active={t.Active} size={t.Size} offset={t.Offset}" );
			var bytes = reader.Texture( t );
			c.That( Encoding.ASCII.GetString( bytes ) == "FAKEDDS0123456789", "texture-bytes", Encoding.ASCII.GetString( bytes ) );
		}
		c.That( kn5.Materials.Count == 1
			&& kn5.Materials[0].Shader.Text == "ksDiffuse"
			&& kn5.Materials[0].AlphaTested
			&& kn5.Materials[0].AlphaBlendMode == 0
			&& kn5.Materials[0].Property( "alphaRef" )?.Value == 0.25f
			&& kn5.Materials[0].DiffuseTexture()?.Text == "tex0.dds",
			"material", kn5.Materials.Count == 1 ? $"shader={kn5.Materials[0].Shader.Text} diffuse={kn5.Materials[0].DiffuseTexture()?.Text}" : $"materials={kn5.Materials.Count}" );
		c.That( kn5.Nodes.Count == 3
			&& kn5.Nodes[0].Class == NodeClass.Base
			&& kn5.Nodes[0].Children.Count == 2 && kn5.Nodes[0].Children[0] == 1 && kn5.Nodes[0].Children[1] == 2
			&& kn5.Nodes[1].Mesh?.VertexStride == 44 && kn5.Nodes[1].Mesh?.MaterialId == 0 && kn5.Nodes[1].Mesh?.LodIn == 0f
			&& kn5.Nodes[2].Class == NodeClass.SkinnedMesh && kn5.Nodes[2].Mesh?.VertexStride == 76
			&& kn5.Nodes[2].Mesh?.Bones.Count == 1 && kn5.Nodes[2].Mesh?.Bones[0].Name.Text == "bone0",
			"nodes", $"nodes={kn5.Nodes.Count}" );
		if ( kn5.Nodes.Count >= 2 && kn5.Nodes[1].Mesh is not null )
		{
			var idx = reader.Indices( kn5.Nodes[1].Mesh );
			var verts = reader.Vertices( kn5.Nodes[1].Mesh );
			c.That( idx.SequenceEqual( new ushort[] { 0, 1, 2, 0, 2, 3 } )
				&& verts.Length == 4 && Close3( verts[2].Position, 1, 1, 0 ) && Close( verts[2].Uv[0], 1 ) && Close( verts[2].Uv[1], 1 ),
				"mesh-verts-indices", $"idx=[{string.Join( ",", idx )}]" );
			var world = Kn5IO.WorldMatrix( kn5, 1 );
			var p0 = Kn5IO.TransformPoint( world, verts[0].Position );
			var p2 = Kn5IO.TransformPoint( world, verts[2].Position );
			c.That( Close3( p0, 1, 2, 3 ) && Close3( p2, 2, 3, 3 ), "world-bake", $"p0=({string.Join( ",", p0 )}) p2=({string.Join( ",", p2 )})" );
		}
		if ( kn5.Nodes.Count >= 3 && kn5.Nodes[2].Mesh is not null )
		{
			var sv = reader.Vertices( kn5.Nodes[2].Mesh );
			c.That( sv.Length == 3 && Close( sv[0].Weights[0], 1 ) && Close( sv[0].BoneIndices[0], 0 ) && Close3( sv[0].Position, 0, 0, 0 ),
				"skinned-vertex", sv.Length > 0 ? $"w0={sv[0].Weights[0]} b0={sv[0].BoneIndices[0]}" : "no verts" );
		}
		{
			var iniPath = Path.Combine( Path.GetDirectoryName( path ) ?? ".", "fixture_models.ini" );
			var entries = TrackFiles.ParseModels( File.ReadAllBytes( iniPath ), "content/tracks/fixture" );
			c.That( entries.Count == 2
				&& entries[0].File == "content/tracks/fixture/track.kn5"
				&& Close3( entries[0].Position, 1.5f, -2f, 0f )
				&& Close( entries[0].Rotation[1], 90f )
				&& entries[1].File == "content/tracks/fixture/sub/other.kn5",
				"trackini", $"count={entries.Count}" );
		}
		Console.WriteLine( c.Failures == 0 ? "verify: all PASS" : $"verify: {c.Failures} FAIL" );
		return c.Failures == 0 ? 0 : 1;
	}

	static int Parse( string path )
	{
		using var fs = File.OpenRead( path );
		var kn5 = Kn5IO.Open( fs );
		var meshes = kn5.Nodes.Count( n => n.Mesh is not null );
		Console.WriteLine( $"version={kn5.Version} textures={kn5.Textures.Count} materials={kn5.Materials.Count} nodes={kn5.Nodes.Count} meshes={meshes}" );
		for ( int i = 0; i < kn5.Nodes.Count; i++ )
		{
			var n = kn5.Nodes[i];
			if ( n.Mesh is null ) continue;
			Console.WriteLine( $"node{i} {n.Name.Text} verts={n.Mesh.VertexCount} idx={n.Mesh.IndexCount} mat={n.Mesh.MaterialId} lodIn={n.Mesh.LodIn} vis={n.Mesh.IsVisible} ren={n.Mesh.IsRenderable} shadow={n.Mesh.CastShadows} act={n.Active} pact={(n.Parent >= 0 ? kn5.Nodes[n.Parent].Active.ToString() : "-")} pos=({Kn5IO.WorldMatrix( kn5, i )[3][0]:F2},{Kn5IO.WorldMatrix( kn5, i )[3][1]:F2},{Kn5IO.WorldMatrix( kn5, i )[3][2]:F2})" );
		}
		return 0;
	}

	static int Materials( string path )
	{
		using var fs = File.OpenRead( path );
		var kn5 = Kn5IO.Open( fs );
		for ( int i = 0; i < kn5.Materials.Count; i++ )
		{
			var m = kn5.Materials[i];
			var props = string.Join( ", ", m.Properties.Select( p => $"{p.Name.Text}={p.Value}" ) );
			var slots = string.Join( ", ", m.Textures.Select( t => $"{t.Name.Text}->{t.Texture.Text}" ) );
			var diffuse = m.DiffuseTexture();
			var entry = diffuse is null ? null : kn5.FindTexture( diffuse );
			Console.WriteLine( $"mat{i} name={m.Name.Text} shader={m.Shader.Text} blend={m.AlphaBlendMode} tested={m.AlphaTested} depth={m.DepthMode}" );
			Console.WriteLine( $"  props: {props}" );
			Console.WriteLine( $"  slots: {slots}" );
			Console.WriteLine( diffuse is null ? "  diffuse: <none>" : entry is null ? $"  diffuse: {diffuse.Text} NOT-EMBEDDED" : $"  diffuse: {diffuse.Text} embedded active={entry.Active} size={entry.Size}" );
		}
		return 0;
	}

	static int Extract( string kn5Path, string texName, string outPath )
	{
		using var fs = File.OpenRead( kn5Path );
		var kn5 = Kn5IO.Open( fs );
		var entry = kn5.Textures.FirstOrDefault( t => t.Name.Text.Equals( texName, StringComparison.OrdinalIgnoreCase ) );
		if ( entry is null ) { Console.Error.WriteLine( $"texture {texName} not embedded" ); return 2; }
		var data = new Kn5Reader( fs ).Texture( entry );
		File.WriteAllBytes( outPath, data );
		Console.WriteLine( $"wrote {outPath} ({data.Length} bytes)" );
		return 0;
	}

	static int MeshStats( string path )
	{
		using var fs = File.OpenRead( path );
		var kn5 = Kn5IO.Open( fs );
		var reader = new Kn5Reader( fs );
		(float Min, float Max) Bounds( IEnumerable<float[]> pts, int c )
		{
			var min = float.MaxValue; var max = float.MinValue;
			foreach ( var p in pts ) { if ( p[c] < min ) min = p[c]; if ( p[c] > max ) max = p[c]; }
			return (min, max);
		}
		for ( int i = 0; i < kn5.Nodes.Count; i++ )
		{
			var node = kn5.Nodes[i];
			if ( node.Class != NodeClass.SkinnedMesh ) continue;
			var world = Kn5IO.WorldMatrix( kn5, i );
			var raw = reader.Vertices( node.Mesh );
			var worldPts = raw.Select( v => Kn5IO.TransformPoint( world, v.Position ) ).ToList();
			var bakedPts = raw.Select( v =>
			{
				var sum = new float[3];
				for ( int k = 0; k < 4; k++ )
				{
					var w = Math.Max( v.Weights[k], 0f );
					var b = (int)Math.Round( v.BoneIndices[k] );
					if ( w <= 0 || b < 0 || b >= node.Mesh.Bones.Count ) continue;
					var tp = Kn5IO.TransformPoint( node.Mesh.Bones[b].Matrix, v.Position );
					for ( int c = 0; c < 3; c++ ) sum[c] += tp[c] * w;
				}
				return sum;
			} ).ToList();
			string Fmt( List<float[]> pts ) => string.Join( " ", Enumerable.Range( 0, 3 ).Select( c =>
			{
				var (min, max) = Bounds( pts, c );
				return $"[{min:F2},{max:F2}]";
			} ) );
			Console.WriteLine( $"node{i} {node.Name.Text} verts={raw.Length} bones={node.Mesh.Bones.Count} world={Fmt( worldPts )} baked={Fmt( bakedPts )}" );
		}
		return 0;
	}

	static int DdsInfo( string path )
	{
		var data = File.ReadAllBytes( path );
		var img = Dds.Decode( data );
		if ( img is null ) { Console.WriteLine( "decode: null" ); return 0; }
		Console.WriteLine( $"decode: {img.Width}x{img.Height} format={img.Format} mips={img.Mips.Count} fullChain={img.HasFullMipChain} alpha={img.HasAlpha}" );
		Console.WriteLine( $"mip0 bytes={img.Mips[0].Length}" );
		try
		{
			var rgba = img.ToRgba();
			long sumR = 0, sumG = 0, sumB = 0, sumA = 0;
			for ( int i = 0; i + 3 < rgba.Pixels.Length; i += 4 * 997 )
			{
				sumR += rgba.Pixels[i]; sumG += rgba.Pixels[i + 1]; sumB += rgba.Pixels[i + 2]; sumA += rgba.Pixels[i + 3];
			}
			Console.WriteLine( $"rgba {rgba.Width}x{rgba.Height} sampleMean R={sumR} G={sumG} B={sumB} A={sumA}" );
		}
		catch ( Exception e ) { Console.WriteLine( "ToRgba threw: " + e.Message ); }
		return 0;
	}

	static int BoundsCmd( string path, float maxExtent )
	{
		using var fs = File.OpenRead( path );
		var kn5 = Kn5IO.Open( fs );
		var reader = new Kn5Reader( fs );
		int flagged = 0;
		for ( int i = 0; i < kn5.Nodes.Count; i++ )
		{
			var node = kn5.Nodes[i];
			if ( node.Mesh is null ) continue;
			var world = Kn5IO.WorldMatrix( kn5, i );
			var raw = reader.Vertices( node.Mesh );
			var mn = new float[] { float.MaxValue, float.MaxValue, float.MaxValue };
			var mx = new float[] { float.MinValue, float.MinValue, float.MinValue };
			foreach ( var v in raw )
			{
				var p = Kn5IO.TransformPoint( world, v.Position );
				for ( int k = 0; k < 3; k++ ) { mn[k] = Math.Min( mn[k], p[k] ); mx[k] = Math.Max( mx[k], p[k] ); }
			}
			var extents = new[] { mx[0] - mn[0], mx[1] - mn[1], mx[2] - mn[2] };
			var maxExt = extents.Max();
			var centroidDist = MathF.Sqrt( mn.Select( ( v, k ) => (v + mx[k]) * (v + mx[k]) / 4f ).Sum() );
			if ( maxExt > maxExtent || centroidDist > 100f )
			{
				flagged++;
				var dists = raw.Select( v => { var p = Kn5IO.TransformPoint( world, v.Position ); return MathF.Sqrt( p[0]*p[0] + p[1]*p[1] + p[2]*p[2] ); } ).OrderBy( d => d ).ToList();
				Console.WriteLine( $"node{i} {node.Name.Text} verts={raw.Length} distFromOrigin p50={dists[dists.Count/2]:F2} p90={dists[(int)(dists.Count*0.9)]:F2} p99={dists[(int)(dists.Count*0.99)]:F2} max={dists[^1]:F2} over100m={dists.Count(d => d > 100f)} over10m={dists.Count(d => d > 10f)}" );
			}
		}
		Console.WriteLine( $"flagged={flagged}" );
		return 0;
	}

	static int Volumes( string path, string match )
	{
		using var fs = File.OpenRead( path );
		var kn5 = Kn5IO.Open( fs );
		var reader = new Kn5Reader( fs );
		for ( int i = 0; i < kn5.Nodes.Count; i++ )
		{
			var node = kn5.Nodes[i];
			if ( node.Mesh is null ) continue;
			if ( !node.Name.Text.Contains( match, StringComparison.OrdinalIgnoreCase ) ) continue;
			var world = Kn5IO.WorldMatrix( kn5, i );
			var raw = reader.Vertices( node.Mesh );
			var badPos = raw.Count( v => v.Position.Any( x => !float.IsFinite( x ) ) );
			var badNorm = raw.Count( v => v.Normal.Any( x => !float.IsFinite( x ) ) );
			var badUv = raw.Count( v => v.Uv.Any( x => !float.IsFinite( x ) ) );
			var badTan = raw.Count( v => v.Tangent.Any( x => !float.IsFinite( x ) ) );
			Console.WriteLine( $"  nonfinite pos={badPos} norm={badNorm} uv={badUv} tan={badTan} of {raw.Length}" );
			var pts = raw.Select( v => Kn5IO.TransformPoint( world, v.Position ) ).ToList();
			var idx = reader.Indices( node.Mesh );
			var c = new float[3];
			foreach ( var p in pts ) for ( int k = 0; k < 3; k++ ) c[k] += p[k] / pts.Count;
			double vol = 0;
			double align = 0;
			var mn = new float[] { float.MaxValue, float.MaxValue, float.MaxValue };
			var mx = new float[] { float.MinValue, float.MinValue, float.MinValue };
			foreach ( var p in pts )
				for ( int k = 0; k < 3; k++ ) { mn[k] = Math.Min( mn[k], p[k] ); mx[k] = Math.Max( mx[k], p[k] ); }
			var rawN = reader.Vertices( node.Mesh );
			for ( int t = 0; t + 2 < idx.Length; t += 3 )
			{
				var a = pts[idx[t]]; var b = pts[idx[t + 1]]; var d = pts[idx[t + 2]];
				var ax = a[0] - c[0]; var ay = a[1] - c[1]; var az = a[2] - c[2];
				var bx = b[0] - c[0]; var by = b[1] - c[1]; var bz = b[2] - c[2];
				var dx = d[0] - c[0]; var dy = d[1] - c[1]; var dz = d[2] - c[2];
				vol += ax * (by * dz - bz * dy) - ay * (bx * dz - bz * dx) + az * (bx * dy - by * dx);
				var ex = b[0] - a[0]; var ey = b[1] - a[1]; var ez = b[2] - a[2];
				var fx = d[0] - a[0]; var fy = d[1] - a[1]; var fz = d[2] - a[2];
				var gx = ey * fz - ez * fy; var gy = ez * fx - ex * fz; var gz = ex * fy - ey * fx;
				foreach ( var vi in new[] { idx[t], idx[t + 1], idx[t + 2] } )
				{
					var wn = Kn5IO.TransformDirection( world, rawN[vi].Normal );
					align += gx * wn[0] + gy * wn[1] + gz * wn[2];
				}
			}
			var bboxVol = (mx[0] - mn[0]) * (mx[1] - mn[1]) * (mx[2] - mn[2]);
			if ( double.IsNaN( vol ) || double.IsInfinity( vol ) || Math.Abs( vol ) > 1e6 )
			{
				var chain = new List<string>();
				for ( var at = i; at >= 0; at = kn5.Nodes[at].Parent )
				{
					var m = kn5.Nodes[at].Matrix;
					chain.Add( $"node{at} {kn5.Nodes[at].Name.Text} act={kn5.Nodes[at].Active} m00={m[0][0]:F3} m11={m[1][1]:F3} m22={m[2][2]:F3} t=({m[3][0]:F2},{m[3][1]:F2},{m[3][2]:F2})" );
				}
				Console.WriteLine( "  chain: " + string.Join( " <- ", chain ) );
			}
			var det = world[0][0] * (world[1][1] * world[2][2] - world[1][2] * world[2][1])
				- world[0][1] * (world[1][0] * world[2][2] - world[1][2] * world[2][0])
				+ world[0][2] * (world[1][0] * world[2][1] - world[1][1] * world[2][0]);
			var uvMin = rawN.Min( v => Math.Min( v.Uv[0], v.Uv[1] ) );
			var uvMax = rawN.Max( v => Math.Max( v.Uv[0], v.Uv[1] ) );
			Console.WriteLine( $"  uvRange=[{uvMin:F3},{uvMax:F3}]" );
			Console.WriteLine( $"node{i} {node.Name.Text} signedVolume={vol / 6.0:F4} bboxVol={bboxVol:F3} ratio={(bboxVol > 0 ? Math.Abs(vol / 6.0) / bboxVol : 0):F3} align={align:F1} tris={idx.Length / 3} det={det:F2}" );
		}
		return 0;
	}

	static int CarDataCmd( string carDir )
	{
		var files = new Dictionary<string, byte[]>( StringComparer.OrdinalIgnoreCase );
		var acdPath = Path.Combine( carDir, "data.acd" );
		if ( File.Exists( acdPath ) )
		{
			var folderName = Path.GetFileName( carDir.TrimEnd( Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar ) );
			var key = Acd.KeyFromString( folderName );
			if ( key is null ) { Console.Error.WriteLine( "no key for folder name" ); return 2; }
			var acd = Acd.Decrypt( File.ReadAllBytes( acdPath ), key );
			foreach ( var kv in acd.Files ) files[kv.Key] = kv.Value;
		}
		else
		{
			var dataDir = Path.Combine( carDir, "data" );
			foreach ( var file in Directory.GetFiles( dataDir ) )
				files[Path.GetFileName( file )] = File.ReadAllBytes( file );
		}
		var data = CarDataParser.Parse( files );
		var peak = data.PowerCurve.Count > 0 ? data.PowerCurve.Max( p => p.TorqueNm ) : 0f;
		Console.WriteLine( $"mass={data.Mass} traction={data.Traction} gears=[{string.Join( ",", data.GearRatios )}] final={data.FinalRatio} rev={data.ReverseRatio}" );
		Console.WriteLine( $"idle={data.IdleRpm} limiter={data.LimiterRpm} torque@5000={data.TorqueAt( 5000f ):F1} peakTorque={peak:F1} powerPoints={data.PowerCurve.Count}" );
		Console.WriteLine( $"brake={data.BrakeMaxTorque} frontShare={data.BrakeFrontShare} handbrake={data.HandbrakeTorque}" );
		Console.WriteLine( $"radiusF={data.TyreRadiusFront} radiusR={data.TyreRadiusRear} widthF={data.TyreWidthFront} widthR={data.TyreWidthRear} gripF={data.GripFront:F2} gripR={data.GripRear:F2}" );
		Console.WriteLine( $"steerLock={data.SteerLockDeg:F1} hubF={data.HubMassFront} hubR={data.HubMassRear} travelF={data.SuspensionTravelFront} travelR={data.SuspensionTravelRear} springF={data.SpringRateFront} springR={data.SpringRateRear}" );
		Console.WriteLine( $"driverEyes={(data.DriverEyes is null ? "-" : string.Join( ",", data.DriverEyes ))}" );
		return 0;
	}

	static int JpegDir( string root )
	{
		int total = 0, flagged = 0;
		foreach ( var file in Directory.GetFiles( root, "preview*.jpg", SearchOption.AllDirectories ) )
		{
			total++;
			var d = File.ReadAllBytes( file );
			string issue = null;
			int sos = 0;
			if ( d.Length < 4 || d[0] != 0xFF || d[1] != 0xD8 ) issue = "not-soi";
			else
			{
				int pos = 2;
				bool done = false;
				while ( !done && pos + 1 < d.Length )
				{
					if ( d[pos] != 0xFF ) { issue = $"desync@{pos}"; break; }
					int marker = d[pos + 1];
					while ( marker == 0xFF && pos + 2 < d.Length ) { pos++; marker = d[pos + 1]; }
					if ( marker == 0xD9 ) { done = true; break; }
					if ( marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7) ) { pos += 2; continue; }
					if ( pos + 3 >= d.Length ) { issue = "trunc-len"; break; }
					int segLen = (d[pos + 2] << 8) | d[pos + 3];
					if ( segLen < 2 || pos + 2 + segLen > d.Length ) { issue = $"badseg marker={marker:X2}@{pos} len={segLen}"; break; }
					pos += 2 + segLen;
					if ( marker == 0xDA )
					{
						sos++;
						// skip entropy data to next real marker
						while ( pos + 1 < d.Length )
						{
							if ( d[pos] != 0xFF ) { pos++; continue; }
							int m2 = d[pos + 1];
							if ( m2 == 0x00 || m2 == 0xFF ) { pos += 2; continue; }
							if ( m2 >= 0xD0 && m2 <= 0xD7 ) { pos += 2; continue; }
							break;
						}
					}
				}
				if ( issue == null && !done ) issue = "no-eoi";
				if ( issue == null && sos > 10 ) issue = $"many-sos={sos}";
			}
			if ( issue != null )
			{
				flagged++;
				Console.WriteLine( $"{issue} sos={sos} size={d.Length} {file}" );
			}
		}
		Console.WriteLine( $"total={total} flagged={flagged}" );
		return 0;
	}

	static int MeshCheck( string path, string match )
	{
		using var fs = File.OpenRead( path );
		var kn5 = Kn5IO.Open( fs );
		var reader = new Kn5Reader( fs );
		for ( int i = 0; i < kn5.Nodes.Count; i++ )
		{
			var node = kn5.Nodes[i];
			if ( node.Mesh is null || !node.Name.Text.Contains( match ) ) continue;
			var world = Kn5IO.WorldMatrix( kn5, i );
			var raw = reader.Vertices( node.Mesh );
			var idx = reader.Indices( node.Mesh );
			int nonFinite = 0, degen = 0, dupIdx = 0;
			var pts = new float[raw.Length][];
			for ( int v = 0; v < raw.Length; v++ )
			{
				var p = Kn5IO.TransformPoint( world, raw[v].Position );
				pts[v] = p;
				if ( !float.IsFinite( p[0] ) || !float.IsFinite( p[1] ) || !float.IsFinite( p[2] ) ) nonFinite++;
			}
			for ( int t = 0; t + 2 < idx.Length; t += 3 )
			{
				int ia = idx[t], ib = idx[t + 1], ic = idx[t + 2];
				if ( ia == ib || ib == ic || ia == ic ) { dupIdx++; continue; }
				var a = pts[ia]; var b = pts[ib]; var c = pts[ic];
				double ux = b[0] - a[0], uy = b[1] - a[1], uz = b[2] - a[2];
				double vx = c[0] - a[0], vy = c[1] - a[1], vz = c[2] - a[2];
				double cx = uy * vz - uz * vy, cy = uz * vx - ux * vz, cz = ux * vy - uy * vx;
				if ( cx * cx + cy * cy + cz * cz < 1e-12 ) degen++;
			}
			Console.WriteLine( $"node{i} {node.Name.Text} verts={raw.Length} tris={idx.Length / 3} nonFinite={nonFinite} degen={degen} dupIdxTris={dupIdx}" );
		}
		return 0;
	}
}
