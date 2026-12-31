using System.Diagnostics;
using UnrealEngine4.Formats;

const string GamePath = @"I:\SteamLibrary\steamapps\common\Tower Unite";
const string MainPak = "Tower/Content/Paks/pakchunk0-WindowsNoEditor.pak";

if ( args.Length == 0 )
{
	Console.WriteLine( "usage: catalog | mesh <package> | texture <package> | material <package> | sound <package> | cue <package> | map <package> | edges" );
	return 1;
}

var command = args[0].ToLowerInvariant();
return command switch
{
	"catalog" => Catalog(),
	"lookup" => Lookup( args[1] ),
	"assets" => Assets( args[1], args.Length > 2 ? args[2] : null, args.Length > 3 ? int.Parse( args[3] ) : 20 ),
	"graph" => Graph( NormalizeAssetArg( args[1] ) ),
	"raw" => Raw( NormalizeAssetArg( args[1] ) ),
	"tail" => Tail( NormalizeAssetArg( args[1] ), args.Length > 2 ? int.Parse( args[2] ) : 512 ),
	"anim" => AnimCommand( NormalizeAssetArg( args[1] ) ),
	"animsample" => AnimSampleCommand( NormalizeAssetArg( args[1] ), args.Length > 2 ? float.Parse( args[2] ) : 0f ),
	"animscan" => AnimScanCommand( args.Length > 1 ? args[1] : null, args.Length > 2 ? int.Parse( args[2] ) : 100 ),
	"skeleton" => SkeletonCommand( NormalizeAssetArg( args[1] ) ),
	"skelmesh" => SkeletalMeshCommand( NormalizeAssetArg( args[1] ) ),
	"skelscan" => SkeletalScanCommand( args.Length > 1 ? int.Parse( args[1] ) : 1000 ),
	"prophex" => PropHexCommand( NormalizeAssetArg( args[1] ), int.Parse( args[2] ), args[3] ),
	"phys" => PhysicsAssetCommand( NormalizeAssetArg( args[1] ) ),
	"batch" => BatchMaterials( args[1] ),
	"mesh" => Mesh( NormalizeAssetArg( args[1] ) ),
	"texture" => TextureCommand( NormalizeAssetArg( args[1] ) ),
	"material" => MaterialCommand( NormalizeAssetArg( args[1] ) ),
	"sound" => SoundCommand( NormalizeAssetArg( args[1] ) ),
	"cue" => CueCommand( NormalizeAssetArg( args[1] ) ),
	"map" => MapCommand( NormalizeAssetArg( args[1] ) ),
	"edges" => Edges(),
	_ => Unknown( command )
};

static int Unknown( string command )
{
	Console.Error.WriteLine( $"Unknown command {command}" );
	return 2;
}

static string ResolvePakPath( string relative ) => Path.Combine( GamePath, relative.Replace( '/', Path.DirectorySeparatorChar ) );

static string NormalizeAssetArg( string arg )
{
	var path = arg.Replace( '\\', '/' ).Trim();
	if ( path.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) ) return path;
	if ( path.StartsWith( "Game/", StringComparison.OrdinalIgnoreCase ) ) return "/" + path;
	if ( path.StartsWith( "Tower/Content/", StringComparison.OrdinalIgnoreCase ) ) return "/Game/" + path["Tower/Content/".Length..];
	return "/Game/" + path;
}

static string StripExtension( string package, bool map )
{
	if ( map && package.EndsWith( ".umap", StringComparison.OrdinalIgnoreCase ) ) return package[..^5];
	if ( !map && package.EndsWith( ".uasset", StringComparison.OrdinalIgnoreCase ) ) return package[..^7];
	return package;
}

static int BatchMaterials( string listPath )
{
	using var context = new HarnessContext( ResolvePakPath( MainPak ) );
	var paths = File.ReadAllLines( listPath ).Select( NormalizeAssetArg ).Select( p => StripExtension( p, false ) ).Where( p => !string.IsNullOrWhiteSpace( p ) ).Distinct( StringComparer.OrdinalIgnoreCase ).ToList();
	var sw = Stopwatch.StartNew();
	var ok = 0; var failed = 0; var noColor = 0; var notMaterial = 0;
	var errors = new List<string>();
	var uncolored = new List<string>();
	foreach ( var path in paths )
	{
		if ( context.LoadPackage( path ) is not { } pkg ) { notMaterial++; continue; }
		try
		{
			var desc = UeMaterial.Resolve( pkg, path, context );
			ok++;
			if ( desc.ColorTexture == null ) { noColor++; uncolored.Add( $"{path} -> {desc.BaseMaterialPackage} blend={desc.BlendMode}" ); }
		}
		catch ( Exception ex )
		{
			failed++;
			if ( errors.Count < 25 ) errors.Add( $"{path}: {ex.GetType().Name}: {ex.Message}" );
		}
	}
	Console.WriteLine( $"paths={paths.Count} ok={ok} failed={failed} noColor={noColor} notMaterialOrMissing={notMaterial} ms={sw.ElapsedMilliseconds}" );
	foreach ( var e in errors ) Console.WriteLine( $"  ERROR {e}" );
	foreach ( var u in uncolored.Take( 250 ) ) Console.WriteLine( $"  NOCOLOR {u}" );
	return failed > 0 ? 1 : 0;
}

