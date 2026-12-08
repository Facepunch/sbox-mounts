using System;
using System.Buffers;
using System.IO;
using static System.Buffers.Binary.BinaryPrimitives;

namespace UnrealEngine2.Formats;

internal sealed record UnrealAnimation( UnrealAnimation.Bone[] Bones, UnrealAnimation.MotionRange[] Motions, UnrealAnimation.Sequence[] Sequences )
{
	internal readonly record struct Bone( string Name, uint Flags, int Parent );
	internal readonly record struct MotionRange( int Offset, int Size );
	internal sealed record Track( uint Flags, Rotation[] Rotations, Vector3[] Positions, float[] Times );
	internal sealed record Motion( Vector3 RootSpeed, float Duration, int StartBone, uint Flags, int[] BoneIndices, Track[] Tracks, Track Root );
	internal readonly record struct Notify( float Time, string Function, int Object );
	internal sealed record Sequence( string Name, string[] Groups, int FirstFrame, int Frames, float Rate, Notify[] Notifies );

	public static UnrealAnimation Read( Stream stream, UnrealPackage package, UnrealPackage.Export export )
	{
		using var reader = new ExportReader( stream, package, export );
		while ( reader.ReadTag( out var tag ) ) stream.Position = tag.End;
		reader.ReadInt32(); // Animation data version.
		var bones = reader.ReadArray( 9, () => new Bone( reader.ReadObjectName(), reader.ReadUInt32(), reader.ReadInt32() ) );
		var motions = reader.ReadArray( 30, IndexMotion );
		var sequences = reader.ReadArray( 19, () => ReadSequence( reader ) );
		if ( motions.Length != sequences.Length || stream.Position != reader.End ) throw new InvalidDataException( "Invalid animation directory." );
		return new( bones, motions, sequences );

		MotionRange IndexMotion()
		{
			int start = checked((int)stream.Position);
			reader.Skip( 24 );
			reader.SkipArray( 4 );
			int tracks = reader.ReadIndex();
			if ( tracks < 0 || tracks > (reader.End - stream.Position) / 7 ) throw new InvalidDataException( "Invalid track count." );
			for ( int i = 0; i <= tracks; i++ ) // Includes the root motion track.
			{
				reader.Skip( 4 );
				reader.SkipArray( 16 );
				reader.SkipArray( 12 );
				reader.SkipArray( 4 );
			}
			return new( start, checked((int)stream.Position - start) );
		}

	}

	internal static Sequence ReadSequence( ExportReader reader )
	{
		reader.ReadSingle();
		string name = reader.ReadObjectName();
		var groups = reader.ReadArray( 1, reader.ReadObjectName );
		int first = reader.ReadInt32(), count = reader.ReadInt32();
		var notifies = reader.ReadArray( 6, () => new Notify( reader.ReadSingle(), reader.ReadObjectName(), reader.ReadIndex() ) );
		float rate = reader.ReadSingle();
		if ( count <= 0 || !float.IsFinite( rate ) || rate <= 0 ) throw new InvalidDataException( "Invalid animation playback rate or frame count." );
		return new( name, groups, first, count, rate, notifies );
	}

	public Motion ReadMotion( Stream stream, UnrealPackage package, int sequence )
	{
		var range = Motions[sequence];
		stream.Position = range.Offset;
		var bytes = ArrayPool<byte>.Shared.Rent( range.Size );
		try
		{
			stream.ReadExactly( bytes.AsSpan( 0, range.Size ) );
			using var data = new MemoryStream( bytes, 0, range.Size, writable: false, publiclyVisible: true );
			using var reader = new ExportReader( data, package, 0, range.Size );
			return ReadMotion( reader );
		}
		finally { ArrayPool<byte>.Shared.Return( bytes ); }
	}

	static Motion ReadMotion( ExportReader reader )
	{
		var motion = new Motion( reader.ReadVector(), reader.ReadSingle(), reader.ReadInt32(), reader.ReadUInt32(),
			reader.ReadPackedArray( 4, ReadInt32LittleEndian ), reader.ReadArray( 7, ReadTrack ), ReadTrack() );
		if ( reader.BaseStream.Position != reader.End ) throw new InvalidDataException( "Unexpected motion data length." );
		if ( motion.BoneIndices.Length != 0 && motion.BoneIndices.Length != motion.Tracks.Length ) throw new InvalidDataException( "Invalid motion bone map." );
		foreach ( var track in motion.Tracks )
		{
			int keys = track.Times.Length;
			if ( keys == 0 || track.Rotations.Length != keys || (track.Positions.Length != 1 && track.Positions.Length != keys) )
				throw new InvalidDataException( "Invalid animation key count." );
		}
		return motion;

		Track ReadTrack() => new( reader.ReadUInt32(), reader.ReadPackedArray( 16, b => new Rotation( ReadSingleLittleEndian( b ), ReadSingleLittleEndian( b[4..] ), ReadSingleLittleEndian( b[8..] ), ReadSingleLittleEndian( b[12..] ) ) ),
			reader.ReadPackedArray( 12, b => new Vector3( ReadSingleLittleEndian( b ), ReadSingleLittleEndian( b[4..] ), ReadSingleLittleEndian( b[8..] ) ) ), reader.ReadPackedArray( 4, ReadSingleLittleEndian ) );
	}
}
