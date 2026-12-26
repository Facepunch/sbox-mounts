using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CallOfDuty.Formats;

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

/// <summary>The game's description of a model: which shapes it has for which distance and which bones.</summary>
public sealed class GameModel
{
	const int Version = 14, MostLevels = 3, TriangleSize = 48;

	public string Name { get; private init; }
	public ModelLevel[] Levels { get; private init; }
	/// <summary>It stops players.</summary>
	public bool IsSolid { get; private init; }

	public static GameModel Read( string name, byte[] file )
	{
		var reader = new ByteReader( file ).Expect( Version );
		reader.Take( 24 );
		var files = new (float Reach, string Name)[MostLevels];
		for ( int i = 0; i < MostLevels; i++ ) files[i] = (reader.F32(), reader.Text());
		reader.I32();
		int walls = reader.I32();
		bool solid = false;
		for ( int i = 0; i < walls; i++ )
		{
			reader.Take( reader.I32() * TriangleSize + 28 );
			solid |= (reader.U32() & 0x10001) != 0;
			reader.U32();
		}
		var levels = new List<ModelLevel>();
		foreach ( var (reach, level) in files.Where( x => x.Name.Length > 0 ) )
		{
			var pictures = new string[reader.U16()];
			for ( int i = 0; i < pictures.Length; i++ ) pictures[i] = reader.Text();
			levels.Add( new( reach, level, pictures ) );
		}
		if ( levels.Count == 0 ) throw new InvalidDataException( "A model with no shape" );
		return new() { Name = name, Levels = levels.ToArray(), IsSolid = solid };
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
		for ( int i = 0; i < names.Length; i++ )
		{
			names[i] = reader.Text().ToLowerInvariant();
			reader.Take( 24 );
		}
		return bones.Select( ( x, i ) => new GameBone( names[i], x.Parent, x.Rotation, x.Offset, reader.U8() ) ).ToArray();
	}
}

/// <summary>Up to four bones that move a vertex, and how much each of them does out of 255.</summary>
public struct VertexSkin
{
	public byte Bone0, Bone1, Bone2, Bone3, Weight0, Weight1, Weight2, Weight3;
}

public record struct GameVertex( Vec3 Position, Vec3 Normal, float U, float V, VertexSkin Skin );

/// <summary>One surface of a model.</summary>
public sealed record GameMesh( GameVertex[] Vertices, int[] Indices )
{
	const int Version = 14, Mixed = 0xFFFF;

	/// <summary>Read all surfaces of a shape. Vertices are kept by their bones, so it needs those to put them together.</summary>
	public static GameMesh[] Read( byte[] file, IReadOnlyList<GameBone> bones ) => Read( file, BoneSpot.Of( bones ) );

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
		int count = reader.U16(), triangles = reader.U16(), strips = reader.U16(), own = reader.U16();
		if ( own == Mixed ) reader.Take( 4 );
		var indices = ReadStrips( reader, triangles, strips );

		var vertices = new GameVertex[count];
		var shares = new List<(int Bone, Vec3 Place, float Weight)>[count];
		var normals = new Vec3[count];
		var extra = new int[count];
		for ( int i = 0; i < count; i++ )
		{
			normals[i] = reader.Vec();
			vertices[i].U = reader.F32();
			vertices[i].V = reader.F32();
			int more = own == Mixed ? reader.U16() : 0, bone = own == Mixed ? reader.U16() : own;
			var place = reader.Vec();
			shares[i] = new( more + 1 ) { (bone, place, more > 0 ? reader.F32() : 1) };
			extra[i] = more;
		}
		for ( int i = 0; i < count; i++ )
			for ( int j = extra[i]; j > 0; j-- ) shares[i].Add( (reader.U16(), reader.Vec(), reader.F32()) );

		for ( int i = 0; i < count; i++ )
		{
			if ( shares[i].Any( x => x.Bone >= spots.Length ) ) throw new InvalidDataException( "A shape for other bones" );
			float whole = shares[i].Sum( x => x.Weight );
			var at = new Vec3();
			foreach ( var (bone, place, weight) in shares[i] ) at += spots[bone].Place( place ) * (weight / whole);
			vertices[i] = vertices[i] with { Position = at, Normal = spots[shares[i][0].Bone].Rotation.Rotate( normals[i] ), Skin = Pack( shares[i] ) };
		}
		return new( vertices, indices );
	}

	/// <summary>The game's front faces wind the other way.</summary>
	static int[] ReadStrips( ByteReader reader, int triangles, int strips )
	{
		var indices = new List<int>( triangles * 3 );
		for ( int i = 0; i < strips; i++ )
		{
			var strip = new int[reader.U8()];
			for ( int j = 0; j < strip.Length; j++ ) strip[j] = reader.U16();
			for ( int j = 0; j + 2 < strip.Length; j++ )
			{
				var (a, b, c) = (strip[j], strip[j + 1], strip[j + 2]);
				if ( a == b || b == c || a == c ) continue;
				indices.AddRange( (j & 1) == 0 ? [a, c, b] : [b, c, a] );
			}
		}
		return indices.ToArray();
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