static int SkeletonCommand( string package )
{
	using var main = new PakArchive( new FileStream( ResolvePakPath( MainPak ), FileMode.Open, FileAccess.Read, FileShare.Read ), MainPak );
	package = StripExtension( package, false );
	var (pkg, _) = LoadPackage( main, package );
	var skeleton = UeSkeleton.Parse( pkg );
	Console.WriteLine( $"skeleton={package} bones={skeleton.Bones.Count}" );
	for ( var i = 0; i < skeleton.Bones.Count; i++ )
	{
		var b = skeleton.Bones[i];
		Console.WriteLine( $"  [{i}] {b.Name} parent={b.Parent} t=({b.BindPose.Translation.X:F2},{b.BindPose.Translation.Y:F2},{b.BindPose.Translation.Z:F2}) q=({b.BindPose.Rotation.X:F3},{b.BindPose.Rotation.Y:F3},{b.BindPose.Rotation.Z:F3},{b.BindPose.Rotation.W:F3}) s=({b.BindPose.Scale.X:F2},{b.BindPose.Scale.Y:F2},{b.BindPose.Scale.Z:F2})" );
	}
	return 0;
}

static int PhysicsAssetCommand( string package )
{
	using var context = new HarnessContext( ResolvePakPath( MainPak ) );
	package = StripExtension( package, false );
	var pkg = context.LoadPackage( package );
	if ( pkg == null ) { Console.Error.WriteLine( $"missing {package}" ); return 1; }
	var asset = UePhysicsAsset.Parse( pkg );
	Console.WriteLine( $"phys={package} bodies={asset.Bodies.Count} constraints={asset.Constraints.Count}" );
	foreach ( var body in asset.Bodies )
	{
		var s = body.Shapes;
		Console.WriteLine( $"  body {body.BoneName} spheres={s.Spheres.Count} boxes={s.Boxes.Count} sphyls={s.Sphyls.Count} convexes={s.Convexes.Count}" );
	}
	foreach ( var c in asset.Constraints )
	{
		Console.WriteLine( $"  joint {c.JointName} {c.Bone1}->{c.Bone2} p1=({c.Pos1.X:0.##},{c.Pos1.Y:0.##},{c.Pos1.Z:0.##}) p2=({c.Pos2.X:0.##},{c.Pos2.Y:0.##},{c.Pos2.Z:0.##}) swing={c.Swing1Motion}/{c.Swing1LimitDegrees:0.#},{c.Swing2Motion}/{c.Swing2LimitDegrees:0.#} twist={c.TwistMotion}/{c.TwistLimitDegrees:0.#} disableCol={c.DisableCollision}" );
	}
	return 0;
}

static int PropHexCommand( string package, int exportIndex, string propertyName )
{
	using var main = new PakArchive( new FileStream( ResolvePakPath( MainPak ), FileMode.Open, FileAccess.Read, FileShare.Read ), MainPak );
	package = StripExtension( package, false );
	var (pkg, _) = LoadPackage( main, package );
	var export = pkg.Exports[exportIndex - 1];
	var props = pkg.GetProperties( export );
	var prop = props.Find( propertyName ) ?? throw new InvalidDataException( "missing property " + propertyName );
	Console.WriteLine( $"export[{exportIndex}]={export.ObjectName} class={export.ClassName} prop={prop.Name} type={prop.Type} struct={prop.StructName} size={prop.Size} kind={prop.Kind} rawLen={prop.Raw?.Length} structProps={prop.Struct?.Properties.Count}" );
	if ( prop.Raw != null ) Console.WriteLine( Convert.ToHexString( prop.Raw.AsSpan( 0, Math.Min( 512, prop.Raw.Length ) ) ) );
	if ( prop.Struct != null ) DumpStruct( prop.Struct, "  " );
	return 0;

	static void DumpStruct( UeStruct s, string indent )
	{
		foreach ( var p in s.Properties )
		{
			Console.WriteLine( $"{indent}{p.Name}:{p.Type}<{p.StructName}> kind={p.Kind} int={p.IntValue} float={p.FloatValue} str={p.StringValue} obj={p.ObjectRef} rawLen={p.Raw?.Length} structProps={p.Struct?.Properties.Count} elems={p.Elements?.Count}" );
			if ( p.Struct != null ) DumpStruct( p.Struct, indent + "  " );
		}
	}
}

static int SkeletalScanCommand( int limit )
{
	using var main = new PakArchive( new FileStream( ResolvePakPath( MainPak ), FileMode.Open, FileAccess.Read, FileShare.Read ), MainPak );
	var registryEntry = main.Find( "Tower/AssetRegistry.bin" ) ?? throw new InvalidDataException( "AssetRegistry.bin not in pak" );
	var assets = AssetRegistry.Read( main.Read( registryEntry ) )
		.Where( a => a.AssetClass.Equals( "SkeletalMesh", StringComparison.OrdinalIgnoreCase ) ).ToList();
	Console.WriteLine( $"skeletalMeshes={assets.Count} scanning={Math.Min( assets.Count, limit )}" );
	var failures = 0;
	var totalMs = 0L;
	foreach ( var asset in assets.Take( limit ) )
	{
		var sw = System.Diagnostics.Stopwatch.StartNew();
		try
		{
			var (pkg, _) = LoadPackage( main, asset.PackagePath );
			var mesh = UeSkeletalMesh.Parse( pkg );
			if ( mesh.NumVertices == 0 || mesh.Bones.Count == 0 ) throw new InvalidDataException( "empty mesh" );
		}
		catch ( Exception e )
		{
			failures++;
			if ( failures <= 20 ) Console.WriteLine( $"  FAIL {asset.PackagePath}: {e.Message}" );
		}
		totalMs += sw.ElapsedMilliseconds;
	}
	Console.WriteLine( $"failures={failures} totalMs={totalMs}" );
	return 0;
}

