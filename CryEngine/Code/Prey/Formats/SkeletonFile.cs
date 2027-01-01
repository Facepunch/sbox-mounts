using System;
using System.IO;
using System.Text;

namespace Prey.Formats;

// In here, so that these come before s&box's own types of the same names
using Vector3 = System.Numerics.Vector3;
using Quaternion = System.Numerics.Quaternion;
using Matrix4x4 = System.Numerics.Matrix4x4;

/// <summary>The bones of a character (.chr) or of a skin (.skin), in metres, Z up and Y forward.</summary>
internal sealed class SkeletonFile
{
	/// <summary>A bone and where it rests in the model.</summary>
	public readonly record struct Bone( string Name, uint Id, int Parent, Quaternion Rotation, Vector3 Position );

	public Bone[] Bones { get; private init; }

	public static SkeletonFile Read( byte[] data )
	{
		var file = new ChunkFile( data );
		foreach ( var chunk in file.Chunks )
		{
			if ( chunk.Type != ChunkFile.CompiledBones )
				continue;

			const int header = 32, size = 584;
			var bones = new Bone[(chunk.Size - header) / size];
			for ( int i = 0; i < bones.Length; i++ )
			{
				int at = chunk.Offset + header + i * size;
				int matrix = at + 4 + 208 + 4 + 48;
				float M( int row, int column ) => file.F32( matrix + (row * 4 + column) * 4 );

				var name = data.AsSpan( matrix + 48, 256 );
				int parent = file.I32( matrix + 48 + 256 + 4 );
				// Theirs multiplies a column, System.Numerics' a row
				var rotation = Quaternion.CreateFromRotationMatrix( new Matrix4x4(
					M( 0, 0 ), M( 1, 0 ), M( 2, 0 ), 0,
					M( 0, 1 ), M( 1, 1 ), M( 2, 1 ), 0,
					M( 0, 2 ), M( 1, 2 ), M( 2, 2 ), 0,
					0, 0, 0, 1 ) );
				bones[i] = new Bone( Encoding.Latin1.GetString( name.Slice( 0, name.IndexOf( (byte)0 ) ) ), file.U32( at ), parent == 0 ? -1 : i + parent,
					Quaternion.Normalize( rotation ), new Vector3( M( 0, 3 ), M( 1, 3 ), M( 2, 3 ) ) );
			}
			return new SkeletonFile { Bones = bones };
		}
		throw new InvalidDataException( "No bones" );
	}
}
