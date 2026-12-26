using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace UnrealEngine4.Formats;

public enum UeSoundFormat
{
	Ogg,
	Pcm16
}

public sealed class UeSoundWave
{
	public UeSoundFormat Format;
	public byte[] Data = [];
	public bool Loop;
	public int Channels = 1;
	public int SampleRate = 44100;
	public float Duration;
}

public sealed class UeSoundCue
{
	public List<string> WavePackages = [];
	public bool UseRandom;
	public float Pitch = 1;
	public float Volume = 0.75f;
}

public static class UeSound
{
	public static UeSoundWave ParseWave( Ue4Package package )
	{
		var export = package.FindExportByClass( "SoundWave" ) ?? throw new InvalidDataException( $"No SoundWave export in {package.PackagePath}" );
		var props = package.GetProperties( export );
		var data = package.GetExportDataWithProperties( export, out var cursor );
		var end = data.Length;
		Ue4Package.SkipObjectGuid( data, ref cursor, end );

		var flags = Ue4Package.ReadUInt32( data, ref cursor );
		var cooked = ( flags & 1u ) != 0;
		// 4.22 package version: no DummyCompressionName after the flags.
		var streamingProp = props.Find( "bStreaming" );
		var streaming = streamingProp != null && streamingProp.BoolValue;
		var loop = props.GetBool( "bLooping", false );
		var duration = props.GetFloat( "Duration", 0 );
		var channels = props.GetInt( "NumChannels", 1 );
		var sampleRate = props.GetInt( "SampleRate", 44100 );

		List<byte[]> payloads = [];
		if ( !streaming )
		{
			if ( cooked )
			{
				var formatCount = Ue4Package.ReadInt( data, ref cursor );
				if ( formatCount < 0 || formatCount > 64 ) throw new InvalidDataException( $"Invalid sound format count {formatCount} in {package.PackagePath}" );
				for ( var i = 0; i < formatCount; i++ )
				{
					Ue4Package.ReadFName( data, ref cursor, package.Names );
					var payload = package.ReadBulkData( data, ref cursor, out _, out _, package.PackagePath );
					if ( payload.Length > 0 ) payloads.Add( payload );
				}
			}
			else
			{
				var payload = package.ReadBulkData( data, ref cursor, out _, out _, package.PackagePath );
				if ( payload.Length > 0 ) payloads.Add( payload );
			}
			cursor += 16; // CompressedDataGuid
		}
		else
		{
			cursor += 16; // CompressedDataGuid
			if ( cooked )
			{
				var chunkCount = Ue4Package.ReadInt( data, ref cursor );
				if ( chunkCount < 0 || chunkCount > 1_000_000 ) throw new InvalidDataException( $"Invalid sound chunk count {chunkCount} in {package.PackagePath}" );
				Ue4Package.ReadFName( data, ref cursor, package.Names ); // AudioFormat
				for ( var i = 0; i < chunkCount; i++ )
				{
					var chunkFlags = Ue4Package.ReadUInt32( data, ref cursor );
					var chunk = package.ReadBulkData( data, ref cursor, out _, out _, package.PackagePath );
					Ue4Package.ReadInt( data, ref cursor ); // DataSize
					Ue4Package.ReadInt( data, ref cursor ); // AudioDataSize
					if ( ( chunkFlags & 2u ) != 0 ) Ue4Package.ReadUInt32( data, ref cursor ); // SeekOffsetInAudioFrames
					if ( chunk.Length > 0 ) payloads.Add( chunk );
				}
			}
		}

		byte[]? chosen = null;
		foreach ( var payload in payloads )
		{
			if ( payload.AsSpan().IndexOf( "OggS"u8 ) >= 0 ) { chosen = payload; break; }
		}
		if ( chosen == null && payloads.Count > 0 ) chosen = payloads[0];
		if ( chosen == null ) throw new InvalidDataException( $"SoundWave has no payload in {package.PackagePath}" );

		var oggStart = chosen.AsSpan().IndexOf( "OggS"u8 );
		if ( oggStart >= 0 )
		{
			var ogg = new byte[chosen.Length - oggStart];
			Buffer.BlockCopy( chosen, oggStart, ogg, 0, ogg.Length );
			return new UeSoundWave
			{
				Format = UeSoundFormat.Ogg,
				Data = ogg,
				Loop = loop,
				Channels = channels,
				SampleRate = sampleRate,
				Duration = duration
			};
		}

		var expected = (long)( duration * sampleRate ) * channels * 2;
		if ( Math.Abs( chosen.Length - expected ) <= 4 )
		{
			return new UeSoundWave
			{
				Format = UeSoundFormat.Pcm16,
				Data = chosen,
				Loop = loop,
				Channels = channels,
				SampleRate = sampleRate,
				Duration = duration
			};
		}
		throw new InvalidDataException( $"SoundWave payload is neither Ogg nor PCM16 (len={chosen.Length}, expectedPcm={expected}) in {package.PackagePath}" );
	}

