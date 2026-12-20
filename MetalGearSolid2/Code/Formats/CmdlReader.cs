using System;
using System.Collections.Generic;

namespace Mgs2Tanker.Formats;

using System.Numerics; // inside the namespace so it beats s&box's global Vector3

/// <param name="Hidden">A helper group with no mesh in the .kms: neither drawn nor solid.</param>
/// <param name="Object">The .kms object (bone) the group belongs to, as the .cmdl records it; -1 when unknown.</param>
/// <param name="Mesh">Which of that object's meshes it is (its texture slot); -1 when unknown.</param>
public sealed record CmdlSubmesh( int IndexStart, int IndexCount, string? TextureName, bool Hidden = false, int Object = -1, int Mesh = -1 );

public sealed record CmdlMesh(
	Vector3[] Positions, Vector3[] Normals, Vector2[] Uvs, int[] Indices,
	CmdlSubmesh[] Submeshes, Vector3 BoundsMin, Vector3 BoundsMax );

/// <summary>Reads MGS2 Master Collection static .cmdl models (MGS2 space). Layout: docs/formats/cmdl.md.</summary>
public static class CmdlReader
{
	const int ChunkBase = 0x0C;
	const int GroupSize = 67;

	public static CmdlMesh Read( ReadOnlySpan<byte> data )
	{
		if ( data.Length < 0x10 || data[0] != 'M' || data[1] != 'O' || data[2] != 'D' || data[3] != 'L' )
			throw new FormatException( "cmdl: bad magic or header too short" );

		var c = new BinaryCursor( data, "cmdl" );
		c.Seek( 0x0C );
		int chunkCount = c.I32();
		if ( chunkCount is < 1 or > 16 ) throw new FormatException( $"cmdl: bad chunk count {chunkCount}" );

		int posOff = -1, posSize = 0, nrmOff = -1, texOff = -1, last = 0;
		for ( int i = 0; i < chunkCount; i++ )
		{
			c.Seek( 0x10 + i * 0x20 );
			var cc = c.Bytes( 4 );
			string fourcc = new string( new[] { (char)cc[3], (char)cc[2], (char)cc[1], (char)cc[0] } );
			c.Seek( 0x10 + i * 0x20 + 8 );
			int off = ChunkBase + c.I32();
			c.U32();
			int size = c.I32();
			c.Slice( off, size ); // bounds check
			last = Math.Max( last, off + size );
			switch ( fourcc )
			{
				case "POS0": posOff = off; posSize = size; break;
				case "NRM0": nrmOff = off; break;
				case "TEX0": texOff = off; break;
			}
		}
		if ( posOff < 0 || posSize % 16 != 0 ) throw new FormatException( "cmdl: missing or malformed POS0" );

		int n = posSize / 16;
		var pos = new Vector3[n];
		var nrm = new Vector3[n];
		var uv = new Vector2[n];

		c.Seek( posOff );
		for ( int i = 0; i < n; i++ ) { pos[i] = new Vector3( c.F32(), c.F32(), c.F32() ); c.F32(); }

		if ( nrmOff >= 0 )
		{
			c.Seek( nrmOff );
			for ( int i = 0; i < n; i++ ) nrm[i] = UnpackNormal( c.U32() );
		}

		if ( texOff >= 0 )
		{
			c.Seek( texOff );
			for ( int i = 0; i < n; i++ ) uv[i] = new Vector2( (float)BitConverter.UInt16BitsToHalf( c.U16() ), (float)BitConverter.UInt16BitsToHalf( c.U16() ) );
		}

		c.BigEndian = true;
		c.Seek( last );
		int indexCount = c.I32();
		if ( indexCount < 0 || indexCount % 3 != 0 || (long)indexCount * 4 > c.Length ) throw new FormatException( $"cmdl: bad index count {indexCount}" );
		var idx = new int[indexCount];
		for ( int i = 0; i < indexCount; i++ )
		{
			idx[i] = c.I32();
			if ( (uint)idx[i] >= (uint)n ) throw new FormatException( $"cmdl: index {idx[i]} out of range ({n} vertices)" );
		}

		c.U32();
		int groupCount = c.I32();
		if ( groupCount < 0 || (long)groupCount * GroupSize > c.Length ) throw new FormatException( $"cmdl: bad group count {groupCount}" );
		var groups = new List<CmdlSubmesh>( groupCount );
		var min = new Vector3( float.MaxValue ); var max = new Vector3( float.MinValue );
		for ( int g = 0; g < groupCount; g++ )
		{
			int start = c.Position;
			var gmin = new Vector3( c.F32(), c.F32(), c.F32() );
			var gmax = new Vector3( c.F32(), c.F32(), c.F32() );
			min = Vector3.Min( min, gmin ); max = Vector3.Max( max, gmax );
			c.Seek( start + 35 );
			int i0 = c.I32(), ic = c.I32();
			if ( i0 < 0 || ic < 0 || (long)i0 + ic > indexCount ) throw new FormatException( $"cmdl: group {g} index range out of bounds" );
			c.Seek( start + 59 );
			int obj = c.I32(), sub = c.I32();
			groups.Add( new CmdlSubmesh( i0, ic, null, Object: obj, Mesh: sub ) );
			c.Seek( start + GroupSize );
		}
		if ( groupCount == 0 ) { groups.Add( new CmdlSubmesh( 0, indexCount, null ) ); }
		if ( groupCount == 0 || n == 0 ) { min = Vector3.Zero; max = Vector3.Zero; foreach ( var p in pos ) { min = Vector3.Min( min, p ); max = Vector3.Max( max, p ); } }

		return new CmdlMesh( pos, nrm, uv, idx, groups.ToArray(), min, max );
	}

	static int SignExtend( uint v, int bits ) => (int)(v << (32 - bits)) >> (32 - bits);

	public static Vector3 UnpackNormal( uint v ) => new(
		SignExtend( v & 0x7FF, 11 ) / 1023f,
		SignExtend( (v >> 11) & 0x7FF, 11 ) / 1023f,
		SignExtend( v >> 22, 10 ) / 511f );
}
