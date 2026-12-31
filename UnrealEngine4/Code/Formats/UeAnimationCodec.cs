using System;
using System.Buffers.Binary;
using System.IO;

namespace UnrealEngine4.Formats;

public static class UeAnimationCodec
{
	public struct TrackSample
	{
		public UeTransform Local;
		public int BoneIndex;
	}

	public static int TrackCount( UeAnimSequenceData seq )
	{
		var fromOffsets = seq.KeyFormat is UeAnimationKeyFormat.ConstantKeyLerp or UeAnimationKeyFormat.VariableKeyLerp
			? seq.CompressedTrackOffsets.Length / 4
			: seq.TrackToSkeletonMap.Length;
		return fromOffsets;
	}

	public static UeTransform[] SampleLocals( UeAnimSequenceData seq, float time )
	{
		var tracks = TrackCount( seq );
		var result = new UeTransform[tracks];
		if ( tracks == 0 ) return result;
		var relative = seq.SequenceLength > 1e-6f ? Math.Clamp( time / seq.SequenceLength, 0f, 1f ) : 0f;
		switch ( seq.KeyFormat )
		{
			case UeAnimationKeyFormat.ConstantKeyLerp:
				SampleConstant( seq, relative, result );
				break;
			case UeAnimationKeyFormat.VariableKeyLerp:
				SampleVariable( seq, relative, result );
				break;
			default:
				throw new NotSupportedException( $"Animation key format {seq.KeyFormat} is not supported" );
		}
		return result;
	}

	public static TrackSample[] SampleSkeleton( UeAnimSequenceData seq, UeSkeletonData skeleton, float time )
	{
		var locals = SampleLocals( seq, time );
		var result = new TrackSample[locals.Length];
		for ( var i = 0; i < locals.Length; i++ )
		{
			var boneIndex = i < seq.TrackToSkeletonMap.Length ? seq.TrackToSkeletonMap[i] : i;
			if ( boneIndex < 0 || boneIndex >= skeleton.Bones.Count ) boneIndex = i < skeleton.Bones.Count ? i : -1;
			result[i] = new TrackSample { Local = locals[i], BoneIndex = boneIndex };
		}
		return result;
	}

	static void SampleConstant( UeAnimSequenceData seq, float relative, UeTransform[] result )
	{
		var stream = seq.CompressedBytes;
		var trackCount = result.Length;
		var hasScale = seq.ScaleOffsets.Length >= trackCount * 2;
		for ( var track = 0; track < trackCount; track++ )
		{
			var offsetBase = track * 4;
			if ( offsetBase + 3 >= seq.CompressedTrackOffsets.Length ) break;
			var transOffset = seq.CompressedTrackOffsets[offsetBase];
			var numTrans = seq.CompressedTrackOffsets[offsetBase + 1];
			var rotOffset = seq.CompressedTrackOffsets[offsetBase + 2];
			var numRot = seq.CompressedTrackOffsets[offsetBase + 3];

			var atom = new UeTransform { Rotation = UeQuaternion.Identity, Scale = new UeVector3( 1, 1, 1 ) };

			// Translation
			if ( numTrans > 0 )
			{
				var fmt = seq.TranslationFormat;
				var stride = TranslationKeyBytes( fmt );
				var streamOffset = ( fmt == UeAnimationCompressionFormat.IntervalFixed32NoW && numTrans > 1 ) ? 24 : 0;
				TimeToIndexConstant( relative, numTrans, out var i0, out var i1, out var alpha );
				var p0 = ReadTranslation( stream, transOffset, streamOffset, fmt, i0, stride );
				if ( i1 != i0 )
				{
					var p1 = ReadTranslation( stream, transOffset, streamOffset, fmt, i1, stride );
					atom.Translation = Lerp( p0, p1, alpha );
				}
				else atom.Translation = p0;
			}

			// Rotation
			if ( numRot > 0 )
			{
				if ( numRot == 1 )
				{
					atom.Rotation = ReadRotation( stream, rotOffset, 0, UeAnimationCompressionFormat.Float96NoW, 0, 12 );
				}
				else
				{
					var fmt = seq.RotationFormat;
					var stride = RotationKeyBytes( fmt );
					var streamOffset = fmt == UeAnimationCompressionFormat.IntervalFixed32NoW ? 24 : 0;
					TimeToIndexConstant( relative, numRot, out var i0, out var i1, out var alpha );
					var q0 = ReadRotation( stream, rotOffset, streamOffset, fmt, i0, stride );
					if ( i1 != i0 )
					{
						var q1 = ReadRotation( stream, rotOffset, streamOffset, fmt, i1, stride );
						atom.Rotation = Nlerp( q0, q1, alpha );
					}
					else atom.Rotation = q0;
				}
			}

			// Scale
			if ( hasScale )
			{
				var scaleOffset = seq.ScaleOffsets[track * 2];
				var numScale = seq.ScaleOffsets[track * 2 + 1];
				if ( numScale > 0 && seq.ScaleFormat != UeAnimationCompressionFormat.Identity )
				{
					var fmt = seq.ScaleFormat;
					var stride = ScaleKeyBytes( fmt );
					var streamOffset = ( fmt == UeAnimationCompressionFormat.IntervalFixed32NoW && numScale > 1 ) ? 24 : 0;
					TimeToIndexConstant( relative, numScale, out var i0, out var i1, out var alpha );
					var s0 = ReadScale( stream, scaleOffset, streamOffset, fmt, i0, stride );
					if ( i1 != i0 )
					{
						var s1 = ReadScale( stream, scaleOffset, streamOffset, fmt, i1, stride );
						atom.Scale = Lerp( s0, s1, alpha );
					}
					else atom.Scale = s0;
				}
			}

			result[track] = atom;
		}
	}