static int SkeletalMeshCommand( string package )
{
	using var main = new PakArchive( new FileStream( ResolvePakPath( MainPak ), FileMode.Open, FileAccess.Read, FileShare.Read ), MainPak );
	package = StripExtension( package, false );
	var (pkg, _) = LoadPackage( main, package );
	var mesh = UeSkeletalMesh.Parse( pkg );
	Console.WriteLine( $"skelmesh={package} skeleton={mesh.SkeletonPackage} physics={mesh.PhysicsAssetPackage} bones={mesh.Bones.Count} verts={mesh.NumVertices} uvs={mesh.NumUvChannels} sections={mesh.Sections.Count} lods={mesh.LodCount} extraInfluences={mesh.ExtraBoneInfluences} vcolors={mesh.HasVertexColors}" );
	Console.WriteLine( $"  bounds=({mesh.BoundsMin.X:F1},{mesh.BoundsMin.Y:F1},{mesh.BoundsMin.Z:F1})..({mesh.BoundsMax.X:F1},{mesh.BoundsMax.Y:F1},{mesh.BoundsMax.Z:F1})" );
	if ( mesh.Positions.Length > 0 )
	{
		var vmin = new UeVector3( float.MaxValue, float.MaxValue, float.MaxValue );
		var vmax = new UeVector3( float.MinValue, float.MinValue, float.MinValue );
		foreach ( var p in mesh.Positions )
		{
			vmin.X = MathF.Min( vmin.X, p.X ); vmin.Y = MathF.Min( vmin.Y, p.Y ); vmin.Z = MathF.Min( vmin.Z, p.Z );
			vmax.X = MathF.Max( vmax.X, p.X ); vmax.Y = MathF.Max( vmax.Y, p.Y ); vmax.Z = MathF.Max( vmax.Z, p.Z );
		}
		Console.WriteLine( $"  vertexBounds=({vmin.X:F1},{vmin.Y:F1},{vmin.Z:F1})..({vmax.X:F1},{vmax.Y:F1},{vmax.Z:F1})" );
	}
	Console.WriteLine( $"  materials=[{string.Join( ",", mesh.MaterialPackages.Select( m => m ?? "<none>" ) )}]" );
	for ( var i = 0; i < mesh.Bones.Count; i++ )
	{
		var b = mesh.Bones[i];
		Console.WriteLine( $"  bone[{i}] {b.Name} parent={b.Parent} t=({b.BindPose.Translation.X:F2},{b.BindPose.Translation.Y:F2},{b.BindPose.Translation.Z:F2})" );
	}
	for ( var i = 0; i < mesh.Sections.Count; i++ )
	{
		var s = mesh.Sections[i];
		var minIndex = s.Indices.Length > 0 ? s.Indices.Min() : -1;
		var maxIndex = s.Indices.Length > 0 ? s.Indices.Max() : -1;
		Console.WriteLine( $"  section[{i}] mat={s.MaterialIndex} tris={s.NumTriangles} baseVertex={s.BaseVertexIndex} verts={s.NumVertices} maxInf={s.MaxBoneInfluences} boneMap={s.BoneMap.Length} indices={s.Indices.Length} indexRange={minIndex}..{maxIndex} disabled={s.Disabled} map=[{string.Join( ",", s.BoneMap )}]" );
	}
	if ( mesh.NumVertices > 0 )
	{
		var p = mesh.Positions[0];
		Console.WriteLine( $"  v0 pos=({p.X:F2},{p.Y:F2},{p.Z:F2}) uv=({mesh.Uvs[0].X:F3},{mesh.Uvs[0].Y:F3}) weights={Convert.ToHexString( mesh.SkinWeightBytes.AsSpan( 0, Math.Min( 8, mesh.SkinWeightBytes.Length ) ) )}" );
		var arm = 0;
		for ( var i = 1; i < mesh.NumVertices; i++ )
			if ( MathF.Abs( mesh.Positions[i].X ) > MathF.Abs( mesh.Positions[arm].X ) ) arm = i;
		var sec = mesh.Sections.FirstOrDefault( s => arm >= s.BaseVertexIndex && arm < s.BaseVertexIndex + s.NumVertices );
		var stride = mesh.InfluencesPerVertex * 2;
		Console.WriteLine( $"  armVertex={arm} pos=({mesh.Positions[arm].X:F1},{mesh.Positions[arm].Y:F1},{mesh.Positions[arm].Z:F1}) section={(sec == null ? -1 : mesh.Sections.IndexOf( sec ))} weights={Convert.ToHexString( mesh.SkinWeightBytes.AsSpan( arm * stride, Math.Min( stride, mesh.SkinWeightBytes.Length - arm * stride ) ) )}" );
	}
	return 0;
}

