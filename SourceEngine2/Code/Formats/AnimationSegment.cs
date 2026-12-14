using Sandbox;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.Formats;

sealed class AnimationSegment
{
	readonly byte[] bytes;
	readonly string decoder;
	readonly (int Element, int Bone)[] bindings;
	readonly (int Element, float[] Samples)[] weights;
	readonly int count, start;
	readonly bool constant;

	public AnimationSegment( byte[] bytes, KV channel, object[] decoders, Dictionary<string, int> bones, Dictionary<string, float[]> morphs, int frames )
	{
		this.bytes = bytes;
		decoder = (string)((KV)decoders[U16( 0 )])["m_szName"];
		constant = decoder.StartsWith( "CCompressedStatic", StringComparison.Ordinal );
		count = U16( 4 );
		start = 8 + count * 2;
		if ( start > bytes.Length ) throw new InvalidDataException( "Truncated animation segment" );
		var byElement = new Dictionary<int, int>();
		var names = channel.Items( "m_szElementNameArray" );
		var indices = channel.Items( "m_nElementIndexArray" );
		if ( channel["m_szVariableName"] is "Position" or "Angle" or "Scale" )
			for ( int i = 0; i < names.Length; ++i )
				if ( bones.TryGetValue( (string)names[i], out var bone ) ) byElement[Convert.ToInt32( indices[i] )] = bone;
		var matches = new List<(int, int)>();
		for ( int i = 0; i < count; ++i )
			if ( byElement.TryGetValue( U16( 8 + i * 2 ), out var bone ) ) matches.Add( (i, bone) );
		bindings = matches.ToArray();
		var tracks = new List<(int, float[])>();
		if ( channel["m_szVariableName"] is "data" && decoder is "CCompressedStaticFloat" or "CCompressedFullFloat" )
		{
			for ( int i = 0; i < indices.Length; i++ ) byElement[Convert.ToInt32( indices[i] )] = i;
			for ( int i = 0; i < count; i++ )
			{
				if ( !byElement.TryGetValue( U16( 8 + i * 2 ), out var index ) || names[index] is not string name || string.IsNullOrWhiteSpace( name ) || bones.ContainsKey( name ) ) continue;
				if ( !morphs.TryGetValue( name, out var samples ) )
				{
					if ( (long)(morphs.Count + 1) * frames > 4 * 1024 * 1024 ) throw new InvalidDataException( "Too many morph samples" );
					morphs[name] = samples = new float[frames];
				}
				tracks.Add( (i, samples) );
			}
		}
		weights = tracks.ToArray();
	}

	int U16( int p ) => BinaryPrimitives.ReadUInt16LittleEndian( bytes.AsSpan( p ) );
	float F32( int p ) => BinaryPrimitives.ReadSingleLittleEndian( bytes.AsSpan( p ) );
	float F16( int p ) => (float)BinaryPrimitives.ReadHalfLittleEndian( bytes.AsSpan( p ) );
	Vector3 FullVector( int p ) => new( F32( p ), F32( p + 4 ), F32( p + 8 ) );
	Vector3 HalfVector( int p ) => new( F16( p ), F16( p + 2 ), F16( p + 4 ) );

	// Three signed 15-bit components in [-1/sqrt(2), 1/sqrt(2)]. The high bits select the omitted component and sign.
	Rotation Quaternion( int p )
	{
		int a = U16( p ), b = U16( p + 2 ), c = U16( p + 4 );
		static float Component( int word ) => ((word & 0x7fff) - 0x4000) * (0.7071067811865475f / 16384);
		float x = Component( a ), y = Component( b ), z = Component( c );
		float w = MathF.Sqrt( MathF.Max( 0, 1 - x * x - y * y - z * z ) );
		if ( (c & 0x8000) != 0 ) w = -w;
		return ((a >> 14 & 2) | b >> 15) switch
		{
			0 => new Rotation( x, y, z, w ),
			1 => new Rotation( w, x, y, z ),
			2 => new Rotation( z, w, x, y ),
			_ => new Rotation( y, z, w, x )
		};
	}

	public void Read( int frame, int clipFrame, Transform[] pose )
	{
		foreach ( var (element, samples) in weights )
			samples[clipFrame] = F32( checked(start + ((constant ? 0 : frame * count) + element) * 4) );
		foreach ( var (element, bone) in bindings )
		{
			int index = checked((constant ? 0 : frame * count) + element);
			ref var transform = ref pose[bone];
			checked
			{
				switch ( decoder )
				{
					case "CCompressedStaticVector3":
					case "CCompressedAnimVector3":
						transform.Position = HalfVector( start + index * 6 ); break;
					case "CCompressedStaticFullVector3":
					case "CCompressedFullVector3":
						transform.Position = FullVector( start + index * 12 ); break;
					case "CCompressedDeltaVector3":
						transform.Position = FullVector( start + element * 12 ) + HalfVector( start + count * 12 + index * 6 ); break;
					case "CCompressedStaticQuaternion":
					case "CCompressedAnimQuaternion":
						transform.Rotation = Quaternion( start + index * 6 ); break;
					case "CCompressedFullQuaternion":
						int p = start + index * 16;
						transform.Rotation = new Rotation( F32( p ), F32( p + 4 ), F32( p + 8 ), F32( p + 12 ) ); break;
					case "CCompressedStaticFloat":
					case "CCompressedFullFloat":
						transform.Scale = Vector3.One * F32( start + index * 4 ); break;
					default: throw new InvalidDataException( $"Unsupported bone animation decoder {decoder}" );
				}
			}
		}
	}
}
