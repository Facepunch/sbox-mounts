// Headless verification harness for the pure-C# Sims 4 parser (Code/Sims4).
// Commands:
//   index <installDir>
//   dump <installDir> <name-substring>
//   verify-mlod <installDir> <name-substring> <expected.s4s.mlod>
//   verify-texture <packagePath> <type:group:instance> <expected.png>
// verify-texture choice (plan Step 7 branch): expected PNGs are decoded with the same
// minimal PNG decoder shipped in Code/Sims4/Textures (no System.Drawing), then pixels compared.
using TheSims4;
using TheSims4.Dbpf;
using TheSims4.Resources;
using TheSims4.Textures;

return Commands.Run( args );

static class Commands
{
	public static int Run( string[] args )
	{
		if ( args.Length < 2 ) return Usage();
		try
		{
			return args[0] switch
			{
				"index" => Index( args[1] ),
				"dump" => args.Length >= 3 ? Dump( args[1], args[2] ) : Usage(),
				"find" => args.Length >= 3 ? Find( args[1], args[2] ) : Usage(),
				"verify-mlod" => args.Length >= 4 ? VerifyMlod( args[1], args[2], args[3] ) : Usage(),
				"verify-texture" => args.Length >= 4 ? VerifyTexture( args[1], args[2], args[3] ) : Usage(),
				"probe-modl" => args.Length >= 3 ? ProbeModl( args[1], args[2] ) : Usage(),
				"probe-stbl" => args.Length >= 2 ? ProbeStbl( args[1] ) : Usage(),
				"decode-texture" => args.Length >= 4 ? DecodeTexture( args[1], args[2], args[3] ) : Usage(),
				_ => Usage(),
			};
		}
		catch ( Exception ex )
		{
			Console.Error.WriteLine( $"ERROR {ex.GetType().Name}: {ex.Message}" );
			return 1;
		}
	}

	static int Usage()
	{
		Console.Error.WriteLine( "usage: index <installDir> | dump <installDir> <name> | verify-mlod <installDir> <name> <expected.s4s.mlod> | verify-texture <package> <tgi> <expected.png>" );
		return 2;
	}

	static int Index( string installDir )
	{
		var files = new PhysicalGameFiles( installDir );
		var sw = System.Diagnostics.Stopwatch.StartNew();
		var catalog = SimsCatalog.Build( files, msg => Console.Error.WriteLine( "WARN " + msg ) );
		Console.WriteLine( $"packages={catalog.Packages.Packages.Count} objcEntries={catalog.Packages.CountOfType( ResourceTypes.Objc )} objects={catalog.Objects.Count} strings={catalog.Strings.Count} elapsed={sw.Elapsed.TotalSeconds:0.#}s" );
		return catalog.Objects.Count > 0 ? 0 : 1;
	}

	static int Find( string installDir, string substring )
	{
		var catalog = SimsCatalog.Build( new PhysicalGameFiles( installDir ) );
		int n = 0;
		foreach ( var o in catalog.Objects.Where( o => o.Name.Contains( substring, StringComparison.OrdinalIgnoreCase ) ) )
		{
			Console.WriteLine( o.Name + " proto=" + o.PrototypeId.ToString( "X16" ) + " path=" + o.MountPath + " blocks=[" + string.Join( ",", o.ModelBlocks ) + "]" );
			n++;
		}
		Console.WriteLine( "matches=" + n );
		return n > 0 ? 0 : 1;
	}

	static CatalogObject? FindObject( SimsCatalog catalog, string substring ) =>
		catalog.Objects.FirstOrDefault( o => string.Equals( o.Name, substring, StringComparison.OrdinalIgnoreCase ) )
		?? catalog.Objects.FirstOrDefault( o => o.Name.Contains( substring, StringComparison.OrdinalIgnoreCase ) );