static int AnimScanCommand( string? needle, int limit )
{
	using var main = new PakArchive( new FileStream( ResolvePakPath( MainPak ), FileMode.Open, FileAccess.Read, FileShare.Read ), MainPak );
	var registryEntry = main.Find( "Tower/AssetRegistry.bin" ) ?? throw new InvalidDataException( "AssetRegistry.bin not in pak" );
	var assets = AssetRegistry.Read( main.Read( registryEntry ) )
		.Where( a => a.AssetClass.Equals( "AnimSequence", StringComparison.OrdinalIgnoreCase )
			&& ( needle == null || a.PackagePath.Contains( needle, StringComparison.OrdinalIgnoreCase ) ) ).ToList();
	Console.WriteLine( $"animations={assets.Count} scanning={Math.Min( assets.Count, limit )}" );
	var formats = new Dictionary<string, int>();
	var failures = 0;
	foreach ( var asset in assets.Take( limit ) )
	{
		try
		{
			var (pkg, _) = LoadPackage( main, asset.PackagePath );
			var seq = UeAnimSequence.Parse( pkg );
			var key = $"{seq.KeyFormat}/{seq.TranslationFormat}/{seq.RotationFormat}/{seq.ScaleFormat}";
			formats[key] = formats.GetValueOrDefault( key ) + 1;
			if ( formats[key] <= 3 )
				Console.WriteLine( $"  {asset.PackagePath} key={seq.KeyFormat} t={seq.TranslationFormat} r={seq.RotationFormat} s={seq.ScaleFormat} frames={seq.NumFrames} tracks={seq.TrackToSkeletonMap.Length} scaleOff={seq.ScaleOffsets.Length} seg={seq.Segments.Length}" );
		}
		catch ( Exception e )
		{
			failures++;
			if ( failures <= 5 ) Console.WriteLine( $"  FAIL {asset.PackagePath}: {e.Message}" );
		}
	}
	foreach ( var kv in formats.OrderByDescending( kv => kv.Value ) ) Console.WriteLine( $"  {kv.Key}: {kv.Value}" );
	Console.WriteLine( $"failures={failures}" );
	return 0;
}

static int AnimSampleCommand( string package, float time )
{
	using var main = new PakArchive( new FileStream( ResolvePakPath( MainPak ), FileMode.Open, FileAccess.Read, FileShare.Read ), MainPak );
	package = StripExtension( package, false );
	var (pkg, _) = LoadPackage( main, package );
	var seq = UeAnimSequence.Parse( pkg );
	var locals = UeAnimationCodec.SampleLocals( seq, time );
	Console.WriteLine( $"sample={package} t={time:F2}/{seq.SequenceLength:F2} tracks={locals.Length} key={seq.KeyFormat} map={seq.TrackToSkeletonMap.Length}" );
	for ( var i = 0; i < Math.Min( locals.Length, 8 ); i++ )
	{
		var l = locals[i];
		var bone = i < seq.TrackToSkeletonMap.Length ? seq.TrackToSkeletonMap[i] : i;
		Console.WriteLine( $"  track[{i}] bone={bone} t=({l.Translation.X:F3},{l.Translation.Y:F3},{l.Translation.Z:F3}) q=({l.Rotation.X:F3},{l.Rotation.Y:F3},{l.Rotation.Z:F3},{l.Rotation.W:F3}) s=({l.Scale.X:F2},{l.Scale.Y:F2},{l.Scale.Z:F2})" );
	}
	return 0;
}

static int AnimCommand( string package )
{
	using var main = new PakArchive( new FileStream( ResolvePakPath( MainPak ), FileMode.Open, FileAccess.Read, FileShare.Read ), MainPak );
	package = StripExtension( package, false );
	var (pkg, _) = LoadPackage( main, package );
	var seq = UeAnimSequence.Parse( pkg );
	Console.WriteLine( $"anim={package} skeleton={seq.SkeletonPackage} seqLen={seq.SequenceLength:F3} numFrames={seq.NumFrames} compFrames={seq.CompressedNumFrames} key={seq.KeyFormat} trans={seq.TranslationFormat} rot={seq.RotationFormat} scale={seq.ScaleFormat}" );
	Console.WriteLine( $"  offsets={seq.CompressedTrackOffsets.Length} scaleOffsets={seq.ScaleOffsets.Length} strip={seq.ScaleStripSize} segments={seq.Segments.Length} trackMap={seq.TrackToSkeletonMap.Length} rawSize={seq.CompressedRawDataSize} bytes={seq.CompressedBytes.Length}" );
	Console.WriteLine( $"  firstOffsets=[{string.Join( ",", seq.CompressedTrackOffsets.Take( 16 ) )}] map=[{string.Join( ",", seq.TrackToSkeletonMap.Take( 16 ) )}]" );
	return 0;
}

static int Tail( string package, int length )
{
	using var main = new PakArchive( new FileStream( ResolvePakPath( MainPak ), FileMode.Open, FileAccess.Read, FileShare.Read ), MainPak );
	package = StripExtension( package, false );
	var (pkg, _) = LoadPackage( main, package );
	var props = pkg.GetProperties( pkg.Exports[0] );
	var data = pkg.ReadExportData( pkg.Exports[0] )!;
	var tagEnd = pkg.Exports[0].TagEnd;
	Console.WriteLine( $"package={package} size={data.Length} tagEnd={tagEnd} tail={data.Length - tagEnd}" );
	for ( var off = tagEnd; off < Math.Min( data.Length, tagEnd + length ); off += 32 )
	{
		var span = data.AsSpan( off, Math.Min( 32, data.Length - off ) );
		Console.WriteLine( $"{off - tagEnd:X4} {Convert.ToHexString( span )}  {new string( span.ToArray().Select( b => b >= 32 && b < 127 ? (char)b : '.' ).ToArray() )}" );
	}
	return 0;
}

