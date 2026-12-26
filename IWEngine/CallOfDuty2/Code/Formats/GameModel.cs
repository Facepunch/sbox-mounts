using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CallOfDuty2.Formats;

/// <param name="Rotation">By its parent.</param>
/// <param name="Offset">From its parent. First-person models have none, as their animations say where everything is.</param>
/// <param name="Limb">The number of the limb it belongs to, or 0.</param>
public sealed record GameBone( string Name, int Parent, Quat Rotation, Vec3 Offset, int Limb );

/// <summary>Where a bone is in its model.</summary>
public readonly record struct BoneSpot( Quat Rotation, Vec3 Position )
{
	public Vec3 Place( Vec3 local ) => Rotation.Rotate( local ) + Position;

	/// <summary>Put bones together, parents first.</summary>
	public static BoneSpot[] Of( IReadOnlyList<GameBone> bones )
	{
		var spots = new BoneSpot[bones.Count];
		for ( int i = 0; i < spots.Length; i++ )
		{
			var bone = bones[i];
			spots[i] = bone.Parent < 0 ? new( bone.Rotation, bone.Offset ) : new( spots[bone.Parent].Rotation * bone.Rotation, spots[bone.Parent].Place( bone.Offset ) );
		}
		return spots;
	}
}

/// <param name="Reach">Up to how far away it's shown, or 0 for any distance.</param>
/// <param name="File">Its shape among the game's surfaces.</param>
/// <param name="Pictures">What each surface looks like.</param>
public sealed record ModelLevel( float Reach, string File, string[] Pictures );

/// <param name="Corners">Three for each triangle.</param>
/// <param name="Ground">What it's made of, as the game numbers it.</param>
public sealed record ModelWall( Vec3[] Corners, int Ground );

/// <summary>The game's description of a model: which shapes it has for which distance and which bones.</summary>
public sealed class GameModel
{
	const int Version = 20, MostLevels = 4;
	const uint Solid = 0x10011;

	public string Name { get; private init; }
	public ModelLevel[] Levels { get; private init; }
	/// <summary>What stops people and bullets, which is simpler than what's seen.</summary>
	public ModelWall[] Walls { get; private init; }

	public static GameModel Read( string name, byte[] file )
	{
		var reader = new ByteReader( file ).Expect( Version );
		reader.Take( 25 );
		var files = new (float Reach, string Name)[MostLevels];
		for ( int i = 0; i < MostLevels; i++ ) files[i] = (reader.F32(), reader.Text());
		reader.I32();
		int walls = reader.I32();
		var solid = new List<ModelWall>();
		for ( int i = 0; i < walls; i++ )
		{
			var corners = new List<Vec3>();
			for ( int left = reader.I32(); left > 0; left-- ) corners.AddRange( ReadTriangle( reader ) );
			reader.Take( 28 );
			var (contents, flags) = (reader.U32(), reader.U32());
			if ( (contents & Solid) != 0 && corners.Count > 0 ) solid.Add( new( corners.ToArray(), (int)(flags >> 20 & 31) ) );
		}
		var levels = new List<ModelLevel>();
		foreach ( var (reach, level) in files.Where( x => x.Name.Length > 0 ) )
		{
			var pictures = new string[reader.U16()];
			for ( int i = 0; i < pictures.Length; i++ ) pictures[i] = reader.Text();
			levels.Add( new( reach, level, pictures ) );
		}
		if ( levels.Count == 0 ) throw new InvalidDataException( "A model with no shape" );
		return new() { Name = name, Levels = levels.ToArray(), Walls = solid.ToArray() };
	}

	/// <summary>They are kept as the plane they are on, and two that say how far along its sides a place is.</summary>
	static Vec3[] ReadTriangle( ByteReader reader )
	{
		var (plane, distance) = (reader.Vec(), reader.F32());
		var (across, acrossFrom) = (reader.Vec(), reader.F32());
		var (up, upFrom) = (reader.Vec(), reader.F32());
		var (a, b, c) = (Vec3.Cross( across, up ), Vec3.Cross( up, plane ), Vec3.Cross( plane, across ));
		float whole = Vec3.Dot( plane, a );
		if ( Math.Abs( whole ) < 1e-12f ) return [];
		Vec3 corner( float s, float t ) => (a * distance + b * (acrossFrom + s) + c * (upFrom + t)) * (1 / whole);
		var (one, two, three) = (corner( 0, 0 ), corner( 1, 0 ), corner( 0, 1 ));
		return Vec3.Dot( Vec3.Cross( two + one * -1, three + one * -1 ), plane ) > 0 ? [one, two, three] : [one, three, two];
	}