	static void SampleVariable( UeAnimSequenceData seq, float relative, UeTransform[] result )
	{
		var stream = seq.CompressedBytes;
		var trackCount = result.Length;
		var hasScale = seq.ScaleOffsets.Length >= trackCount * 2;
		var marker16 = seq.CompressedNumFrames > 0xFF;
		for ( var track = 0; track < trackCount; track++ )
		{
			var offsetBase = track * 4;
			if ( offsetBase + 3 >= seq.CompressedTrackOffsets.Length ) break;
			var transOffset = seq.CompressedTrackOffsets[offsetBase];
			var numTrans = seq.CompressedTrackOffsets[offsetBase + 1];
			var rotOffset = seq.CompressedTrackOffsets[offsetBase + 2];
			var numRot = seq.CompressedTrackOffsets[offsetBase + 3];
			var atom = new UeTransform { Rotation = UeQuaternion.Identity, Scale = new UeVector3( 1, 1, 1 ) };

			if ( numTrans > 0 )
			{
				var fmt = seq.TranslationFormat;
				var stride = TranslationKeyBytes( fmt );
				var dataBytes = numTrans * stride;
				var frameTableOffset = Align4( transOffset + dataBytes );
				TimeToIndexVariable( seq, relative, stream, frameTableOffset, numTrans, marker16, out var i0, out var i1, out var alpha );
				var streamOffset = ( fmt == UeAnimationCompressionFormat.IntervalFixed32NoW && numTrans > 1 ) ? 24 : 0;
				var p0 = ReadTranslation( stream, transOffset, streamOffset, fmt, i0, stride );
				if ( i1 != i0 )
				{
					var p1 = ReadTranslation( stream, transOffset, streamOffset, fmt, i1, stride );
					atom.Translation = Lerp( p0, p1, alpha );
				}
				else atom.Translation = p0;
			}

			if ( numRot > 0 )
			{
				if ( numRot == 1 )
				{
					atom.Rotation = ReadRotation( stream, rotOffset, 0, UeAnimationCompressionFormat.Float96NoW, 0, 12 );
				}
				else
				{
					var fmt = seq.RotationFormat;
					var stride = RotationKeyBytes( fmt );
					var dataBytes = numRot * stride;
					var frameTableOffset = Align4( rotOffset + dataBytes );
					TimeToIndexVariable( seq, relative, stream, frameTableOffset, numRot, marker16, out var i0, out var i1, out var alpha );
					var streamOffset = fmt == UeAnimationCompressionFormat.IntervalFixed32NoW ? 24 : 0;
					var q0 = ReadRotation( stream, rotOffset, streamOffset, fmt, i0, stride );
					if ( i1 != i0 )
					{
						var q1 = ReadRotation( stream, rotOffset, streamOffset, fmt, i1, stride );
						atom.Rotation = Nlerp( q0, q1, alpha );
					}
					else atom.Rotation = q0;
				}
			}

			if ( hasScale )
			{
				var scaleOffset = seq.ScaleOffsets[track * 2];
				var numScale = seq.ScaleOffsets[track * 2 + 1];
				if ( numScale > 0 && seq.ScaleFormat != UeAnimationCompressionFormat.Identity )
				{
					var fmt = seq.ScaleFormat;
					var stride = ScaleKeyBytes( fmt );
					var dataBytes = numScale * stride;
					var frameTableOffset = Align4( scaleOffset + dataBytes );
					TimeToIndexVariable( seq, relative, stream, frameTableOffset, numScale, marker16, out var i0, out var i1, out var alpha );
					var streamOffset = ( fmt == UeAnimationCompressionFormat.IntervalFixed32NoW && numScale > 1 ) ? 24 : 0;
					var s0 = ReadScale( stream, scaleOffset, streamOffset, fmt, i0, stride );
					if ( i1 != i0 )
					{
						var s1 = ReadScale( stream, scaleOffset, streamOffset, fmt, i1, stride );
						atom.Scale = Lerp( s0, s1, alpha );
					}
					else atom.Scale = s0;
				}
			}
			result[track] = atom;
		}
	}