static int Raw( string package )
{
	using var main = new PakArchive( new FileStream( ResolvePakPath( MainPak ), FileMode.Open, FileAccess.Read, FileShare.Read ), MainPak );
	package = StripExtension( package, false );
	var (pkg, _) = LoadPackage( main, package );
	Console.WriteLine( $"names={string.Join( "|", pkg.Names )}" );
	var props = pkg.GetProperties( pkg.Exports[0] );
	Console.WriteLine( $"export1 size={pkg.Exports[0].SerialSize} offset={pkg.Exports[0].SerialOffset} tagEnd={pkg.Exports[0].TagEnd} props={props.Properties.Count}" );
	var data = pkg.ReadExportData( pkg.Exports[0] )!;
	for ( var off = 0; off < Math.Min( data.Length, 512 ); off += 32 )
	{
		var span = data.AsSpan( off, Math.Min( 32, data.Length - off ) );
		Console.WriteLine( $"{off:X4} {Convert.ToHexString( span )}  {new string( span.ToArray().Select( b => b >= 32 && b < 127 ? (char)b : '.' ).ToArray() )}" );
	}
	return 0;
}

static int Graph( string package )
{
	using var main = new PakArchive( new FileStream( ResolvePakPath( MainPak ), FileMode.Open, FileAccess.Read, FileShare.Read ), MainPak );
	package = StripExtension( package, false );
	var (pkg, _) = LoadPackage( main, package );
	Console.WriteLine( $"graph={package} exports={pkg.Exports.Count} imports={pkg.Imports.Count}" );
	for ( var i = 0; i < pkg.Imports.Count; i++ )
	{
		var imp = pkg.Imports[i];
		if ( imp.PackagePath.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) || imp.ClassName.Equals( "Texture2D", StringComparison.OrdinalIgnoreCase ) )
			Console.WriteLine( $"  import[{i}] {imp.ObjectName} class={imp.ClassName} pkg={imp.PackagePath}" );
	}
	foreach ( var e in pkg.Exports )
	{
		var props = pkg.GetProperties( e );
		var names = string.Join( ", ", props.Properties.Select( p => $"{p.Name}:{p.Type}" + ( p.StructName != null ? $"<{p.StructName}>" : "" ) + ( p.Kind == UePropertyKind.ObjectRef ? $"={p.ObjectRef}" : p.Kind == UePropertyKind.Name ? $"={p.StringValue}" : p.Kind == UePropertyKind.Float ? $"={p.FloatValue}" : "" ) ) );
		Console.WriteLine( $"  [{e.Index}] {e.ObjectName} class={e.ClassName} outer={e.OuterIndex} props={names}" );
		foreach ( var p in props.Properties.Where( p => p.Kind is UePropertyKind.Struct or UePropertyKind.Array ) )
		{
			if ( p.Name is not ( "StaticParameters" or "BasePropertyOverrides" or "AggGeom" ) ) continue;
			Console.WriteLine( $"    {p.Name} struct={p.StructName} raw={p.Raw?.Length} nested={string.Join( ",", p.Struct?.Properties.Select( x => $"{x.Name}:{x.Type}<{x.InnerType}> count={x.Elements?.Count} raw={x.Raw?.Length}" ) ?? [] )}" );
			if ( p.Struct != null )
			{
				foreach ( var array in p.Struct.Properties.Where( x => x.Elements != null ) )
				{
					foreach ( var item in array.Elements!.Take( 6 ) )
					{
						var info = item.Struct?.Find( "ParameterInfo" )?.Struct;
						string Val( UeProperty x ) => x.Kind switch
						{
							UePropertyKind.Float => x.FloatValue.ToString( "F3" ),
							UePropertyKind.Int => x.IntValue.ToString(),
							UePropertyKind.Bool => x.BoolValue.ToString(),
							UePropertyKind.Name => x.StringValue ?? "",
							UePropertyKind.String => x.StringValue ?? "",
							UePropertyKind.Struct when x.Raw != null => $"raw[{x.Raw.Length}]={Convert.ToHexString( x.Raw.AsSpan( 0, Math.Min( 48, x.Raw.Length ) ) )}",
							UePropertyKind.Struct when x.Struct != null => "{" + string.Join( ",", x.Struct.Properties.Select( y => $"{y.Name}={Val( y )}" ) ) + "}",
							UePropertyKind.Array => $"{x.InnerType}[{x.Elements?.Count ?? x.Raw?.Length}]" + ( x.Elements is { Count: > 0 } es ? " " + string.Join( ",", es.Take( 4 ).Select( e => e.Kind == UePropertyKind.Struct && e.Struct != null ? "{" + string.Join( ",", e.Struct.Properties.Select( y => $"{y.Name}={Val( y )}" ) ) + "}" : e.Kind == UePropertyKind.Struct && e.Raw != null ? $"raw[{e.Raw.Length}]={Convert.ToHexString( e.Raw.AsSpan( 0, Math.Min( 48, e.Raw.Length ) ) )}" : Val( e ) ) ) : "" ),
							_ => x.Raw != null ? $"raw[{x.Raw.Length}]" : ""
						};
						Console.WriteLine( $"      item struct={item.StructName} info={string.Join( ",", info?.Properties.Select( x => $"{x.Name}={x.StringValue}" ) ?? [] )} nested={string.Join( ",", item.Struct?.Properties.Select( x => $"{x.Name}:{x.Type}={Val( x )}" ) ?? [] )} raw={item.Raw?.Length}" );
					}
				}
			}
		}
	}
	return 0;
}