	static List<DecodedMesh> LoadFullMeshes( SimsCatalog catalog, CatalogObject obj )
	{
		Func<TgiKey, byte[]?> resolve = key => catalog.Packages.Read( key );
		foreach ( var blockKey in obj.ModelBlocks )
		{
			var payload = resolve( blockKey );
			if ( payload == null ) continue;
			var container = RcolContainer.Parse( payload );
			if ( container.RootTag != "MODL" ) container = RcolContainer.FromRawChunk( payload );
			var modl = ModlInfo.Parse( container );
			var lod = modl.Lods.Where( l => !l.IsSunShadow ).OrderBy( l => l.Id ).FirstOrDefault();
			if ( lod == null ) continue;
			return SimsCatalog.LoadMlodMeshes( container, lod.BlockRef, resolve, decodeGeometry: true );
		}
		return new List<DecodedMesh>();
	}

	static int Dump( string installDir, string substring )
	{
		var catalog = SimsCatalog.Build( new PhysicalGameFiles( installDir ) );
		var obj = FindObject( catalog, substring );
		if ( obj == null ) { Console.Error.WriteLine( $"no object matching '{substring}'" ); return 1; }
		Console.WriteLine( $"name={obj.Name}" );
		Console.WriteLine( $"prototypeId={obj.PrototypeId:X16} pack={obj.PackDir} mountPath={obj.MountPath}" );
		Console.WriteLine( $"modelBlocks=[{string.Join( ",", obj.ModelBlocks )}] fallback={obj.FallbackKey}" );
		var byMesh = SimsCatalog.ResolveMaterialsByMesh( catalog.Packages, obj, catalog.Strings );
		foreach ( var m in byMesh.SelectMany( x => x ) )
			Console.WriteLine( $"material mesh={m.MeshIndex} variant='{m.VariantName}' key={m.MaterialDefinitionKey} shader={ShaderNames.NameOf( m.ShaderHash )} diffuse={m.Diffuse} alpha={m.Alpha} normal={m.Normal} spec={m.Specular} shininess={m.Shininess}" );
		Console.WriteLine( "defaultMaterials=" + byMesh.Count( x => x.Count > 0 ) );
		var meshes = LoadFullMeshes( catalog, obj );
		Console.WriteLine( $"meshes.decoded={meshes.Count}" );
		foreach ( var mesh in meshes )
		{
			var bounds = ComputedBounds( mesh.Positions );
			Console.WriteLine( $"mesh shader={mesh.ShaderName} verts={mesh.Positions.Length} indices={mesh.Indices.Length} startIndex={mesh.StartIndex} states={mesh.States.Count} unsupported={mesh.UnsupportedReason ?? "-"} boundsMin={bounds.Min} boundsMax={bounds.Max}" );
			foreach ( var st in mesh.States )
				Console.WriteLine( $"  state hash={st.StateHash:X8} minV={st.MinVertexIndex} count={st.VertexCount} startIdx={st.StartIndex} prims={st.PrimitiveCount}" );
		}
		var converted = Geometry.ConvertMeshes( meshes );
		Console.WriteLine( $"meshes.converted={converted.Count}" );
		foreach ( var cm in converted )
		{
			string alphaInfo = "nocolor";
			if ( cm.Colors.Length > 0 )
			{
				int mn = 255, mx = 0; long sum = 0; int zeros = 0;
				for ( int vi = 3; vi < cm.Colors.Length; vi += 4 ) { int a = cm.Colors[vi]; if ( a < mn ) mn = a; if ( a > mx ) mx = a; sum += a; if ( a == 0 ) zeros++; }
				int nv = cm.Colors.Length / 4;
				alphaInfo = "colorAlpha min=" + mn + " max=" + mx + " mean=" + ( sum / Math.Max( 1, nv ) ) + " zeros=" + zeros + "/" + nv;
			}
			Console.WriteLine( $"converted verts={cm.Positions.Length} indices={cm.Indices.Length} boundsMin={cm.Bounds.Min} boundsMax={cm.Bounds.Max} {alphaInfo}" );
		}
		return 0;
	}