	static void TimeToIndexConstant( float relative, int numKeys, out int index0, out int index1, out float alpha )
	{
		alpha = 0f;
		if ( numKeys < 2 || relative <= 0f )
		{
			index0 = index1 = 0;
			return;
		}
		var last = numKeys - 1;
		if ( relative >= 1f )
		{
			index0 = index1 = last;
			return;
		}
		var keyPos = relative * last;
		var floor = MathF.Floor( keyPos );
		index0 = Math.Min( (int)floor, last );
		alpha = keyPos - floor;
		index1 = Math.Min( index0 + 1, last );
	}

	static void TimeToIndexVariable( UeAnimSequenceData seq, float relative, byte[] stream, int frameTableOffset, int numKeys, bool marker16, out int index0, out int index1, out float alpha )
	{
		alpha = 0f;
		if ( numKeys < 2 || relative <= 0f )
		{
			index0 = index1 = 0;
			return;
		}
		var last = numKeys - 1;
		if ( relative >= 1f )
		{
			index0 = index1 = last;
			return;
		}
		var totalFrames = Math.Max( 1, seq.CompressedNumFrames ) - 1;
		var lastFrame = Math.Max( 0, totalFrames - 1 );
		var keyPos = relative * last;
		var framePos = relative * totalFrames;
		var framePosFloor = Math.Clamp( (int)MathF.Floor( framePos ), 0, lastFrame );
		var keyEstimate = Math.Clamp( (int)MathF.Floor( keyPos ), 0, last );

		int ReadMarker( int index )
		{
			var offset = frameTableOffset + index * ( marker16 ? 2 : 1 );
			if ( offset < 0 || offset + ( marker16 ? 2 : 1 ) > stream.Length ) return 0;
			return marker16 ? BinaryPrimitives.ReadUInt16LittleEndian( stream.AsSpan( offset ) ) : stream[offset];
		}

		index0 = FindLowKey( ReadMarker, numKeys, framePosFloor, keyEstimate );
		var lowFrame = ReadMarker( index0 );
		index1 = index0 + 1;
		if ( index1 > last ) index1 = last;
		var highFrame = ReadMarker( index1 );
		var delta = Math.Max( highFrame - lowFrame, 1 );
		alpha = Math.Clamp( ( framePos - lowFrame ) / delta, 0f, 1f );
	}

	static int FindLowKey( Func<int, int> frameTable, int numKeys, int searchFrame, int keyEstimate )
	{
		var last = numKeys - 1;
		keyEstimate = Math.Clamp( keyEstimate, 0, last );
		if ( frameTable( keyEstimate ) <= searchFrame )
		{
			for ( var i = keyEstimate + 1; i <= last; i++ )
				if ( frameTable( i ) > searchFrame ) return i - 1;
			return last;
		}
		for ( var i = keyEstimate - 1; i > 0; i-- )
			if ( frameTable( i ) <= searchFrame ) return i;
		return 0;
	}

	static int Align4( int offset ) => ( offset + 3 ) & ~3;

	static UeVector3 Lerp( UeVector3 a, UeVector3 b, float t ) => new( a.X + ( b.X - a.X ) * t, a.Y + ( b.Y - a.Y ) * t, a.Z + ( b.Z - a.Z ) * t );

