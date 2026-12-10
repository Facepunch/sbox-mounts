using System;
using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Source1.Vtmb;

/// <summary>
/// One collision solid of a brush model, with the BSP contents VBSP compiled it from. Displacements compile to MOPP
/// solids of flat ledges, returned as <see cref="Triangles"/> whose materials name surfaces through the
/// keydata <c>materialtable</c>.
/// </summary>
internal sealed record BspCollisionSolid( int Contents, string SurfaceProperty, IReadOnlyList<Vector3[]> Convexes,
	IReadOnlyList<Vector3> Triangles, IReadOnlyList<string> TriangleSurfaces, BspFluid? Fluid );

internal readonly record struct BspFluid( float Height, float Density, float Damping, Vector3 Current );

internal partial class BspFile
{
	private Dictionary<int, (int Data, int DataSize, int KeyData, int KeyDataSize, int SolidCount)> physicsModels;

	/// <summary>
	/// The PHYSCOLLIDE solids (lump 29) of brush model <paramref name="model"/>. Each <c>dphysmodel_t</c> holds
	/// IVP compact surfaces in the same layout as a <c>.phy</c> and a KeyValues tail that names each solid's
	/// contents. Fluid solids carry their separate buoyancy settings.
	/// </summary>
	public List<BspCollisionSolid> ReadCollision( int model, string sourceName )
	{
		physicsModels ??= IndexPhysicsModels();
		var result = new List<BspCollisionSolid>();
		if ( !physicsModels.TryGetValue( model, out var entry ) )
			return result;

		var keyText = Encoding.Latin1.GetString( PhysCollideData, entry.KeyData, entry.KeyDataSize ).TrimEnd( '\0' );
		var contents = new Dictionary<int, int>();
		var surfaces = new Dictionary<int, string>();
		var fluids = new Dictionary<int, BspFluid?>();
		var materials = new Dictionary<int, string>();
		foreach ( var block in VmtFile.ParseKeyValues( keyText, sourceName, _ => { } ) )
		{
			if ( block.IsBlock && block.Name.Equals( "materialtable", StringComparison.OrdinalIgnoreCase ) )
			{
				foreach ( var (name, number) in block.Values )
					if ( int.TryParse( number, NumberStyles.Integer, CultureInfo.InvariantCulture, out var material ) )
						materials[material] = name.ToLowerInvariant();
				continue;
			}
			if ( !block.IsBlock || !block.Values.TryGetValue( "index", out var indexText )
				|| !int.TryParse( indexText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index ) )
				continue;
			if ( block.Name.Equals( "fluid", StringComparison.OrdinalIgnoreCase ) )
			{
				fluids[index] = null;
				try
				{
					var settings = new VmtParameters( block.Values, sourceName );
					var plane = settings.String( "surfaceplane", "" ).Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
					if ( plane.Length != 4 || settings.Vector( "surfaceplane", Vector3.Zero ).DistanceSquared( Vector3.Up ) > 0.000001f )
						throw new InvalidDataException( "expected a horizontal fluid surface plane" );
					if ( !float.TryParse( plane[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var height ) || !float.IsFinite( height ) )
						throw new InvalidDataException( "expected a finite fluid height" );
					fluids[index] = new BspFluid( height, Math.Max( 0, settings.Float( "density", 1000 ) ),
						Math.Clamp( settings.Float( "damping", 0.1f ), 0, 1 ), settings.Vector( "currentvelocity", Vector3.Zero ) );
				}
				catch ( InvalidDataException e )
				{
					Log.Warning( $"{sourceName}: fluid solid {index} of model {model} was not imported: {e.Message}" );
				}
			}
			if ( block.Values.TryGetValue( "contents", out var value ) && int.TryParse( value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var flags ) )
				contents[index] = flags;
			if ( block.Values.TryGetValue( "surfaceprop", out var surface ) && !string.IsNullOrWhiteSpace( surface ) )
				surfaces[index] = surface.ToLowerInvariant();
		}

		var position = entry.Data;
		var end = entry.Data + entry.DataSize;
		for ( var solid = 0; solid < entry.SolidCount; solid++ )
		{
			ValidateRange( position, 4, end, "Physics solid size" );
			var size = BinaryPrimitives.ReadInt32LittleEndian( PhysCollideData.AsSpan( position ) );
			ValidateRange( position + 4, size, end, "Physics solid data" );
			var isFluid = fluids.TryGetValue( solid, out var fluid );
			if ( !isFluid || fluid.HasValue )
			{
				try
				{
					var parsed = ReadCompactSolid( PhysCollideData.AsSpan( position, size + 4 ), $"{sourceName} model {model} solid {solid}" );
					var surface = surfaces.GetValueOrDefault( solid, isFluid ? "water" : "default" );
					result.Add( new BspCollisionSolid( contents.GetValueOrDefault( solid, BspContents.Solid ), surface, parsed.Convexes, parsed.Triangles,
						parsed.TriangleMaterials.Select( material => materials.GetValueOrDefault( material, surface ) ).ToArray(), fluid ) );
				}
				catch ( Exception e ) when ( e is InvalidDataException or NotSupportedException )
				{
					// Zero-thickness brushes compile to solids with no volume; they collide with nothing in Bloodlines either.
					Log.Trace( $"{sourceName}: collision solid {solid} of model {model} was not imported: {e.Message}" );
				}
			}
			position += 4 + size;
		}

		return result;
	}

	private Dictionary<int, (int, int, int, int, int)> IndexPhysicsModels()
	{
		var models = new Dictionary<int, (int, int, int, int, int)>();
		var position = 0;
		while ( position + 16 <= PhysCollideData.Length )
		{
			var span = PhysCollideData.AsSpan( position );
			var model = BinaryPrimitives.ReadInt32LittleEndian( span );
			var dataSize = BinaryPrimitives.ReadInt32LittleEndian( span[4..] );
			var keySize = BinaryPrimitives.ReadInt32LittleEndian( span[8..] );
			var solidCount = BinaryPrimitives.ReadInt32LittleEndian( span[12..] );
			position += 16;
			if ( model == -1 )
				break;
			ValidateRange( position, dataSize, PhysCollideData.Length, "Physics model data" );
			ValidateRange( position + dataSize, keySize, PhysCollideData.Length, "Physics model keydata" );
			if ( solidCount < 0 || solidCount > dataSize / 4 )
				throw new InvalidDataException( "Invalid BSP physics solid count." );
			models[model] = (position, dataSize, position + dataSize, keySize, solidCount);
			position += dataSize + keySize;
		}
		return models;
	}

	/// <summary>
	/// Parses one <c>{int size; compact surface}</c> solid. Ordinary compact surfaces go through the PHY reader as a
	/// one-solid file; Bloodlines' MOPP surfaces (displacements) through <see cref="MoppSurface"/>.
	/// </summary>
	private static (IReadOnlyList<Vector3[]> Convexes, IReadOnlyList<Vector3> Triangles, IReadOnlyList<byte> TriangleMaterials) ReadCompactSolid(
		ReadOnlySpan<byte> solid, string sourceName )
	{
		if ( MoppSurface.Is( solid[4..] ) )
		{
			var mopp = new MoppSurface( solid[4..], sourceName );
			return (mopp.Convexes, mopp.Triangles, mopp.TriangleMaterials);
		}

		var text = Encoding.ASCII.GetBytes( "solid {\n\"index\" \"0\"\n\"name\" \"world\"\n}\n\0" );
		var file = new byte[16 + solid.Length + text.Length];
		BinaryPrimitives.WriteInt32LittleEndian( file, 16 );
		BinaryPrimitives.WriteInt32LittleEndian( file.AsSpan( 8 ), 1 );
		solid.CopyTo( file.AsSpan( 16 ) );
		text.CopyTo( file.AsSpan( 16 + solid.Length ) );
		using var stream = new MemoryStream( file, writable: false );
		return (new PhyFile( stream, sourceName, 0 ).Solids[0].Convexes, [], []);
	}
}
