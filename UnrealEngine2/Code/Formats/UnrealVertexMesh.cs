using System.IO;
using static System.Buffers.Binary.BinaryPrimitives;

namespace UnrealEngine2.Formats;

internal sealed record UnrealVertexMesh( Vector3 Scale, Vector3 Origin, (int Pitch, int Yaw, int Roll) Rotation,
	int[] Textures, UnrealVertexMesh.Material[] Materials, UnrealVertexMesh.Wedge[] Wedges, UnrealVertexMesh.Face[] Faces, int VerticesPerFrame,
	Vector3[] Positions, uint[] Normals, UnrealAnimation.Sequence[] Sequences )
{
	internal readonly record struct Material( uint Flags, int TextureSlot );
	internal readonly record struct Wedge( ushort Point, Vector2 Uv );
	internal readonly record struct Face( ushort A, ushort B, ushort C, ushort MaterialSlot );

	public static UnrealVertexMesh Read( Stream stream, UnrealPackage package, UnrealPackage.Export export )
	{
		using var r = new ExportReader( stream, package, export );
		while ( r.ReadTag( out var tag ) ) stream.Position = tag.End;
		r.Skip( 41 ); // Primitive bounds.
		if ( r.ReadInt32() != 2 ) throw new InvalidDataException( "Unsupported vertex mesh version." );
		int vertices = r.ReadInt32();
		var positions = r.ReadPackedArray( 4, bytes =>
		{
			int p = ReadInt32LittleEndian( bytes );
			return new Vector3( p << 21 >> 21, p << 10 >> 21, p >> 22 );
		} );
		var textures = r.ReadArray( 1, r.ReadIndex );
		var scale = r.ReadVector();
		var origin = r.ReadVector();
		var rotation = (r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
		r.SkipArray( 2 ); // Progressive mesh face levels.
		var faces = r.ReadPackedArray( 8, b => new Face( ReadUInt16LittleEndian( b ), ReadUInt16LittleEndian( b[2..] ),
			ReadUInt16LittleEndian( b[4..] ), ReadUInt16LittleEndian( b[6..] ) ) );
		r.SkipArray( 2 ); // Wedge collapses.
		var wedges = r.ReadPackedArray( 10, b => new Wedge( ReadUInt16LittleEndian( b ),
			new( ReadSingleLittleEndian( b[2..] ), ReadSingleLittleEndian( b[6..] ) ) ) );
		var materials = r.ReadPackedArray( 8, b => new Material( ReadUInt32LittleEndian( b ), ReadInt32LittleEndian( b[4..] ) ) );
		r.Skip( 24 ); // Progressive LOD settings.
		r.SkipArray( 32 ); // Generated animation vertex stream.
		r.Skip( 4 ); // Stream revision.
		r.SkipArray( 4 );
		r.SkipArray( 4 );
		var sequences = r.ReadArray( 19, () => UnrealAnimation.ReadSequence( r ) );
		var normals = r.ReadPackedArray( 4, ReadUInt32LittleEndian );
		int stride = r.ReadInt32(), frames = r.ReadInt32();
		r.SkipArray( 25 ); // Per-frame boxes and spheres.
		r.SkipArray( 16 );
		if ( vertices <= 0 || vertices != stride || frames <= 0 || (long)stride * frames != positions.Length ||
			normals.Length != positions.Length || stream.Position != r.End ) throw new InvalidDataException( "Invalid vertex animation dimensions." );
		foreach ( var sequence in sequences )
			if ( sequence.FirstFrame < 0 || sequence.FirstFrame > frames - sequence.Frames ) throw new InvalidDataException( "Sequence exceeds mesh frames." );
		foreach ( var face in faces )
			if ( face.A >= wedges.Length || face.B >= wedges.Length || face.C >= wedges.Length || face.MaterialSlot >= materials.Length ) throw new InvalidDataException( "Invalid vertex mesh face." );
		foreach ( var wedge in wedges )
			if ( wedge.Point >= vertices ) throw new InvalidDataException( "Invalid vertex mesh wedge." );
		return new( scale, origin, rotation, textures, materials, wedges, faces, vertices, positions, normals, sequences );
	}
}