	static UeQuaternion Nlerp( UeQuaternion a, UeQuaternion b, float t )
	{
		var dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
		if ( dot < 0f ) { b = new UeQuaternion( -b.X, -b.Y, -b.Z, -b.W ); }
		var q = new UeQuaternion(
			a.X + ( b.X - a.X ) * t,
			a.Y + ( b.Y - a.Y ) * t,
			a.Z + ( b.Z - a.Z ) * t,
			a.W + ( b.W - a.W ) * t );
		var len = MathF.Sqrt( q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W );
		return len > 1e-8f ? new UeQuaternion( q.X / len, q.Y / len, q.Z / len, q.W / len ) : UeQuaternion.Identity;
	}

	static int TranslationKeyBytes( UeAnimationCompressionFormat fmt ) => fmt switch
	{
		UeAnimationCompressionFormat.None or UeAnimationCompressionFormat.Float96NoW => 12,
		UeAnimationCompressionFormat.Fixed48NoW => 6,
		UeAnimationCompressionFormat.IntervalFixed32NoW => 4,
		_ => throw new NotSupportedException( $"Translation format {fmt} is not supported" )
	};

	static int RotationKeyBytes( UeAnimationCompressionFormat fmt ) => fmt switch
	{
		UeAnimationCompressionFormat.None => 16,
		UeAnimationCompressionFormat.Float96NoW => 12,
		UeAnimationCompressionFormat.Fixed48NoW => 6,
		UeAnimationCompressionFormat.IntervalFixed32NoW or UeAnimationCompressionFormat.Fixed32NoW or UeAnimationCompressionFormat.Float32NoW => 4,
		UeAnimationCompressionFormat.Identity => 0,
		_ => throw new NotSupportedException( $"Rotation format {fmt} is not supported" )
	};

	static int ScaleKeyBytes( UeAnimationCompressionFormat fmt ) => fmt switch
	{
		UeAnimationCompressionFormat.None or UeAnimationCompressionFormat.Float96NoW => 12,
		UeAnimationCompressionFormat.Fixed48NoW => 6,
		UeAnimationCompressionFormat.IntervalFixed32NoW => 4,
		_ => throw new NotSupportedException( $"Scale format {fmt} is not supported" )
	};

	static UeVector3 ReadTranslation( byte[] stream, int trackOffset, int streamOffset, UeAnimationCompressionFormat fmt, int keyIndex, int stride )
	{
		var dataStart = trackOffset + streamOffset;
		var keyOffset = dataStart + keyIndex * stride;
		if ( keyOffset < 0 || keyOffset + stride > stream.Length )
			throw new InvalidDataException( $"Translation key {keyIndex} out of range" );
		var span = stream.AsSpan( keyOffset, stride );
		switch ( fmt )
		{
			case UeAnimationCompressionFormat.None:
			case UeAnimationCompressionFormat.Float96NoW:
				return new UeVector3( BinaryPrimitives.ReadSingleLittleEndian( span ), BinaryPrimitives.ReadSingleLittleEndian( span[4..] ), BinaryPrimitives.ReadSingleLittleEndian( span[8..] ) );
			case UeAnimationCompressionFormat.Fixed48NoW:
				return new UeVector3(
					( BinaryPrimitives.ReadUInt16LittleEndian( span ) - 32767 ) / 32767f * 128f,
					( BinaryPrimitives.ReadUInt16LittleEndian( span[2..] ) - 32767 ) / 32767f * 128f,
					( BinaryPrimitives.ReadUInt16LittleEndian( span[4..] ) - 32767 ) / 32767f * 128f );
			case UeAnimationCompressionFormat.IntervalFixed32NoW:
				{
					var top = stream.AsSpan( trackOffset, 6 );
					var packed = BinaryPrimitives.ReadUInt32LittleEndian( span );
					var mins = new float[3];
					var ranges = new float[3];
					for ( var i = 0; i < 3; i++ )
					{
						mins[i] = BinaryPrimitives.ReadSingleLittleEndian( top[( i * 2 )..] );
						ranges[i] = BinaryPrimitives.ReadSingleLittleEndian( top[( i * 2 + 1 )..] );
					}
					var x = ( ( (int)( packed & 0x3ff ) - 511 ) / 511f ) * ranges[0] + mins[0];
					var y = ( ( (int)( ( packed & 0x001ffc00 ) >> 10 ) - 1023 ) / 1023f ) * ranges[1] + mins[1];
					var z = ( ( (int)( packed >> 21 ) - 1023 ) / 1023f ) * ranges[2] + mins[2];
					return new UeVector3( x, y, z );
				}
			case UeAnimationCompressionFormat.Identity:
				return default;
			default:
				throw new NotSupportedException( $"Translation format {fmt} is not supported" );
		}
	}