	static SimBounds ComputedBounds( SimVector3[] positions )
	{
		var min = new SimVector3( float.MaxValue, float.MaxValue, float.MaxValue );
		var max = new SimVector3( float.MinValue, float.MinValue, float.MinValue );
		foreach ( var p in positions ) { min = SimVector3.Min( min, p ); max = SimVector3.Max( max, p ); }
		return new SimBounds( min, max );
	}

	static int VerifyMlod( string installDir, string substring, string expectedPath )
	{
		var catalog = SimsCatalog.Build( new PhysicalGameFiles( installDir ) );
		var obj = FindObject( catalog, substring );
		if ( obj == null ) { Console.Error.WriteLine( $"no object matching '{substring}'" ); return 1; }

		var goldenBytes = File.ReadAllBytes( expectedPath );
		RcolContainer goldenContainer;
		try
		{
			goldenContainer = RcolContainer.Parse( goldenBytes );
			if ( goldenContainer.RootTag != "MLOD" ) goldenContainer = RcolContainer.FromRawChunk( goldenBytes );
		}
		catch ( InvalidDataException )
		{
			goldenContainer = RcolContainer.FromRawChunk( goldenBytes );
		}
		var golden = MlodParser.Parse( goldenContainer.RootData, goldenContainer, _ => null, decodeGeometry: true )
			.Where( m => !m.IsShadow ).ToList();

		var live = LoadFullMeshes( catalog, obj ).Where( m => !m.IsShadow ).ToList();

		Console.WriteLine( $"object='{obj.Name}' goldenMeshes={golden.Count} liveMeshes={live.Count}" );
		bool ok = golden.Count == live.Count;
		for ( int i = 0; i < Math.Min( golden.Count, live.Count ); i++ )
		{
			var g = golden[i]; var l = live[i];
			var gb = ComputedBounds( g.Positions );
			var lb = ComputedBounds( l.Positions );
			bool countsOk = g.Positions.Length == l.Positions.Length && g.Indices.Length == l.Indices.Length;
			bool boundsOk = Close( gb.Min, lb.Min ) && Close( gb.Max, lb.Max );
			Console.WriteLine( $"mesh{i} shader={l.ShaderName} verts golden={g.Positions.Length} live={l.Positions.Length} indices golden={g.Indices.Length} live={l.Indices.Length} boundsOk={boundsOk} goldenMin={gb.Min} liveMin={lb.Min}" );
			ok &= countsOk && boundsOk;
		}
		Console.WriteLine( ok ? "PASS" : "FAIL" );
		return ok ? 0 : 1;
	}

	static bool Close( SimVector3 a, SimVector3 b ) =>
		MathF.Abs( a.X - b.X ) <= 0.001f && MathF.Abs( a.Y - b.Y ) <= 0.001f && MathF.Abs( a.Z - b.Z ) <= 0.001f;

