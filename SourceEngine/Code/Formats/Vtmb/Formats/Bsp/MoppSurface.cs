using System;
using System.Buffers.Binary;

namespace Source1.Vtmb;

/// <summary>
/// An IVP compact surface signed <c>IVPM</c>, which Bloodlines' VBSP writes for displacement collision. Instead of a
/// ledge tree it holds a flat array of ledges followed by their points. Ledges with volume are convexes; flat ledges
/// are triangle soup, each triangle carrying its material index (resolved through the keydata <c>materialtable</c>).
/// Positions are converted from IVP meters to Source inches, as <see cref="PhyFile"/> does.
/// </summary>
internal sealed class MoppSurface
{
	internal const int Signature = 0x4D505649; // IVPM
	private const int HeaderSize = 48;

	public List<Vector3[]> Convexes { get; } = [];
	public List<Vector3> Triangles { get; } = [];
	public List<byte> TriangleMaterials { get; } = [];

	private readonly byte[] data;
	private readonly string sourceName;

	/// <summary>Whether the compact surface at the start of <paramref name="compact"/> is a MOPP surface.</summary>
	public static bool Is( ReadOnlySpan<byte> compact ) =>
		compact.Length >= HeaderSize && BinaryPrimitives.ReadInt32LittleEndian( compact[44..] ) == Signature;

	public MoppSurface( ReadOnlySpan<byte> compact, string sourceName )
	{
		this.sourceName = sourceName;
		data = compact.ToArray();
		if ( !Is( data ) )
			throw Error( "is not a MOPP compact surface." );
		var compactSize = (uint)Int( 28 ) >> 8;
		if ( compactSize != data.Length )
			throw Error( "has an inconsistent compact surface size." );
		var first = Range( Int( 36 ), 16 );
		ReadLedges( first );
		if ( Convexes.Count == 0 && Triangles.Count == 0 )
			throw Error( "has no ledges." );
	}

	private void ReadLedges( int first )
	{
		long trianglesRead = 0;
		var pointStart = data.Length;
		for ( var ledge = first; ledge < pointStart; )
		{
			var triangleCount = UShort( ledge + 12 );
			var flags = (uint)Int( ledge + 8 );
			var ledgeSize = (long)(flags >> 8) * 16;
			if ( triangleCount > short.MaxValue || ledgeSize < 16L + triangleCount * 16 )
				throw Error( "has an invalid ledge triangle count or size." );
			Range( ledge, ledgeSize );
			trianglesRead += triangleCount;
			if ( trianglesRead > (data.Length - HeaderSize) / 16 )
				throw Error( "has overlapping or excessive ledge triangle data." );
			var pointBase = Range( (long)ledge + Int( ledge ), 16 );
			pointStart = Math.Min( pointStart, pointBase );

			var points = new List<Vector3>();
			var indices = new Dictionary<ushort, int>();
			var corners = new int[triangleCount * 3];
			for ( var triangle = 0; triangle < triangleCount; triangle++ )
			{
				var start = ledge + 16 + triangle * 16;
				for ( var edge = 0; edge < 3; edge++ )
				{
					var vertex = UShort( start + 4 + edge * 4 );
					if ( !indices.TryGetValue( vertex, out var index ) )
					{
						indices.Add( vertex, index = points.Count );
						points.Add( Position( Range( (long)pointBase + vertex * 16L, 16 ) ) );
					}
					corners[triangle * 3 + edge] = index;
				}
			}

			if ( HasVolume( points ) )
				Convexes.Add( points.ToArray() );
			else
			{
				for ( var triangle = 0; triangle < triangleCount; triangle++ )
				{
					for ( var edge = 0; edge < 3; edge++ )
						Triangles.Add( points[corners[triangle * 3 + edge]] );
					TriangleMaterials.Add( (byte)(((uint)Int( ledge + 16 + triangle * 16 ) >> 24) & 0x7F) );
				}
			}
			ledge = Range( (long)ledge + ledgeSize, 0 );
		}
	}

	private static bool HasVolume( List<Vector3> points )
	{
		if ( points.Count < 4 )
			return false;
		var origin = points[0];
		var longest = Vector3.Zero;
		foreach ( var point in points )
			if ( (point - origin).LengthSquared > longest.LengthSquared ) longest = point - origin;
		var normal = Vector3.Zero;
		foreach ( var point in points )
		{
			var cross = Vector3.Cross( longest, point - origin );
			if ( cross.LengthSquared > normal.LengthSquared ) normal = cross;
		}
		var volume = 0.0f;
		foreach ( var point in points )
			volume = Math.Max( volume, Math.Abs( Vector3.Dot( normal, point - origin ) ) );
		return float.IsFinite( volume ) && volume > 1e-10f;
	}

	private InvalidDataException Error( string message ) => new( $"{sourceName}: MOPP surface {message}" );

	private int Range( long offset, long size )
	{
		if ( size < 0 || offset < HeaderSize || offset > data.Length || size > data.Length - offset )
			throw Error( $"data range {offset}+{size} lies outside the surface ({HeaderSize}..{data.Length})." );
		return (int)offset;
	}

	private int Int( int offset ) => BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( offset < HeaderSize ? offset : Range( offset, 4 ), 4 ) );
	private ushort UShort( int offset ) => BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( Range( offset, 2 ), 2 ) );

	private Vector3 Position( int offset )
	{
		var x = Float( offset );
		var y = Float( offset + 4 );
		var z = Float( offset + 8 );
		// IVP stores meters with Y down and Z along Source Y.
		var result = new Vector3( x, z, -y ) / 0.0254f;
		if ( !float.IsFinite( result.x ) || !float.IsFinite( result.y ) || !float.IsFinite( result.z ) )
			throw Error( "has a position that overflows Source units." );
		return result;
	}

	private float Float( int offset )
	{
		var value = BitConverter.Int32BitsToSingle( Int( offset ) );
		if ( !float.IsFinite( value ) )
			throw Error( $"has a non-finite float at {offset}." );
		return value;
	}
}