	static UeVector3 ReadScale( byte[] stream, int trackOffset, int streamOffset, UeAnimationCompressionFormat fmt, int keyIndex, int stride )
	{
		if ( fmt == UeAnimationCompressionFormat.Identity ) return new UeVector3( 1, 1, 1 );
		return ReadTranslation( stream, trackOffset, streamOffset, fmt, keyIndex, stride );
	}

	static UeQuaternion ReadRotation( byte[] stream, int trackOffset, int streamOffset, UeAnimationCompressionFormat fmt, int keyIndex, int stride )
	{
		if ( fmt == UeAnimationCompressionFormat.Identity ) return UeQuaternion.Identity;
		var dataStart = trackOffset + streamOffset;
		var keyOffset = dataStart + keyIndex * stride;
		if ( keyOffset < 0 || keyOffset + stride > stream.Length )
			throw new InvalidDataException( $"Rotation key {keyIndex} out of range" );
		var span = stream.AsSpan( keyOffset, stride );
		switch ( fmt )
		{
			case UeAnimationCompressionFormat.None:
				return new UeQuaternion(
					BinaryPrimitives.ReadSingleLittleEndian( span ),
					BinaryPrimitives.ReadSingleLittleEndian( span[4..] ),
					BinaryPrimitives.ReadSingleLittleEndian( span[8..] ),
					BinaryPrimitives.ReadSingleLittleEndian( span[12..] ) );
			case UeAnimationCompressionFormat.Float96NoW:
				{
					var x = BinaryPrimitives.ReadSingleLittleEndian( span );
					var y = BinaryPrimitives.ReadSingleLittleEndian( span[4..] );
					var z = BinaryPrimitives.ReadSingleLittleEndian( span[8..] );
					var ws = 1f - x * x - y * y - z * z;
					return new UeQuaternion( x, y, z, ws > 0f ? MathF.Sqrt( ws ) : 0f );
				}
			case UeAnimationCompressionFormat.Fixed48NoW:
				{
					var x = ( BinaryPrimitives.ReadUInt16LittleEndian( span ) - 32767 ) / 32767f;
					var y = ( BinaryPrimitives.ReadUInt16LittleEndian( span[2..] ) - 32767 ) / 32767f;
					var z = ( BinaryPrimitives.ReadUInt16LittleEndian( span[4..] ) - 32767 ) / 32767f;
					var ws = 1f - x * x - y * y - z * z;
					return new UeQuaternion( x, y, z, ws > 0f ? MathF.Sqrt( ws ) : 0f );
				}
			case UeAnimationCompressionFormat.Fixed32NoW:
				{
					var packed = BinaryPrimitives.ReadUInt32LittleEndian( span );
					var x = ( ( (int)( packed >> 21 ) - 1023 ) / 1023f );
					var y = ( ( (int)( ( packed & 0x001ffc00 ) >> 10 ) - 1023 ) / 1023f );
					var z = ( ( (int)( packed & 0x3ff ) - 511 ) / 511f );
					var ws = 1f - x * x - y * y - z * z;
					return new UeQuaternion( x, y, z, ws > 0f ? MathF.Sqrt( ws ) : 0f );
				}
			case UeAnimationCompressionFormat.IntervalFixed32NoW:
				{
					var top = stream.AsSpan( trackOffset, 6 );
					var packed = BinaryPrimitives.ReadUInt32LittleEndian( span );
					var mins = new float[3];
					var ranges = new float[3];
					for ( var i = 0; i < 3; i++ )
					{
						mins[i] = BinaryPrimitives.ReadSingleLittleEndian( top[( i * 2 )..] );
						ranges[i] = BinaryPrimitives.ReadSingleLittleEndian( top[( i * 2 + 1 )..] );
					}
					var x = ( ( (int)( packed >> 21 ) - 1023 ) / 1023f ) * ranges[0] + mins[0];
					var y = ( ( (int)( ( packed & 0x001ffc00 ) >> 10 ) - 1023 ) / 1023f ) * ranges[1] + mins[1];
					var z = ( ( (int)( packed & 0x3ff ) - 511 ) / 511f ) * ranges[2] + mins[2];
					var ws = 1f - x * x - y * y - z * z;
					return new UeQuaternion( x, y, z, ws > 0f ? MathF.Sqrt( ws ) : 0f );
				}
			default:
				throw new NotSupportedException( $"Rotation format {fmt} is not supported" );
		}
	}
}