	static int VerifyTexture( string packagePath, string tgiText, string expectedPng )
	{
		var key = TgiKey.Parse( tgiText );
		// packagePath is an install dir: scan packages for the first entry matching the key.
		byte[] payload = null;
		string foundIn = null;
		if ( Directory.Exists( packagePath ) )
		{
			var scanFiles = new PhysicalGameFiles( packagePath );
			foreach ( var rel in scanFiles.EnumeratePackages() )
			{
				DbpfPackage pkg;
				try { pkg = DbpfPackage.Open( () => scanFiles.Open( rel ), rel ); } catch { continue; }
				var hit = pkg.Find( key );
				if ( hit != null ) { payload = pkg.Read( hit.Value ); foundIn = rel; break; }
			}
		}
		else
		{
			var pkg = DbpfPackage.Open( () => File.OpenRead( packagePath ), packagePath );
			payload = pkg.Read( key );
			foundIn = packagePath;
		}
		if ( payload == null ) throw new InvalidDataException( "key " + key + " not found (scanned " + packagePath + ")" );
		Console.WriteLine( "foundIn=" + foundIn );
		var decoded = ImageDecoders.Decode( payload, key.Type ) ?? throw new InvalidDataException( $"unsupported texture format for {key}" );
		var expected = ImageDecoders.Decode( File.ReadAllBytes( expectedPng ), 0 ) ?? throw new InvalidDataException( "could not decode expected PNG" );
		Console.WriteLine( $"decoded={decoded.Width}x{decoded.Height} expected={expected.Width}x{expected.Height}" );
		if ( decoded.Width != expected.Width || decoded.Height != expected.Height )
		{
			Console.WriteLine( "FAIL dimensions" );
			return 1;
		}
		long error = 0;
		for ( int i = 0; i < decoded.Rgba.Length; i++ )
			error += Math.Abs( decoded.Rgba[i] - expected.Rgba[i] );
		double mean = (double)error / decoded.Rgba.Length;
		Console.WriteLine( $"meanAbsError={mean:0.###} (limit 2)" );
		bool ok = mean < 2.0;
		Console.WriteLine( ok ? "PASS" : "FAIL" );
		return ok ? 0 : 1;
	}
	static int DecodeTexture( string installDir, string tgiText, string outPng )
	{
		var key = TgiKey.Parse( tgiText );
		var files = new PhysicalGameFiles( installDir );
		byte[] payload = null;
		uint foundType = 0;
		foreach ( var rel in files.EnumeratePackages() )
		{
			DbpfPackage pkg;
			try { pkg = DbpfPackage.Open( () => files.Open( rel ), rel ); } catch { continue; }
			var hit = pkg.Find( key );
			if ( hit != null ) { payload = pkg.Read( hit.Value ); foundType = hit.Value.Key.Type; break; }
		}
		if ( payload == null ) { Console.Error.WriteLine( "key not found" ); return 1; }
		var image = ImageDecoders.Decode( payload, foundType );
		if ( image == null ) { Console.Error.WriteLine( "decode failed" ); return 1; }
		WritePng( outPng, image );
		Console.WriteLine( "wrote " + outPng + " " + image.Width + "x" + image.Height + " type=0x" + foundType.ToString( "X8" ) );
		return 0;
	}