	public static UeSoundCue ParseCue( Ue4Package package )
	{
		var export = package.FindExportByClass( "SoundCue" ) ?? throw new InvalidDataException( $"No SoundCue export in {package.PackagePath}" );
		var props = package.GetProperties( export );
		var cue = new UeSoundCue
		{
			Pitch = props.GetFloat( "PitchMultiplier", 1f ),
			Volume = props.GetFloat( "VolumeMultiplier", 0.75f )
		};
		var firstNode = props.GetObjectRef( "FirstNode" );
		var waves = new List<string>();
		var seenWaves = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var visited = new HashSet<int>();

		void Visit( int packageIndex, int depth )
		{
			if ( depth > 64 || packageIndex <= 0 ) return;
			var nodeIndex = packageIndex - 1;
			if ( nodeIndex < 0 || nodeIndex >= package.Exports.Count ) return;
			if ( !visited.Add( nodeIndex ) ) return;
			var nodeExport = package.Exports[nodeIndex];
			var nodeProps = package.GetProperties( nodeExport );
			var className = nodeExport.ClassName;

			if ( className.Contains( "SoundNodeWavePlayer", StringComparison.OrdinalIgnoreCase ) )
			{
				var wave = ResolveWavePlayer( package, nodeProps );
				if ( !string.IsNullOrEmpty( wave ) && seenWaves.Add( wave ) ) waves.Add( wave );
				return;
			}
			if ( className.Contains( "SoundNodeRandom", StringComparison.OrdinalIgnoreCase ) )
			{
				cue.UseRandom = true;
			}
			else if ( className.Contains( "SoundNodeModulator", StringComparison.OrdinalIgnoreCase ) )
			{
				var pitchMin = nodeProps.GetFloat( "PitchMin", 1f );
				var pitchMax = nodeProps.GetFloat( "PitchMax", 1f );
				var volumeMin = nodeProps.GetFloat( "VolumeMin", 1f );
				var volumeMax = nodeProps.GetFloat( "VolumeMax", 1f );
				cue.Pitch *= 0.5f * ( pitchMin + pitchMax );
				cue.Volume *= 0.5f * ( volumeMin + volumeMax );
			}

			var children = nodeProps.Find( "ChildNodes" );
			if ( children is { Kind: UePropertyKind.Array, Elements: not null } )
			{
				foreach ( var child in children.Elements )
				{
					if ( child.Kind == UePropertyKind.ObjectRef ) Visit( child.ObjectRef, depth + 1 );
				}
			}
		}

		Visit( firstNode, 0 );
		if ( waves.Count == 0 ) throw new InvalidDataException( $"SoundCue has no wave nodes in {package.PackagePath}" );
		cue.WavePackages = waves;
		return cue;
	}

	static string ResolveWavePlayer( Ue4Package package, UeStruct props )
	{
		var assetPtr = props.Find( "SoundWaveAssetPtr" );
		if ( assetPtr != null && assetPtr.Raw is { Length: >= 8 } raw )
		{
			var index = BinaryPrimitives.ReadInt32LittleEndian( raw );
			var number = BinaryPrimitives.ReadInt32LittleEndian( raw.AsSpan( 4 ) );
			if ( index >= 0 && index < package.Names.Length )
			{
				var path = package.Names[index];
				if ( number > 0 ) path = $"{path}_{number - 1}";
				var subPath = string.Empty;
				if ( raw.Length >= 12 )
				{
					var len = BinaryPrimitives.ReadInt32LittleEndian( raw.AsSpan( 8 ) );
					if ( len > 0 && 12 + len <= raw.Length )
						subPath = Encoding.Latin1.GetString( raw, 12, len ).TrimEnd( '\0' );
					else if ( len < 0 && 12 + -len * 2 <= raw.Length )
						subPath = Encoding.Unicode.GetString( raw, 12, -len * 2 ).TrimEnd( '\0' );
				}
				var packagePath = NormalizeAssetPathToPackage( path );
				if ( !string.IsNullOrEmpty( packagePath ) ) return packagePath;
			}
		}

		var waveRef = props.GetObjectRef( "SoundWave" );
		if ( waveRef != 0 )
		{
			var path = package.ResolveObjectPackagePath( waveRef );
			if ( !string.IsNullOrEmpty( path ) ) return path;
		}
		var assetRef = props.GetObjectRef( "SoundWaveAsset" );
		if ( assetRef != 0 )
		{
			var path = package.ResolveObjectPackagePath( assetRef );
			if ( !string.IsNullOrEmpty( path ) ) return path;
		}
		return string.Empty;
	}

	static string NormalizeAssetPathToPackage( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return string.Empty;
		var slash = path.LastIndexOf( '/' );
		var dot = path.LastIndexOf( '.' );
		if ( dot > slash ) path = path[..dot];
		return path;
	}
}
