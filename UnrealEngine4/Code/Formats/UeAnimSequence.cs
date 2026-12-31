using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UnrealEngine4.Formats;

public enum UeAnimationKeyFormat : byte
{
	ConstantKeyLerp = 0,
	VariableKeyLerp = 1,
	PerTrackCompression = 2
}

public enum UeAnimationCompressionFormat : byte
{
	None = 0,
	Float96NoW = 1,
	Fixed48NoW = 2,
	IntervalFixed32NoW = 3,
	Fixed32NoW = 4,
	Float32NoW = 5,
	Identity = 6
}

public struct UeCompressedSegment
{
	public int StartFrame;
	public int NumFrames;
	public int ByteStreamOffset;
	public UeAnimationCompressionFormat TranslationFormat;
	public UeAnimationCompressionFormat RotationFormat;
	public UeAnimationCompressionFormat ScaleFormat;
}

public sealed class UeAnimSequenceData
{
	public string SkeletonPackage = string.Empty;
	public int NumFrames;
	public int CompressedNumFrames;
	public float SequenceLength;
	public bool Additive;
	public UeAnimationKeyFormat KeyFormat;
	public UeAnimationCompressionFormat TranslationFormat;
	public UeAnimationCompressionFormat RotationFormat;
	public UeAnimationCompressionFormat ScaleFormat;
	public int[] CompressedTrackOffsets = [];
	public int[] ScaleOffsets = [];
	public int ScaleStripSize = 2;
	public UeCompressedSegment[] Segments = [];
	public int[] TrackToSkeletonMap = [];
	public int CompressedRawDataSize;
	public byte[] CompressedBytes = [];
}

public static class UeAnimSequence
{
	public static UeAnimSequenceData Parse( Ue4Package package )
	{
		var export = package.FindExportByClass( "AnimSequence" )
			?? package.Exports.FirstOrDefault( e => e.ClassName.Equals( "AnimSequence", StringComparison.OrdinalIgnoreCase ) );
		if ( export == null ) throw new InvalidDataException( $"No AnimSequence export in {package.PackagePath}" );
		var props = package.GetProperties( export );
		var data = package.GetExportDataWithProperties( export, out var cursor );
		var seq = new UeAnimSequenceData
		{
			NumFrames = props.Find( "NumFrames" )?.IntValue ?? 0,
			SequenceLength = props.Find( "SequenceLength" )?.FloatValue ?? 0f,
			SkeletonPackage = props.GetObjectRef( "Skeleton" ) is var skel && skel != 0 ? package.ResolveObjectPackagePath( skel ) : string.Empty
		};
		var addType = props.Find( "AdditiveAnimType" )?.StringValue;
		seq.Additive = !string.IsNullOrEmpty( addType ) && !addType.Equals( "AAT_None", StringComparison.OrdinalIgnoreCase );

		Ue4Package.SkipObjectGuid( data, ref cursor, data.Length );
		cursor += 16; // SkeletonGuid

		if ( cursor + 2 > data.Length ) throw new InvalidDataException( $"Truncated animation strip flags in {package.PackagePath}" );
		var globalStrip = data[cursor++];
		var classStrip = data[cursor++];

		if ( ( globalStrip & 1 ) == 0 )
		{
			// Editor data not stripped: raw tracks precede the compressed payload.
			var rawCount = ReadInt( data, ref cursor );
			if ( rawCount < 0 || rawCount > 100000 ) throw new InvalidDataException( $"Invalid raw animation track count in {package.PackagePath}" );
			for ( var i = 0; i < rawCount; i++ )
			{
				SkipBulk( data, ref cursor, package.PackagePath, "raw position keys" );
				SkipBulk( data, ref cursor, package.PackagePath, "raw rotation keys" );
				SkipBulk( data, ref cursor, package.PackagePath, "raw scale keys" );
			}
		}

		var serializeCompressed = ReadBool( data, ref cursor );
		if ( !serializeCompressed ) return seq;

		seq.KeyFormat = (UeAnimationKeyFormat)ReadByte( data, ref cursor );
		seq.TranslationFormat = (UeAnimationCompressionFormat)ReadByte( data, ref cursor );
		seq.RotationFormat = (UeAnimationCompressionFormat)ReadByte( data, ref cursor );
		seq.ScaleFormat = (UeAnimationCompressionFormat)ReadByte( data, ref cursor );

		seq.CompressedTrackOffsets = ReadIntArray( data, ref cursor );
		seq.ScaleOffsets = ReadIntArray( data, ref cursor );
		seq.ScaleStripSize = ReadInt( data, ref cursor );
		seq.Segments = ReadSegments( data, ref cursor );
		seq.TrackToSkeletonMap = ReadIntArray( data, ref cursor );
		var curveNames = ReadInt( data, ref cursor );
		if ( curveNames < 0 || curveNames > 1000000 ) throw new InvalidDataException( $"Invalid curve name count in {package.PackagePath}" );
		cursor += curveNames * 8; // each FSmartName is an FName in 4.22 cooked data
		seq.CompressedRawDataSize = ReadInt( data, ref cursor );
		seq.CompressedNumFrames = ReadInt( data, ref cursor );
		var byteCount = ReadInt( data, ref cursor );
		if ( byteCount < 0 || cursor + byteCount > data.Length ) throw new InvalidDataException( $"Invalid compressed animation byte count {byteCount} in {package.PackagePath}" );
		seq.CompressedBytes = data.AsSpan( cursor, byteCount ).ToArray();
		cursor += byteCount;
		return seq;
	}

