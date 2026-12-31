using System;
using System.IO;

namespace ModernWarfareTwo.Formats;

/// <summary>Up to four bones that move a vertex. Weights add up to 255.</summary>
public struct VertexSkin
{
	public byte Bone0, Bone1, Bone2, Bone3;
	public byte Weight0, Weight1, Weight2, Weight3;
}

/// <summary>
/// Reads which bones move each vertex. Vertices are sorted by how many bones they have: blended ones
/// come first, then runs of vertices that each follow one bone.
/// </summary>
public static class SkinReader
{
	/// <summary>Bones are stored as offsets into the game's array of bone matrices.</summary>
	const int BoneSize = 64;

	public static VertexSkin[] Read( Zone zone, ZoneSurface surface, int bones )
	{
		var skins = new VertexSkin[surface.VertexCount];
		int vertex = 0;

		if ( surface.Blend is { } at )
		{
			Span<int> bone = stackalloc int[4];
			Span<int> weight = stackalloc int[4];
			for ( int influences = 1; influences <= 4; influences++ )
			{
				for ( int i = 0; i < surface.BlendCounts[influences - 1]; i++ )
				{
					bone.Clear();
					weight.Clear();
					bone[0] = Bone( zone.U16( at ), bones );
					at = at.At( 2 );
					int left = 255;
					for ( int extra = 1; extra < influences; extra++, at = at.At( 4 ) )
					{
						bone[extra] = Bone( zone.U16( at ), bones );
						// The first bone gets whatever the others leave
						weight[extra] = Math.Min( left, (zone.U16( at.At( 2 ) ) * 255 + 32768) >> 16 );
						left -= weight[extra];
					}
					if ( vertex >= skins.Length ) throw new InvalidDataException( "Surface has more weights than vertices" );
					skins[vertex++] = new()
					{
						Bone0 = (byte)bone[0],
						Bone1 = (byte)bone[1],
						Bone2 = (byte)bone[2],
						Bone3 = (byte)bone[3],
						Weight0 = (byte)left,
						Weight1 = (byte)weight[1],
						Weight2 = (byte)weight[2],
						Weight3 = (byte)weight[3]
					};
				}
			}
		}

		if ( surface.Rigid is { } runs )
		{
			for ( int i = 0; i < surface.RigidCount; i++ )
			{
				var run = runs.At( i * 16 );
				var bone = (byte)Bone( zone.U16( run ), bones );
				int count = zone.U16( run.At( 2 ) );
				if ( vertex + count > skins.Length ) throw new InvalidDataException( "Surface has more weights than vertices" );
				for ( int v = 0; v < count; v++ ) skins[vertex++] = new() { Bone0 = bone, Weight0 = 255 };
			}
		}

		// Anything not mentioned follows the root
		Unassigned = skins.Length - vertex;
		for ( ; vertex < skins.Length; vertex++ ) skins[vertex].Weight0 = 255;
		return skins;
	}

	/// <summary>Vertices without weights in the last surface read on this thread, for checking the reader.</summary>
	[ThreadStatic] internal static int Unassigned;

	static int Bone( int offset, int bones )
	{
		int bone = offset / BoneSize;
		return offset % BoneSize == 0 && bone < bones ? bone : throw new InvalidDataException( $"Bad bone offset {offset}" );
	}
}
