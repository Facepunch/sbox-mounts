using System;
using System.Collections.Generic;
using System.IO;
using TheSims4.Dbpf;

namespace TheSims4.Resources;

public readonly record struct SimVector3( float X, float Y, float Z )
{
	public static readonly SimVector3 Zero = new( 0, 0, 0 );
	public static SimVector3 operator +( SimVector3 a, SimVector3 b ) => new( a.X + b.X, a.Y + b.Y, a.Z + b.Z );
	public static SimVector3 operator -( SimVector3 a, SimVector3 b ) => new( a.X - b.X, a.Y - b.Y, a.Z - b.Z );
	public static SimVector3 operator *( SimVector3 a, float s ) => new( a.X * s, a.Y * s, a.Z * s );
	public float Length => MathF.Sqrt( X * X + Y * Y + Z * Z );
	public SimVector3 Normalized()
	{
		float len = Length;
		return len <= 0f ? Zero : this * ( 1f / len );
	}
	public static SimVector3 Min( SimVector3 a, SimVector3 b ) => new( MathF.Min( a.X, b.X ), MathF.Min( a.Y, b.Y ), MathF.Min( a.Z, b.Z ) );
	public static SimVector3 Max( SimVector3 a, SimVector3 b ) => new( MathF.Max( a.X, b.X ), MathF.Max( a.Y, b.Y ), MathF.Max( a.Z, b.Z ) );
	public override string ToString() => $"({X:0.###},{Y:0.###},{Z:0.###})";
}

public readonly record struct SimBounds( SimVector3 Min, SimVector3 Max )
{
	public static SimBounds FromReader( BinaryReader r ) => new( ReadVec( r ), ReadVec( r ) );
	static SimVector3 ReadVec( BinaryReader r ) => new( r.ReadSingle(), r.ReadSingle(), r.ReadSingle() );
	public SimVector3 Size => Max - Min;
}

public sealed class ModlLod
{
	public required ushort Id { get; init; }
	public required bool IsSunShadow { get; init; }
	public required uint BlockRef { get; init; }
}

/// <summary>MODL (type 0x01661233): tag, u32 version, i32 cLods, bounds, optional v>=0x102 extras,
/// then LOD records (u32 blockRef, u32 flags, u16 id, u16 isSunShadow, f32 minZ, f32 maxZ).
/// LOD ids: 0=High, 1=Medium, 2=Low (model/__init__.py LOD_ID; shadow variants share low ids, flagged by isSunShadow).</summary>
public sealed class ModlInfo
{
	public required SimBounds Bounds { get; init; }
	public required List<ModlLod> Lods { get; init; }

	public static ModlInfo Parse( RcolContainer container )
	{
		using var r = new BinaryReader( new MemoryStream( container.RootData ) );
		ReadTag( r, "MODL" );
		uint version = r.ReadUInt32();
		int cLods = r.ReadInt32();
		var bounds = SimBounds.FromReader( r );
		var lods = new List<ModlLod>( Math.Max( cLods, 0 ) );
		if ( version >= 0x300 )
		{
			// Shipped layout (decompiled Model.ReadData, version 0x300):
			// bounds, 5 reserved u32 (U1..U5), entries (i32 ref, u32 flags, u32 id, f32 minZ, f32 maxZ).
			// Id low 16 bits = detail (0 high, 1 medium, 2 low); 0x00010000 = sunshadow.
			for ( int i = 0; i < 5; i++ ) r.ReadUInt32();
			for ( int i = 0; i < cLods; i++ )
			{
				uint blockRef = r.ReadUInt32();
				r.ReadUInt32(); // flags
				uint id = r.ReadUInt32();
				r.ReadSingle(); r.ReadSingle(); // min/max z
				lods.Add( new ModlLod { Id = (ushort)( id & 0xFFFF ), IsSunShadow = ( id & 0x00010000 ) != 0, BlockRef = blockRef } );
			}
		}
		else
		{
			if ( version >= 0x102 )
			{
				int extra = r.ReadInt32();
				for ( int i = 0; i < extra; i++ ) SimBounds.FromReader( r );
				r.ReadUInt32(); // fade_type
				r.ReadSingle(); // custom_fade_distance
			}
			for ( int i = 0; i < cLods; i++ )
			{
				uint blockRef = r.ReadUInt32();
				r.ReadUInt32(); // flags
				ushort id = r.ReadUInt16();
				ushort sun = r.ReadUInt16();
				r.ReadSingle(); r.ReadSingle(); // min/max z
				lods.Add( new ModlLod { Id = id, IsSunShadow = sun != 0, BlockRef = blockRef } );
			}
		}
		return new ModlInfo { Bounds = bounds, Lods = lods };
	}

	public static void ReadTag( BinaryReader r, string expected )
	{
		string tag = System.Text.Encoding.ASCII.GetString( r.ReadBytes( 4 ) );
		if ( tag != expected ) throw new InvalidDataException( $"Expected tag '{expected}', found '{tag}'" );
	}
}