static int Assets( string className, string? needle, int limit )
{
	using var main = new PakArchive( new FileStream( ResolvePakPath( MainPak ), FileMode.Open, FileAccess.Read, FileShare.Read ), MainPak );
	var registryEntry = main.Find( "Tower/AssetRegistry.bin" ) ?? throw new InvalidDataException( "AssetRegistry.bin not in pak" );
	var assets = AssetRegistry.Read( main.Read( registryEntry ) );
	var matches = assets.Where( a => a.AssetClass.Equals( className, StringComparison.OrdinalIgnoreCase )
		&& ( needle == null || a.PackagePath.Contains( needle, StringComparison.OrdinalIgnoreCase ) ) ).ToList();
	Console.WriteLine( $"class={className} needle={needle ?? "*"} matches={matches.Count}" );
	foreach ( var a in matches.Take( limit ) ) Console.WriteLine( $"  {a.PackagePath} tags={string.Join( "; ", a.Tags.Select( kv => $"{kv.Key}={kv.Value}" ) )}" );
	return 0;
}

static int Lookup( string needle )
{
	using var main = new PakArchive( new FileStream( ResolvePakPath( MainPak ), FileMode.Open, FileAccess.Read, FileShare.Read ), MainPak );
	var registryEntry = main.Find( "Tower/AssetRegistry.bin" ) ?? throw new InvalidDataException( "AssetRegistry.bin not in pak" );
	var assets = AssetRegistry.Read( main.Read( registryEntry ) );
	Console.WriteLine( $"classes: {string.Join( ", ", assets.GroupBy( a => a.AssetClass ).OrderByDescending( g => g.Count() ).Select( g => $"{g.Key}={g.Count()}" ) )}" );
	foreach ( var asset in assets.Where( a => a.PackagePath.Contains( needle, StringComparison.OrdinalIgnoreCase ) ) )
	{
		var relative = asset.PackagePath.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) ? asset.PackagePath["/Game/".Length..] : asset.PackagePath.TrimStart( '/' );
		var pakPath = "Tower/Content/" + relative + ".uasset";
		Console.WriteLine( $"{asset.PackagePath} class={asset.AssetClass} name={asset.AssetName} uasset={main.Find( pakPath ) != null} uexp={main.Find( pakPath[..^7] + ".uexp" ) != null}" );
		Console.WriteLine( $"  tags={string.Join( "; ", asset.Tags.Select( kv => $"{kv.Key}={kv.Value}" ) )}" );
	}
	return 0;
}

static int Catalog()
{
	var sw = Stopwatch.StartNew();
	using var main = new PakArchive( new FileStream( ResolvePakPath( MainPak ), FileMode.Open, FileAccess.Read, FileShare.Read ), MainPak );
	var indexMs = sw.ElapsedMilliseconds;
	Console.WriteLine( $"main pak entries={main.Count} mount={main.MountPoint} indexMs={indexMs}" );
	var registryEntry = main.Find( "Tower/AssetRegistry.bin" ) ?? throw new InvalidDataException( "AssetRegistry.bin not in pak" );
	var registryBytes = main.Read( registryEntry );
	var registryMs = sw.ElapsedMilliseconds;
	var assets = AssetRegistry.Read( registryBytes );
	Console.WriteLine( $"registry assets={assets.Count} read+parseMs={registryMs - indexMs}" );
	foreach ( var name in new[] { "StaticMesh", "Texture2D", "MaterialInstanceConstant", "Material", "SoundWave", "SoundCue", "World" } )
		Console.WriteLine( $"  {name}={assets.Count( a => a.AssetClass.Equals( name, StringComparison.OrdinalIgnoreCase ) )}" );
	Console.WriteLine( $"totalMs={sw.ElapsedMilliseconds}" );
	return 0;
}

static int Mesh( string package )
{
	using var main = new PakArchive( new FileStream( ResolvePakPath( MainPak ), FileMode.Open, FileAccess.Read, FileShare.Read ), MainPak );
	var isMap = package.EndsWith( ".umap", StringComparison.OrdinalIgnoreCase );
	package = StripExtension( package, isMap );
	var (pkg, _) = LoadPackage( main, package, isMap ? ".umap" : ".uasset" );
	var geometry = UeStaticMesh.Parse( pkg );
	var collision = UeCollision.Parse( pkg );
	Console.WriteLine( $"mesh={package} vertices={geometry.Positions.Length} indices={geometry.Indices.Length} triangles={geometry.Indices.Length / 3} sections={geometry.Sections.Count} uvChannels={geometry.NumUvChannels}" );
	Console.WriteLine( $"  collision spheres={collision.Spheres.Count} boxes={collision.Boxes.Count} sphyls={collision.Sphyls.Count} convexes={collision.Convexes.Count} convexVerts=[{string.Join( ",", collision.Convexes.Select( c => c.Vertices.Length ) )}]" );
	var size = geometry.BoundsMax - geometry.BoundsMin;
	const float k = 0.3937007874f;
	Console.WriteLine( $"boundsCm size=({size.X:F2},{size.Y:F2},{size.Z:F2}) boundsInches size=({size.X * k:F2},{size.Y * k:F2},{size.Z * k:F2})" );
	for ( var i = 0; i < geometry.Sections.Count; i++ )
	{
		var s = geometry.Sections[i];
		var slotMaterial = s.MaterialIndex >= 0 && s.MaterialIndex < geometry.MaterialPackages.Length ? geometry.MaterialPackages[s.MaterialIndex] : null;
		Console.WriteLine( $"  section[{i}] slot={s.MaterialIndex} material={slotMaterial ?? "<default>"} first={s.FirstIndex} tris={s.NumTriangles} collision={s.EnableCollision} shadow={s.CastShadow}" );
	}
	return 0;
}