	/// <summary>Read a file with the bones of a model.</summary>
	public static GameBone[] ReadBones( byte[] file )
	{
		var reader = new ByteReader( file ).Expect( Version );
		int children = reader.U16(), roots = reader.U16();
		var bones = new (int Parent, Vec3 Offset, Quat Rotation)[roots + children];
		for ( int i = 0; i < roots; i++ ) bones[i] = (-1, default, Quat.Identity);
		for ( int i = roots; i < bones.Length; i++ ) bones[i] = (reader.U8(), reader.Vec(), Quat.From( reader.I16(), reader.I16(), reader.I16() ));
		var names = new string[bones.Length];
		for ( int i = 0; i < names.Length; i++ ) names[i] = reader.Text().ToLowerInvariant();
		return bones.Select( ( x, i ) => new GameBone( names[i], x.Parent, x.Rotation, x.Offset, reader.U8() ) ).ToArray();
	}
}

/// <summary>Up to four bones that move a vertex, and how much each of them does out of 255.</summary>
public struct VertexSkin
{
	public byte Bone0, Bone1, Bone2, Bone3, Weight0, Weight1, Weight2, Weight3;
}

/// <param name="Along">The way in which its picture goes to the right.</param>
/// <param name="Mirrored">Its picture is the other way around.</param>
public record struct GameVertex( Vec3 Position, Vec3 Normal, Vec3 Along, bool Mirrored, float U, float V, VertexSkin Skin );

/// <summary>One surface of a model.</summary>
public sealed record GameMesh( GameVertex[] Vertices, int[] Indices )
{
	const int Version = 20, Mixed = 0xFFFF;

	/// <summary>Read all surfaces of a shape. Vertices are kept by their bones, so it needs those to put them together.</summary>
	public static GameMesh[] Read( byte[] file, BoneSpot[] spots )
	{
		var reader = new ByteReader( file ).Expect( Version );
		var meshes = new GameMesh[reader.U16()];
		for ( int i = 0; i < meshes.Length; i++ ) meshes[i] = ReadMesh( reader, spots );
		return meshes;
	}

	static GameMesh ReadMesh( ByteReader reader, BoneSpot[] spots )
	{
		reader.U8();
		int count = reader.U16(), triangles = reader.U16(), own = reader.U16();
		if ( own == Mixed ) reader.U16();
		var vertices = new GameVertex[count];
		var shares = new List<(int Bone, Vec3 Place, float Weight)>();
		for ( int i = 0; i < count; i++ )
		{
			var normal = reader.Vec();
			reader.Take( 4 );
			var (u, v, along, across) = (reader.F32(), reader.F32(), reader.Vec(), reader.Vec());
			int more = own == Mixed ? reader.U8() : 0, bone = own == Mixed ? reader.U16() : own;
			shares.Clear();
			shares.Add( (bone, reader.Vec(), more > 0 ? reader.U8() / 256f : 1) );
			for ( int j = 0; j < more; j++ ) shares.Add( (reader.U16(), reader.Vec(), reader.U16() / 65536f) );

			float whole = 0;
			foreach ( var share in shares )
			{
				if ( share.Bone >= spots.Length ) throw new InvalidDataException( "A shape for other bones" );
				whole += share.Weight;
			}
			if ( whole <= 0 ) (shares[0], whole) = (shares[0] with { Weight = 1 }, 1);
			var at = new Vec3();
			foreach ( var (part, place, weight) in shares ) at += spots[part].Place( place ) * (weight / whole);
			var turn = spots[shares[0].Bone].Rotation;
			vertices[i] = new( at, turn.Rotate( normal ), turn.Rotate( along ), Vec3.Dot( Vec3.Cross( normal, along ), across ) < 0, u, v, Pack( shares ) );
		}
		var indices = new int[triangles * 3];
		// The game's front faces wind the other way
		for ( int i = 0; i < indices.Length; i += 3 ) (indices[i], indices[i + 2], indices[i + 1]) = (reader.U16(), reader.U16(), reader.U16());
		return new( vertices, indices );
	}

	static VertexSkin Pack( List<(int Bone, Vec3 Place, float Weight)> shares )
	{
		var best = shares.OrderByDescending( x => x.Weight ).Take( 4 ).ToArray();
		float whole = best.Sum( x => x.Weight );
		Span<byte> bones = stackalloc byte[4], weights = stackalloc byte[4];
		int left = 255;
		for ( int i = best.Length - 1; i >= 0; i-- )
		{
			bones[i] = (byte)best[i].Bone;
			// The first one gets what rounding leaves
			weights[i] = (byte)(i == 0 ? left : Math.Clamp( (int)MathF.Round( best[i].Weight / whole * 255 ), 0, left ));
			left -= weights[i];
		}
		return new() { Bone0 = bones[0], Bone1 = bones[1], Bone2 = bones[2], Bone3 = bones[3], Weight0 = weights[0], Weight1 = weights[1], Weight2 = weights[2], Weight3 = weights[3] };
	}
}