	static UeCompressedSegment[] ReadSegments( byte[] data, ref int cursor )
	{
		var count = ReadInt( data, ref cursor );
		if ( count < 0 || count > 100000 ) throw new InvalidDataException( "Invalid compressed segment count" );
		var result = new UeCompressedSegment[count];
		for ( var i = 0; i < count; i++ )
		{
			result[i] = new UeCompressedSegment
			{
				StartFrame = ReadInt( data, ref cursor ),
				NumFrames = ReadInt( data, ref cursor ),
				ByteStreamOffset = ReadInt( data, ref cursor ),
				TranslationFormat = (UeAnimationCompressionFormat)ReadByte( data, ref cursor ),
				RotationFormat = (UeAnimationCompressionFormat)ReadByte( data, ref cursor ),
				ScaleFormat = (UeAnimationCompressionFormat)ReadByte( data, ref cursor )
			};
		}
		return result;
	}

	static int[] ReadIntArray( byte[] data, ref int cursor )
	{
		var count = ReadInt( data, ref cursor );
		if ( count < 0 || count > 10_000_000 ) throw new InvalidDataException( "Invalid int array count" );
		var result = new int[count];
		for ( var i = 0; i < count; i++ ) result[i] = ReadInt( data, ref cursor );
		return result;
	}

	static void SkipBulk( byte[] data, ref int cursor, string package, string what )
	{
		var elemSize = ReadInt( data, ref cursor );
		var count = ReadInt( data, ref cursor );
		var bytes = checked( (long)elemSize * count );
		if ( elemSize < 0 || count < 0 || bytes > int.MaxValue || cursor + bytes > data.Length )
			throw new InvalidDataException( $"Invalid {what} bulk array in {package}" );
		cursor += (int)bytes;
	}

	static bool ReadBool( byte[] data, ref int cursor ) => ReadInt( data, ref cursor ) != 0;
	static byte ReadByte( byte[] data, ref int cursor )
	{
		if ( cursor >= data.Length ) throw new InvalidDataException( "Unexpected end of animation data" );
		return data[cursor++];
	}
	static int ReadInt( byte[] data, ref int cursor )
	{
		if ( cursor + 4 > data.Length ) throw new InvalidDataException( "Unexpected end of animation data" );
		var value = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( cursor ) );
		cursor += 4;
		return value;
	}
}