static int TextureCommand( string package )
{
	using var main = new PakArchive( new FileStream( ResolvePakPath( MainPak ), FileMode.Open, FileAccess.Read, FileShare.Read ), MainPak );
	package = StripExtension( package, false );
	var (pkg, _) = LoadPackage( main, package );
	var texture = UeTexture.Parse( pkg );
	Console.WriteLine( $"texture={package} format={texture.PixelFormat} size={texture.Width}x{texture.Height} normal={texture.IsNormalMap} srgb={texture.Srgb} pixels={texture.Pixels.Length}" );
	var mid = texture.Pixels[( texture.Height / 2 ) * texture.Width + texture.Width / 2];
	Console.WriteLine( $"centerPixel=({mid.R},{mid.G},{mid.B},{mid.A}) firstPixel=({texture.Pixels[0].R},{texture.Pixels[0].G},{texture.Pixels[0].B},{texture.Pixels[0].A})" );
	return 0;
}

static int MaterialCommand( string package )
{
	using var context = new HarnessContext( ResolvePakPath( MainPak ) );
	package = StripExtension( package, false );
	var pkg = context.LoadPackage( package ) ?? throw new FileNotFoundException( package );
	var d = UeMaterial.Resolve( pkg, package, context );
	Console.WriteLine( $"material={package} parent={d.ParentPackage ?? "<none>"} base={d.BaseMaterialPackage} blend={d.BlendMode} shading={d.ShadingModel}" );
	Console.WriteLine( $"textures color={d.ColorTexture ?? "<none>"} normal={d.NormalTexture ?? "<none>"} emissive={d.EmissiveTexture ?? "<none>"} opacity={d.OpacityTexture ?? "<none>"}" );
	Console.WriteLine( $"flags colorMap={d.UseColorMap} normalMap={d.UseNormalMap} emissiveMap={d.UseEmissiveMap} opacityMap={d.UseOpacityMap} alphaTest={d.UseAlphaTest} translucent={d.UseTranslucent} additive={d.UseAdditiveBlend} unlit={d.UseUnlit} twoSided={d.UseTwoSided}" );
	Console.WriteLine( $"tint=({d.ColorTint.X:F3},{d.ColorTint.Y:F3},{d.ColorTint.Z:F3},{d.ColorTint.W:F3}) emissive=({d.EmissiveColor.X:F3},{d.EmissiveColor.Y:F3},{d.EmissiveColor.Z:F3}) emissiveScale={d.EmissiveScale:F3} rough={d.Roughness:F3} metal={d.Metallic:F3} cutoff={d.Cutoff:F3}" );
	foreach ( var kv in d.TextureOverrides.OrderBy( k => k.Key ) ) Console.WriteLine( $"  texOverride {kv.Key} = {kv.Value ?? "<null>"}" );
	foreach ( var kv in d.VectorOverrides.OrderBy( k => k.Key ) ) Console.WriteLine( $"  vecOverride {kv.Key} = ({kv.Value.X:F3},{kv.Value.Y:F3},{kv.Value.Z:F3},{kv.Value.W:F3})" );
	foreach ( var kv in d.ScalarOverrides.OrderBy( k => k.Key ) ) Console.WriteLine( $"  scalarOverride {kv.Key} = {kv.Value:F3}" );
	return 0;
}

static int SoundCommand( string package )
{
	using var main = new PakArchive( new FileStream( ResolvePakPath( MainPak ), FileMode.Open, FileAccess.Read, FileShare.Read ), MainPak );
	package = StripExtension( package, false );
	var (pkg, _) = LoadPackage( main, package );
	var wave = UeSound.ParseWave( pkg );
	var oggOffset = pkg.Uexp.AsSpan().IndexOf( "OggS"u8 );
	Console.WriteLine( $"sound={package} format={wave.Format} payload={wave.Data.Length} oggSAt={oggOffset} loop={wave.Loop} channels={wave.Channels} rate={wave.SampleRate} duration={wave.Duration:F6}" );
	Console.WriteLine( $"payloadHead={Convert.ToHexString( wave.Data.AsSpan( 0, Math.Min( 16, wave.Data.Length ) ) )}" );
	return 0;
}

static int CueCommand( string package )
{
	using var main = new PakArchive( new FileStream( ResolvePakPath( MainPak ), FileMode.Open, FileAccess.Read, FileShare.Read ), MainPak );
	package = StripExtension( package, false );
	var (pkg, _) = LoadPackage( main, package );
	var cue = UeSound.ParseCue( pkg );
	Console.WriteLine( $"cue={package} waves=[{string.Join( ", ", cue.WavePackages )}] random={cue.UseRandom} pitch={cue.Pitch:F3} volume={cue.Volume:F3}" );
	return 0;
}