	static void WritePng( string path, DecodedImage image )
	{
		using var ms = new MemoryStream();
		ms.Write( new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 } );
		void Chunk( string type, byte[] data )
		{
			var lenBytes = BitConverter.GetBytes( (uint)data.Length );
			if ( BitConverter.IsLittleEndian ) Array.Reverse( lenBytes );
			ms.Write( lenBytes );
			var typeBytes = System.Text.Encoding.ASCII.GetBytes( type );
			ms.Write( typeBytes );
			ms.Write( data );
			uint crc = 0xFFFFFFFF;
			foreach ( var b in typeBytes ) crc = Crc32( crc, b );
			foreach ( var b in data ) crc = Crc32( crc, b );
			crc ^= 0xFFFFFFFF;
			var crcBytes = BitConverter.GetBytes( crc );
			if ( BitConverter.IsLittleEndian ) Array.Reverse( crcBytes );
			ms.Write( crcBytes );
		}
		var ihdr = new byte[13];
		BitConverter.TryWriteBytes( ihdr.AsSpan( 0, 4 ), (uint)image.Width );
		BitConverter.TryWriteBytes( ihdr.AsSpan( 4, 4 ), (uint)image.Height );
		// TryWriteBytes is little-endian; PNG is big-endian: reverse each field.
		Array.Reverse( ihdr, 0, 4 ); Array.Reverse( ihdr, 4, 4 );
		ihdr[8] = 8; ihdr[9] = 6;
		Chunk( "IHDR", ihdr );
		using var raw = new MemoryStream();
		for ( int y = 0; y < image.Height; y++ )
		{
			raw.WriteByte( 0 );
			raw.Write( image.Rgba, y * image.Width * 4, image.Width * 4 );
		}
		using var compressed = new MemoryStream();
		using ( var zlib = new System.IO.Compression.ZLibStream( compressed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true ) )
			raw.WriteTo( zlib );
		Chunk( "IDAT", compressed.ToArray() );
		Chunk( "IEND", Array.Empty<byte>() );
		File.WriteAllBytes( path, ms.ToArray() );
	}

	static uint Crc32( uint crc, byte b )
	{
		crc ^= b;
		for ( int i = 0; i < 8; i++ ) crc = ( crc & 1 ) != 0 ? ( crc >> 1 ) ^ 0xEDB88320u : crc >> 1;
		return crc;
	}

	static int ProbeStbl( string packagePath )
	{
		var pkg = DbpfPackage.Open( () => File.OpenRead( packagePath ), packagePath );
		int total = 0;
		foreach ( var e in pkg.Entries.Where( e => e.Key.Type == ResourceTypes.Stbl ) )
		{
			var entries = StblParser.ParseEntries( pkg.Read( e ) );
			total += entries.Count;
			Console.WriteLine( "stbl " + e.Key + " entries=" + entries.Count + " first=" + ( entries.Count > 0 ? entries[0].Value : "-" ) );
		}
		Console.WriteLine( "total=" + total );
		return 0;
	}

	static int ProbeModl( string installDir, string tgiText )
	{
		var key = TgiKey.Parse( tgiText );
		var files = new PhysicalGameFiles( installDir );
		DbpfPackage foundPkg = null; DbpfEntry foundEntry = default; bool has = false;
		foreach ( var rel in files.EnumeratePackages() )
		{
			DbpfPackage pkg;
			try { pkg = DbpfPackage.Open( () => files.Open( rel ), rel ); } catch { continue; }
			var hit = pkg.Find( key );
			if ( hit != null ) { foundPkg = pkg; foundEntry = hit.Value; has = true; break; }
		}
		if ( !has ) { Console.Error.WriteLine( "key not found" ); return 1; }
		var payload = foundPkg.Read( foundEntry );
		Console.WriteLine( "package=" + foundPkg.SourceName + " payloadLen=" + payload.Length + " firstBytes=" + BitConverter.ToString( payload.Take( 16 ).ToArray() ) );
		var container = RcolContainer.Parse( payload );
		Console.WriteLine( "rootTag=" + container.RootTag + " public=" + container.Public.Count + " private=" + container.Private.Count + " delayed=" + container.Delayed.Count );
		for ( int i = 0; i < container.Public.Count; i++ ) Console.WriteLine( "public[" + i + "] key=" + container.Public[i].Key + " tag=" + container.TagOf( container.Public[i].Data ) + " len=" + container.Public[i].Data.Length );
		for ( int i = 0; i < container.Private.Count; i++ ) Console.WriteLine( "private[" + i + "] key=" + container.Private[i].Key + " tag=" + container.TagOf( container.Private[i].Data ) + " len=" + container.Private[i].Data.Length );
		for ( int i = 0; i < container.Delayed.Count; i++ ) Console.WriteLine( "delayed[" + i + "] " + container.Delayed[i] );
		var modl = ModlInfo.Parse( container );
		foreach ( var lod in modl.Lods )
		{
			var resolvedKey = container.ResolveRefKey( lod.BlockRef );
			bool embedded = container.TryGetChunkData( lod.BlockRef, out var chunkData );
			Console.WriteLine( "lod id=" + lod.Id + " sun=" + lod.IsSunShadow + " ref=0x" + lod.BlockRef.ToString("X8") + " resolvedKey=" + resolvedKey + " embedded=" + embedded + " embeddedTag=" + ( embedded ? container.TagOf( chunkData ) : "-" ) );
		}
		return 0;
	}
}