static int MapCommand( string package )
{
	using var context = new HarnessContext( ResolvePakPath( MainPak ) );
	const bool map = true;
	package = StripExtension( package, map );
	var pkg = context.LoadPackage( package ) ?? throw new FileNotFoundException( package );
	var sw = Stopwatch.StartNew();
	var scene = UeWorld.Parse( pkg, context );
	Console.WriteLine( $"map={package} meshes={scene.Meshes.Count} lights={scene.Lights.Count} spawns={scene.Spawns.Count} renderableComponents={scene.RenderableComponents} skipped={scene.SkippedComponents} packages={scene.LoadedPackages.Count} ms={sw.ElapsedMilliseconds}" );
	var actorCount = pkg.Exports.Count( e => e.ClassName.Equals( "StaticMeshActor", StringComparison.OrdinalIgnoreCase ) );
	var compCount = pkg.Exports.Count( e => e.ClassName.Equals( "StaticMeshComponent", StringComparison.OrdinalIgnoreCase ) );
	Console.WriteLine( $"rootExports staticMeshActors={actorCount} staticMeshComponents={compCount} allExports={pkg.Exports.Count}" );
	foreach ( var l in scene.Lights.Take( 5 ) ) Console.WriteLine( $"  light {l.Kind} intensity={l.Intensity:F2} radius={l.AttenuationRadius:F1} color=({l.Color.R},{l.Color.G},{l.Color.B})" );
	foreach ( var s in scene.Spawns.Take( 3 ) ) Console.WriteLine( $"  spawn loc=({s.Transform.M30:F1},{s.Transform.M31:F1},{s.Transform.M32:F1})" );
	return 0;
}

static int Edges()
{
	var ok = true;
	try
	{
		UeTexture.DecodeMip( new byte[3], 4, 4, "PF_DXT1", "truncated-test" );
		Console.WriteLine( "texture truncated: FAIL (did not throw)" );
		ok = false;
	}
	catch ( InvalidDataException )
	{
		Console.WriteLine( "texture truncated: PASS (InvalidDataException)" );
	}
	try
	{
		var random = new byte[512];
		new Random( 42 ).NextBytes( random );
		using var ms = new MemoryStream( random );
		_ = new PakArchive( ms, "random" );
		Console.WriteLine( "malformed pak: FAIL (did not throw)" );
		ok = false;
	}
	catch ( InvalidDataException )
	{
		Console.WriteLine( "malformed pak: PASS (InvalidDataException)" );
	}
	using ( var context = new HarnessContext( ResolvePakPath( MainPak ) ) )
	{
		var missing = context.LoadPackage( "/Game/Models/DoesNotExist" );
		Console.WriteLine( missing == null ? "missing package: PASS (null)" : "missing package: FAIL (loaded)" );
		if ( missing != null ) ok = false;
	}
	return ok ? 0 : 1;
}

static (Ue4Package Package, byte[] Uexp) LoadPackage( PakArchive pak, string package, string extension = ".uasset" )
{
	var relative = package.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase )
		? "Tower/Content/" + package["/Game/".Length..]
		: package;
	var assetPath = relative + extension;
	var uassetEntry = pak.Find( assetPath ) ?? throw new FileNotFoundException( $"Missing pak entry {assetPath}" );
	var uasset = pak.Read( uassetEntry );
	var uexpEntry = pak.Find( relative + ".uexp" );
	var uexp = uexpEntry != null ? pak.Read( uexpEntry ) : [];
	return (new Ue4Package( uasset, uexp, package, new HarnessBulkSource( pak, relative ) ), uexp);
}

sealed class HarnessContext : IUe4MaterialContext, IUe4WorldContext, IDisposable
{
	readonly PakArchive _pak;
	readonly Dictionary<string, AssetRecord> _assets;
	readonly Dictionary<string, Ue4Package?> _packages = new( StringComparer.OrdinalIgnoreCase );

	public HarnessContext( string pakPath )
	{
		_pak = new PakArchive( new FileStream( pakPath, FileMode.Open, FileAccess.Read, FileShare.Read ), pakPath );
		var registryEntry = _pak.Find( "Tower/AssetRegistry.bin" ) ?? throw new InvalidDataException( "AssetRegistry.bin missing" );
		_assets = new Dictionary<string, AssetRecord>( StringComparer.OrdinalIgnoreCase );
		foreach ( var asset in AssetRegistry.Read( _pak.Read( registryEntry ) ) ) _assets[asset.PackagePath] = asset;
	}

	public bool TryGetAsset( string packagePath, out AssetRecord record ) => _assets.TryGetValue( packagePath, out record! );

	public Ue4Package? LoadPackage( string packagePath )
	{
		if ( _packages.TryGetValue( packagePath, out var cached ) ) return cached;
		var extension = _assets.TryGetValue( packagePath, out var asset ) && asset.AssetClass.Equals( "World", StringComparison.OrdinalIgnoreCase ) ? ".umap" : ".uasset";
		var relative = packagePath.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) ? "Tower/Content/" + packagePath["/Game/".Length..] : packagePath;
		var assetEntry = _pak.Find( relative + extension ) ?? _pak.Find( relative + ( extension == ".umap" ? ".uasset" : ".umap" ) );
		if ( assetEntry == null ) { _packages[packagePath] = null; return null; }
		var basePath = relative;
		var uasset = _pak.Read( assetEntry );
		var uexpEntry = _pak.Find( basePath + ".uexp" );
		var uexp = uexpEntry != null ? _pak.Read( uexpEntry ) : [];
		var package = new Ue4Package( uasset, uexp, packagePath, new HarnessBulkSource( _pak, basePath ) );
		_packages[packagePath] = package;
		return package;
	}

	public void Dispose() => _pak.Dispose();
}

sealed class HarnessBulkSource( PakArchive pak, string basePath ) : IUe4BulkSource
{
	public byte[] ReadBulk( string package, long offset, int length )
	{
		var entry = pak.Find( basePath + ".ubulk" ) ?? throw new FileNotFoundException( $"Missing bulk {basePath}.ubulk" );
		return pak.ReadRange( entry, offset, length );
	}
}
